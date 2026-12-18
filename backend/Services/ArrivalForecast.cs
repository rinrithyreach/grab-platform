using Grab.Api.Data;
using Grab.Api.DTOs;
using Grab.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Services;

// A dispatcher can report local conditions for the next hour. No location is sent to a third party.
public sealed record RoadReport(string Traffic, bool Rain, DateTimeOffset Until)
{
    internal double Factor => (Traffic switch { "Heavy" => 1.5, "Busy" => 1.2, _ => 1 }) * (Rain ? 1.15 : 1);
}

public sealed class RoadConditions(TimeProvider clock)
{
    private volatile RoadReport? report;
    public RoadReport? Active => report is { } current && current.Until > clock.GetUtcNow() ? current : null;
    public void Set(string traffic, bool rain) =>
        report = new(traffic, rain, clock.GetUtcNow().AddHours(1));
}

public sealed class ArrivalForecast(GrabDbContext db, RoadConditions conditions, TimeProvider clock)
{
    // PickUp saves a fresh travel estimate. For unscheduled deliveries, the difference
    // between completion and that estimate measures the error on the delivery leg.
    public async Task<Dictionary<Guid, ArrivalDto>> Food(IEnumerable<MerchantOrder> orders, CancellationToken ct)
    {
        var active = orders.Where(o => !o.Collect && o.EstimatedDeliveryAt != null &&
            o.Status is MerchantOrderStatus.Pending or MerchantOrderStatus.Accepted or MerchantOrderStatus.OnTheWay &&
            !(o.Status == MerchantOrderStatus.OnTheWay && o.DeliveryIssue != null)).ToList();
        if (active.Count == 0) return [];
        var now = clock.GetUtcNow();
        var stores = active.Select(o => o.MerchantId).Distinct().ToArray();
        var history = await db.MerchantOrders.Where(o => stores.Contains(o.MerchantId) &&
                o.Status == MerchantOrderStatus.Delivered && !o.Collect && o.ScheduledFor == null &&
                o.EstimatedDeliveryAt != null && o.ReadyAt != null && o.UpdatedAt > o.ReadyAt &&
                o.UpdatedAt >= now.AddDays(-30) && o.UpdatedAt <= now)
            .OrderByDescending(o => o.UpdatedAt).Take(500)
            .Select(o => new { o.MerchantId, o.EstimatedDeliveryAt, o.UpdatedAt, o.DistanceKm }).ToListAsync(ct);
        var byStore = history.ToLookup(o => o.MerchantId);
        var report = conditions.Active;
        var predictions = new Dictionary<Guid, ArrivalDto>();
        foreach (var o in active)
        {
            var baseline = FoodDelivery.TravelMinutes(o);
            var samples = byStore[o.MerchantId].Where(h => h.DistanceKm == null || o.DistanceKm == null ||
                    Math.Abs(h.DistanceKm.Value - o.DistanceKm.Value) <= Math.Max(2, o.DistanceKm.Value / 2))
                .Take(40).Select(h => (h.UpdatedAt - h.EstimatedDeliveryAt!.Value).TotalMinutes)
                .Where(error => error is >= -15 and <= 60).Order().ToArray();
            // Shrink small samples toward the default speed and bound the effect of unusual journeys.
            var error = samples.Length < 3 ? 0 :
                (samples[(samples.Length - 1) / 2] + samples[samples.Length / 2]) / 2 * samples.Length / (samples.Length + 4d);
            var scale = Math.Clamp(1 + error / baseline, 0.75, 2);
            var live = o.Status == MerchantOrderStatus.OnTheWay && o.DriverUpdatedAt > now.AddSeconds(-30) &&
                o.DriverLatitude != null && o.DriverLongitude != null && o.DeliveryLatitude != null && o.DeliveryLongitude != null;
            var start = o.EstimatedDeliveryAt!.Value.AddMinutes(-baseline);
            double travel = baseline;
            if (live)
            {
                start = o.DriverUpdatedAt!.Value;
                travel = 1 + 3 * DeliveryPricing.Kilometres(o.DriverLatitude!.Value, o.DriverLongitude!.Value,
                    o.DeliveryLatitude!.Value, o.DeliveryLongitude!.Value);
            }
            else if (o.Status != MerchantOrderStatus.OnTheWay)
            {
                start = o.ReadyAt ?? o.EstimatedReadyAt ?? start;
                if (start < now) start = now;
            }
            var reported = report != null && start < report.Until && o.ScheduledFor.GetValueOrDefault() < report.Until;
            if (reported) scale *= report!.Factor;
            var at = start.AddMinutes(Math.Ceiling(travel * scale));
            if (o.ScheduledFor > at) at = o.ScheduledFor.Value;
            predictions[o.Id] = new(at, live, samples.Length >= 3 ? samples.Length : 0, reported && report!.Factor > 1);
        }
        return predictions;
    }

    internal static DateTimeOffset? RideArrival(Ride ride, DateTimeOffset now)
    {
        if (ride.DriverLocationUpdatedAt is not DateTimeOffset fix || fix <= now.AddSeconds(-30) ||
            ride.DriverLatitude is not double lat || ride.DriverLongitude is not double lng ||
            ride.Status is not (RideStatus.Accepted or RideStatus.InProgress)) return null;
        double km = 0;
        if (ride.Status == RideStatus.Accepted)
        {
            if (ride.ArrivedAt != null) return null;
            km = DeliveryPricing.Kilometres(lat, lng, ride.PickupLatitude, ride.PickupLongitude);
        }
        else
        {
            foreach (var stop in ride.Stops().Where(s => !s.Visited))
            {
                km += DeliveryPricing.Kilometres(lat, lng, stop.Lat, stop.Lng);
                (lat, lng) = (stop.Lat, stop.Lng);
            }
            km += DeliveryPricing.Kilometres(lat, lng, ride.DestinationLatitude, ride.DestinationLongitude);
        }
        return fix.AddMinutes(Math.Max(1, Math.Ceiling(DriverMatching.TravelMinutes(km, ride.VehicleType.ToString()))));
    }
}

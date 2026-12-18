using Grab.Api.Data;
using Grab.Api.Middleware;
using Grab.Api.Models;
using Grab.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Controllers;

[ApiController, Authorize(Roles = "Admin"), Route("api/admin/live-operations")]
public sealed class LiveOperationsController(GrabDbContext db, AdminAccessService access, DriverMatching matching,
    AutomaticDispatch offers, ArrivalForecast forecasts, RoadConditions conditions) : ApiControllerBase
{
    private const int Limit = 200;
    private record Item(Guid Id, string Layer, string Status, string Source, double? Lat, double? Lng,
        bool Delayed = false, bool Issue = false, bool Offered = false, DateTimeOffset? ArrivalAt = null);

    // Approximately 550 m cells. Do not send addresses, precise fixes, reporter details or PINs.
    private static double? Area(double? coordinate) => coordinate is double n ? Math.Round(n * 200) / 200 : null;

    [HttpGet, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<object> Snapshot(CancellationToken ct)
    {
        var actor = await access.Get(UserId, ct);
        var now = DateTimeOffset.UtcNow;
        var layers = new List<string>();
        var items = new List<Item>();
        var limited = new List<string>();
        void Add(string layer, IEnumerable<Item> source)
        {
            layers.Add(layer);
            var rows = source.ToList();
            if (rows.Count > Limit) limited.Add(layer);
            items.AddRange(rows.Take(Limit).Select(i => i with { Lat = Area(i.Lat), Lng = Area(i.Lng) }));
        }

        if (actor.Has("rides.view"))
        {
            var rides = await db.Rides.AsNoTracking().InDispatchWindow(now).Where(r => r.Status == RideStatus.Pending ||
                    r.Status == RideStatus.Accepted || r.Status == RideStatus.InProgress)
                .OrderBy(r => r.ScheduledFor ?? r.CreatedAt).Take(Limit + 1).ToListAsync(ct);
            Add("rides", rides.Select(r =>
            {
                var gps = r.DriverLocationUpdatedAt > now.AddSeconds(-30) && r.DriverLatitude != null && r.DriverLongitude != null;
                var late = r.Status == RideStatus.Pending ? (r.ScheduledFor ?? r.CreatedAt) < now.AddMinutes(-5) :
                    r.Status == RideStatus.Accepted && r.ArrivedAt == null &&
                    (r.ScheduledFor != null ? r.ScheduledFor < now.AddMinutes(-5) : r.AcceptedAt < now.AddMinutes(-10));
                return new Item(r.Id, "rides", r.Status.ToString(), gps ? "GPS" : "Pickup",
                    gps ? r.DriverLatitude : r.PickupLatitude, gps ? r.DriverLongitude : r.PickupLongitude,
                    late, Offered: r.Status == RideStatus.Pending && offers.Offered(r.Id), ArrivalAt: ArrivalForecast.RideArrival(r, now));
            }));
            var alerts = await db.SafetyAlerts.Where(a => a.Status != "Resolved")
                .OrderByDescending(a => a.Status == "Open").ThenBy(a => a.CreatedAt).Take(Limit + 1)
                .Select(a => new { a.Id, a.Status, a.Latitude, a.Longitude }).ToListAsync(ct);
            Add("alerts", alerts.Select(a => new Item(a.Id, "alerts", a.Status, "Reported location", a.Latitude, a.Longitude, Issue: true)));
        }
        if (actor.Has("orders.view"))
        {
            var food = await db.MerchantOrders.AsNoTracking().Include(o => o.Merchant)
                .Where(o => o.Merchant.Service == MerchantServiceKind.GrabFood && !o.Collect &&
                    (o.Status == MerchantOrderStatus.Pending || o.Status == MerchantOrderStatus.Accepted || o.Status == MerchantOrderStatus.OnTheWay) &&
                    (o.ScheduledFor == null || o.ScheduledFor <= now.AddMinutes(30)))
                .OrderByDescending(o => o.DeliveryIssue != null).ThenBy(o => o.EstimatedDeliveryAt).Take(Limit + 1).ToListAsync(ct);
            var arrivals = await forecasts.Food(food, ct);
            Add("orders", food.Select(o =>
            {
                var gps = o.Status == MerchantOrderStatus.OnTheWay && o.DriverUpdatedAt > now.AddSeconds(-30) &&
                    o.DriverLatitude != null && o.DriverLongitude != null;
                var pickup = FoodDelivery.Pickup(o.Merchant);
                var late = o.EstimatedDeliveryAt < now || (o.ReadyAt == null && o.EstimatedReadyAt < now.AddMinutes(-5));
                return new Item(o.Id, "orders", o.DriverRequested ? "Awaiting driver" : o.Status.ToString(),
                    gps ? "GPS" : "Pickup", gps ? o.DriverLatitude : pickup.Latitude, gps ? o.DriverLongitude : pickup.Longitude,
                    late, o.DeliveryIssue != null, o.DriverRequested && offers.Offered(o.Id), arrivals.GetValueOrDefault(o.Id)?.At);
            }));
        }
        if (actor.Has("deliveries.view"))
        {
            var parcels = await db.ParcelDeliveries.AsNoTracking().Where(p =>
                    (p.Status == ParcelDeliveryStatus.Pending || p.Status == ParcelDeliveryStatus.Scheduled ||
                    p.Status == ParcelDeliveryStatus.Accepted || p.Status == ParcelDeliveryStatus.PickedUp || p.Status == ParcelDeliveryStatus.InTransit) &&
                    (p.ScheduledPickupAt == null || p.ScheduledPickupAt <= now.AddMinutes(30)))
                .OrderBy(p => p.ScheduledPickupAt ?? p.CreatedAt).Take(Limit + 1)
                .Select(p => new { p.Id, p.Status, p.CourierLocationUpdatedAt, p.CourierLatitude, p.CourierLongitude,
                    p.PickupLatitude, p.PickupLongitude, p.PickedUpAt, p.ScheduledPickupAt, p.CreatedAt,
                    Issue = p.Stops.Any(s => s.Status == DeliveryStopStatus.Failed),
                    Late = p.Stops.Any(s => s.Status == DeliveryStopStatus.Pending && s.WindowEnd < now) }).ToListAsync(ct);
            Add("deliveries", parcels.Select(p =>
            {
                var gps = p.CourierLocationUpdatedAt > now.AddSeconds(-30) && p.CourierLatitude != null && p.CourierLongitude != null;
                return new Item(p.Id, "deliveries", p.Status.ToString(), gps ? "GPS" : "Pickup",
                    gps ? p.CourierLatitude : p.PickupLatitude, gps ? p.CourierLongitude : p.PickupLongitude,
                    p.Late || (p.PickedUpAt == null && (p.ScheduledPickupAt ?? p.CreatedAt) < now.AddMinutes(-15)), p.Issue);
            }));
        }
        if (actor.Has("drivers.view"))
        {
            var ids = matching.Online();
            var drivers = await db.Drivers.Where(d => ids.Contains(d.UserId) && d.IsAvailable &&
                    db.Users.Any(u => u.Id == d.UserId && u.IsActive && u.Role == Role.Driver))
                .OrderBy(d => d.Id).Take(Limit + 1).Select(d => new { d.Id, d.UserId }).ToListAsync(ct);
            Add("drivers", drivers.Select(d =>
            {
                var point = matching.Current(d.UserId);
                return new Item(d.Id, "drivers", "Available", "Nearby matching", point?.Latitude, point?.Longitude);
            }).Where(d => d.Lat != null));
        }
        if (layers.Count == 0) throw new ApiException(403, "An operations viewing permission is required.");
        return new { at = now, layers, limited, items = items.OrderByDescending(i => i.Issue).ThenByDescending(i => i.Delayed),
            conditions = actor.Has("orders.view") ? conditions.Active : null };
    }

    public record Report(string Traffic, bool Rain);

    [HttpPost("conditions")]
    public async Task<object> ReportConditions(Report report, CancellationToken ct)
    {
        var actor = await access.Require(UserId, "orders.manage", ct);
        if (report.Traffic is not ("Normal" or "Busy" or "Heavy")) throw new ApiException(400, "Choose a traffic level.");
        db.AdminAudits.Add(new AdminAudit
        {
            ActorId = UserId, ActorName = actor.FullName, Resource = "orders", TargetId = UserId,
            Action = "Updated delivery conditions", Reason = $"{report.Traffic} traffic, {(report.Rain ? "rain" : "dry")} for one hour."
        });
        await db.SaveChangesAsync(ct);
        conditions.Set(report.Traffic, report.Rain);
        return new { saved = true };
    }
}

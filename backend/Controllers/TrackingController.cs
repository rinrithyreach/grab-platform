using System.ComponentModel.DataAnnotations;
using Grab.Api.Data;
using Grab.Api.DTOs;
using Grab.Api.Middleware;
using Grab.Api.Models;
using Grab.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Controllers;

[ApiController, Route("api/plus"), Authorize]
public sealed class TrackingController(GrabDbContext db) : ApiControllerBase
{
    private static ApiException Missing() => new(404, "Tracking is unavailable or expired.");

    [HttpPost("share/{kind}/{id:guid}"), Authorize(Roles = "Customer")]
    public async Task<object> Share(string kind, Guid id, [FromQuery] bool revoke, CancellationToken ct)
    {
        var key = revoke ? (Guid?)null : Guid.NewGuid();
        if (kind == "ride")
        {
            var ride = await db.Rides.SingleOrDefaultAsync(x => x.Id == id && x.CustomerId == UserId, ct) ?? throw Missing();
            if (ride.Status is RideStatus.Cancelled or RideStatus.Completed) throw Missing();
            ride.ShareKey = key;
            ride.ShareUntil = DateTimeOffset.UtcNow.AddHours(6);
        }
        else if (kind == "parcel")
        {
            var delivery = await db.ParcelDeliveries.Include(x => x.Stops).SingleOrDefaultAsync(x => x.CustomerId == UserId &&
                x.Stops.Any(s => s.Id == id) && x.Status != ParcelDeliveryStatus.Cancelled, ct) ?? throw Missing();
            var stop = delivery.Stops.Single(x => x.Id == id);
            stop.ShareKey = key;
            stop.ShareUntil = DateTimeOffset.UtcNow.AddHours(48);
            delivery.UpdatedAt = DateTimeOffset.UtcNow;
        }
        else throw Missing();
        await db.SaveChangesAsync(ct);
        return new { key };
    }

    public record Link(Guid Key);
    [AllowAnonymous, HttpPost("track"), EnableRateLimiting("delivery-quote")]
    public async Task<object> Track(Link r, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var ride = await db.Rides.AsNoTracking().SingleOrDefaultAsync(x => x.ShareKey == r.Key && x.ShareUntil > now, ct);
        if (ride != null && ride.Status is RideStatus.Pending or RideStatus.Accepted or RideStatus.InProgress)
            return new { kind = "Ride", ride.Status, ride.PickupLocation, ride.Destination, location = ride.Dto().DriverLocation, until = ride.ShareUntil };
        var parcel = await db.ParcelDeliveries.AsNoTracking().Include(p => p.Stops).SingleOrDefaultAsync(x => x.Status != ParcelDeliveryStatus.Cancelled &&
            x.Stops.Any(s => s.ShareKey == r.Key && s.ShareUntil > now), ct) ?? throw Missing();
        var stop = parcel.Stops.Single(s => s.ShareKey == r.Key);
        var current = parcel.Stops.OrderBy(s => s.RouteRank ?? s.Position).FirstOrDefault(s => s.Status == DeliveryStopStatus.Pending);
        var location = current == stop && parcel.Status == ParcelDeliveryStatus.InTransit && parcel.CourierLatitude.HasValue ?
            new { latitude = parcel.CourierLatitude, longitude = parcel.CourierLongitude, updatedAt = parcel.CourierLocationUpdatedAt } : null;
        return new
        {
            kind = "Parcel",
            status = stop.Status == DeliveryStopStatus.Pending ? parcel.Status.ToString() : stop.Status.ToString(),
            stop.WindowStart,
            stop.WindowEnd,
            canChoose = parcel.Status is ParcelDeliveryStatus.Pending or ParcelDeliveryStatus.Scheduled or ParcelDeliveryStatus.Accepted,
            until = stop.ShareUntil,
            location
        };
    }

    public record Window(Guid Key, DateTimeOffset Start, DateTimeOffset End);
    [AllowAnonymous, HttpPost("window"), EnableRateLimiting("delivery-booking")]
    public async Task<object> WindowChoice(Window r, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var p = await db.ParcelDeliveries.Include(x => x.Stops).SingleOrDefaultAsync(x => x.Stops.Any(s => s.ShareKey == r.Key && s.ShareUntil > now), ct) ?? throw Missing();
        if (p.Status is not (ParcelDeliveryStatus.Pending or ParcelDeliveryStatus.Scheduled or ParcelDeliveryStatus.Accepted) ||
            r.Start < now || r.Start < p.ScheduledPickupAt || r.End < r.Start.AddMinutes(15) || r.End > now.AddDays(8))
            throw new ApiException(409, "Choose a future window of at least 15 minutes after pickup, within eight days. Changes close at pickup.");
        var stop = p.Stops.Single(x => x.ShareKey == r.Key);
        stop.WindowStart = r.Start;
        stop.WindowEnd = r.End;
        var best = Optimize(p, now);
        for (int i = 0; i < best.Length; i++) best[i].RouteRank = i + 1;
        p.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return new { saved = true };
    }

    // At most five stops. Minimize late minutes first, then travel and waiting.
    internal static DeliveryStop[] Optimize(ParcelDelivery p, DateTimeOffset now)
    {
        DeliveryStop[] best = [];
        double score = double.MaxValue;
        void Visit(List<DeliveryStop> path, double lat, double lng, DateTimeOffset clock, double cost)
        {
            if (path.Count == p.Stops.Count && cost < score) { score = cost; best = path.ToArray(); return; }
            foreach (var s in p.Stops.Where(x => !path.Contains(x)))
            {
                var minutes = DeliveryPricing.Kilometres(lat, lng, s.Latitude, s.Longitude) * 3;
                var arrival = clock.AddMinutes(minutes);
                var wait = s.WindowStart > arrival ? (s.WindowStart.Value - arrival).TotalMinutes : 0;
                var late = arrival > s.WindowEnd ? (arrival - s.WindowEnd.Value).TotalMinutes : 0;
                Visit([.. path, s], s.Latitude, s.Longitude, arrival.AddMinutes(wait + 3), cost + minutes + wait * .5 + late * 1000);
            }
        }
        Visit([], p.PickupLatitude, p.PickupLongitude, p.ScheduledPickupAt > now ? p.ScheduledPickupAt.Value : now, 0);
        return best;
    }

    [HttpPost("scan/{id:guid}"), Authorize(Roles = "Merchant")]
    public async Task<object> Scan(Guid id, CancellationToken ct)
    {
        var p = await db.ParcelDeliveries.Include(x => x.Stops).SingleOrDefaultAsync(x => x.CourierMerchant != null &&
            x.CourierMerchant.UserId == UserId && x.Stops.Any(s => s.Id == id), ct) ?? throw Missing();
        var stop = p.Stops.Single(s => s.Id == id);
        var now = DateTimeOffset.UtcNow;
        if (p.Status == ParcelDeliveryStatus.Accepted) stop.PickupScan ??= now;
        else if (p.Status == ParcelDeliveryStatus.InTransit && stop == p.Stops.OrderBy(s => s.RouteRank ?? s.Position).FirstOrDefault(s => s.Status == DeliveryStopStatus.Pending))
            stop.DropScan ??= now;
        else throw new ApiException(409, "Scan at pickup or at the current delivery stop.");
        p.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return new { stop.PickupScan, stop.DropScan };
    }
}

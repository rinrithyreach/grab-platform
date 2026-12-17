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
public sealed class InsightsController(GrabDbContext db, AdminAccessService access) : ApiControllerBase
{
    public record Event(Guid ListingId, bool Added);

    [HttpPost("events"), Authorize(Roles = "Customer"), EnableRateLimiting("delivery-quote")]
    public async Task<object> Record(Event input, CancellationToken ct)
    {
        if (await db.MerchantListings.AnyAsync(x => x.Id == input.ListingId && x.IsPublished, ct))
        {
            db.ShoppingEvents.Add(new ShoppingEvent { ListingId = input.ListingId, CustomerId = UserId, Added = input.Added });
            await db.SaveChangesAsync(ct);
        }
        return new { saved = true };
    }

    private record Booking(DateTimeOffset At, double Lat, double Lng, string Kind);
    private static readonly TimeSpan Zone = TimeSpan.FromHours(7);

    [HttpGet("insights"), Authorize(Roles = "Admin")]
    public async Task<object> Stats(CancellationToken ct)
    {
        await access.Require(UserId, "analytics.view", ct);
        var now = DateTimeOffset.UtcNow;
        var start = now.AddDays(-30);
        var previous = start.AddDays(-30);
        var customers = await db.MerchantOrders.Where(x => x.CustomerId != null && x.Status == MerchantOrderStatus.Delivered &&
            x.UpdatedAt >= previous && (x.Refund == null || x.Refund.Status != "Approved" || x.Refund.Amount != null))
            .Select(x => new { x.CustomerId, x.UpdatedAt }).ToListAsync(ct);
        var cohort = customers.Where(x => x.UpdatedAt < start).Select(x => x.CustomerId).Distinct().ToList();
        var current = customers.Where(x => x.UpdatedAt >= start).GroupBy(x => x.CustomerId).ToList();
        var events = await db.ShoppingEvents.Where(x => x.CreatedAt >= start).Select(x => new { x.CustomerId, x.Added, x.ListingId, x.CreatedAt }).ToListAsync(ct);
        var purchases = await db.MerchantOrders.Where(x => x.CreatedAt >= start && x.CustomerId != null && x.Status != MerchantOrderStatus.Cancelled && x.Status != MerchantOrderStatus.Rejected)
            .SelectMany(o => o.Items.Select(i => new { CustomerId = o.CustomerId!.Value, i.ListingId, o.CreatedAt })).ToListAsync(ct);
        var lookup = purchases.ToLookup(x => (x.CustomerId, x.ListingId));
        var carts = events.Where(x => x.Added).GroupBy(x => (x.CustomerId, x.ListingId)).Select(g => g.MinBy(e => e.CreatedAt)!).ToList();
        var converted = carts.Count(x => lookup[(x.CustomerId, x.ListingId)].Any(p => p.CreatedAt >= x.CreatedAt));
        var bookings = await db.Rides.Where(x => x.CreatedAt >= previous).Select(x => new Booking(x.ScheduledFor ?? x.CreatedAt, x.PickupLatitude, x.PickupLongitude, "Ride")).ToListAsync(ct);
        bookings.AddRange(await db.ParcelDeliveries.Where(x => x.CreatedAt >= previous).Select(x => new Booking(x.ScheduledPickupAt ?? x.CreatedAt, x.PickupLatitude, x.PickupLongitude, "Express")).ToListAsync(ct));
        bookings.AddRange(await db.MerchantOrders.Where(x => x.CreatedAt >= previous && !x.Collect && x.Merchant.PickupLatitude != null && x.Merchant.PickupLongitude != null)
            .Select(x => new Booking(x.ScheduledFor ?? x.CreatedAt, x.Merchant.PickupLatitude!.Value, x.Merchant.PickupLongitude!.Value, "Food")).ToListAsync(ct));
        var next = now.ToOffset(Zone);
        var tomorrow = new DateTimeOffset(next.Year, next.Month, next.Day, 0, 0, 0, Zone).AddDays(1);
        // Kernel regression on 8 same-weekday samples, including zero-demand days.
        var forecast = bookings.Where(x => x.At < now).GroupBy(x => new { x.Kind, lat = Math.Round(x.Lat, 2), lng = Math.Round(x.Lng, 2), hour = x.At.ToOffset(Zone).Hour })
            .Select(g =>
            {
                var counts = g.GroupBy(x => x.At.ToOffset(Zone).Date).ToDictionary(x => x.Key, x => x.Count());
                var days = Enumerable.Range(1, 8).Select(i => new { weight = Math.Exp(-i / 4d), count = counts.GetValueOrDefault(tomorrow.AddDays(-7 * i).Date) }).ToList();
                return new
                {
                    g.Key.Kind,
                    g.Key.hour,
                    g.Key.lat,
                    g.Key.lng,
                    samples = days.Sum(x => x.count),
                    expected = Math.Round(days.Sum(x => x.count * x.weight) / days.Sum(x => x.weight), 2)
                };
            }).Where(x => x.samples > 0).OrderByDescending(x => x.expected).Take(20);
        return new
        {
            buyers = current.Count,
            repeat = current.Count(g => g.Count() > 1),
            prior = cohort.Count,
            retained = cohort.Intersect(current.Select(g => g.Key)).Count(),
            views = events.Count(e => !e.Added),
            carts = carts.Count,
            converted,
            abandoned = carts.Count - converted,
            date = DateOnly.FromDateTime(tomorrow.Date),
            forecast
        };
    }
}

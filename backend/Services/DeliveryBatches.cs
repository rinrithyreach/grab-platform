using Grab.Api.Data;
using Grab.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Services;

internal static class DeliveryBatches
{
    internal record Pair(Guid FirstId, Guid SecondId, double ExtraKm, double SavedKm, decimal Earnings);

    internal static IQueryable<MerchantOrder> Ready(GrabDbContext db) =>
        db.MerchantOrders.Where(o => o.Merchant.Service == MerchantServiceKind.GrabFood &&
            o.DriverRequested && o.DriverId == null && o.Status == MerchantOrderStatus.Accepted &&
            o.ReadyAt != null && o.ScheduledFor == null && o.DeliveryLatitude != null &&
            o.DeliveryLongitude != null && o.DistanceKm != null);

    // Compare both possible stop sequences. Starting with the nearer stop minimizes total travel.
    // Send only aggregate distances to unassigned drivers, never destinations or customer details.
    internal static Pair? Plan(MerchantOrder a, MerchantOrder b)
    {
        if (a.MerchantId != b.MerchantId || a.Id == b.Id) return null;
        if (a.DistanceKm > b.DistanceKm || a.DistanceKm == b.DistanceKm && a.Id.CompareTo(b.Id) > 0)
            (a, b) = (b, a);
        var leg = DeliveryPricing.Kilometres(a.DeliveryLatitude!.Value, a.DeliveryLongitude!.Value,
            b.DeliveryLatitude!.Value, b.DeliveryLongitude!.Value);
        var detour = Math.Max(0, a.DistanceKm!.Value + leg - b.DistanceKm!.Value);
        var saved = b.DistanceKm.Value - leg;
        if (leg > 2 || detour > 1 || saved < 0.1) return null;
        return new(a.Id, b.Id, Math.Round(detour, 1), Math.Round(saved, 1), a.DeliveryFee + b.DeliveryFee);
    }

    internal static async Task<List<Pair>> Suggest(GrabDbContext db, List<Guid> visible, CancellationToken ct)
    {
        if (visible.Count < 2) return [];
        var jobs = await Ready(db).AsNoTracking().Where(o => visible.Contains(o.Id))
            .Select(o => new MerchantOrder { Id = o.Id, MerchantId = o.MerchantId, DistanceKm = o.DistanceKm,
                DeliveryLatitude = o.DeliveryLatitude, DeliveryLongitude = o.DeliveryLongitude, DeliveryFee = o.DeliveryFee })
            .ToListAsync(ct);
        var candidates = new List<Pair>();
        for (int i = 0; i < jobs.Count; i++)
            for (int j = i + 1; j < jobs.Count; j++)
                if (Plan(jobs[i], jobs[j]) is Pair pair) candidates.Add(pair);
        var selected = new HashSet<Guid>();
        var result = new List<Pair>();
        foreach (var pair in candidates.OrderByDescending(p => p.SavedKm).ThenBy(p => p.ExtraKm).ThenBy(p => p.FirstId))
        {
            if (selected.Contains(pair.FirstId) || selected.Contains(pair.SecondId)) continue;
            selected.Add(pair.FirstId);
            selected.Add(pair.SecondId);
            result.Add(pair);
        }
        return result;
    }

    internal static async Task Release(GrabDbContext db, Driver driver, Guid finished, CancellationToken ct)
    {
        driver.IsAvailable = !await db.MerchantOrders.AnyAsync(o => o.Id != finished && o.DriverId == driver.Id &&
            (o.Status == MerchantOrderStatus.Accepted || o.Status == MerchantOrderStatus.OnTheWay), ct);
        // Even false -> false must check the driver rowversion when two handoffs race.
        db.Entry(driver).Property(d => d.IsAvailable).IsModified = true;
    }
}

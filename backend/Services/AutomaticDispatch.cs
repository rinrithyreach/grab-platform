using Grab.Api.Data;
using Grab.Api.Middleware;
using Grab.Api.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Services;

// Like nearby GPS, offers are ephemeral on the single API host. Only existing SQL claim
// transactions can assign work. Missing an offer never locks a job or driver.
public sealed class AutomaticDispatch(DriverMatching matching, IHubContext<LiveHub> hub, TimeProvider clock)
{
    private sealed record Request(Guid Id, double? Lat, double? Lng, RideVehicleType? Vehicle,
        DateTimeOffset? Ready, DateTimeOffset Queued);
    public sealed record Offer(Guid Id, Guid JobId, DateTimeOffset ExpiresAt);
    private readonly SemaphoreSlim rounds = new(1, 1);
    private readonly Dictionary<Guid, Offer> byDriver = [];
    private readonly Dictionary<Guid, HashSet<Guid>> tried = [];

    public Offer? Current(Guid user)
    {
        lock (byDriver)
            return byDriver.TryGetValue(user, out var offer) && offer.ExpiresAt > clock.GetUtcNow() &&
                matching.Current(user) != null ? offer : null;
    }

    public bool Offered(Guid job)
    {
        lock (byDriver)
            return byDriver.Any(p => p.Value.JobId == job && p.Value.ExpiresAt > clock.GetUtcNow() && matching.Current(p.Key) != null);
    }

    public void Pass(Guid user, Guid offerId)
    {
        lock (byDriver)
        {
            if (Current(user)?.Id != offerId)
                throw new ApiException(409, "This offer has ended. Check your available jobs.");
            byDriver.Remove(user);
        }
    }

    public async Task Refresh(GrabDbContext db, CancellationToken ct)
    {
        await rounds.WaitAsync(ct);
        List<(Guid User, Guid Job)> notify = [];
        try
        {
            var drivers = await matching.Candidates(db, ct);
            if (drivers.Count == 0)
            {
                lock (byDriver) byDriver.Clear();
                if (tried.Count == 0) return;
            }
            var now = clock.GetUtcNow();
            var requests = await db.Rides.InDispatchWindow(now)
                .Where(r => r.Status == RideStatus.Pending && r.DriverId == null && r.MerchantId == null)
                .Select(r => new Request(r.Id, r.PickupLatitude, r.PickupLongitude, r.VehicleType,
                    r.ScheduledFor, r.ScheduledFor ?? r.CreatedAt)).ToListAsync(ct);
            var food = await db.MerchantOrders.Where(o => o.DriverRequested && !o.Collect &&
                    o.Status == MerchantOrderStatus.Accepted && o.DriverId == null && o.Merchant.Service == MerchantServiceKind.GrabFood &&
                    (o.ScheduledFor == null || o.ScheduledFor <= now.AddMinutes(30)))
                .Select(o => new { o.Id, o.Merchant.PickupLatitude, o.Merchant.PickupLongitude, o.Merchant.Address,
                    Ready = o.ReadyAt ?? o.EstimatedReadyAt, o.UpdatedAt }).ToListAsync(ct);
            foreach (var o in food)
            {
                var point = FoodDelivery.Pickup(new Merchant { Service = MerchantServiceKind.GrabFood, Address = o.Address,
                    PickupLatitude = o.PickupLatitude, PickupLongitude = o.PickupLongitude });
                requests.Add(new(o.Id, point.Latitude, point.Longitude, null, o.Ready, o.UpdatedAt));
            }

            var open = requests.Select(r => r.Id).ToHashSet();
            foreach (var id in tried.Keys.Where(id => !open.Contains(id)).ToArray()) tried.Remove(id);
            var pairs = requests.SelectMany(r => matching.Rank(drivers, r.Lat, r.Lng, r.Vehicle, r.Ready, now)
                .Select(d => (r.Id, d.UserId, d.Km, Score: d.Score - Math.Clamp((now - r.Queued).TotalMinutes, 0, 15))))
                .OrderBy(p => p.Score).ThenBy(p => p.Km).ThenBy(p => p.UserId).ThenBy(p => p.Id).ToList();
            var eligible = pairs.Select(p => (p.Id, p.UserId)).ToHashSet();
            lock (byDriver)
            {
                foreach (var (user, offer) in byDriver.ToArray())
                    if (offer.ExpiresAt <= now || !eligible.Contains((offer.JobId, user))) byDriver.Remove(user);
                var assigned = byDriver.Values.Select(o => o.JobId).ToHashSet();
                foreach (var pair in pairs)
                {
                    if (assigned.Contains(pair.Id) || byDriver.ContainsKey(pair.UserId) || matching.Current(pair.UserId) == null) continue;
                    if (!tried.TryGetValue(pair.Id, out var seen)) tried[pair.Id] = seen = [];
                    if (!seen.Add(pair.UserId)) continue;
                    byDriver[pair.UserId] = new(Guid.NewGuid(), pair.Id, now.AddSeconds(30));
                    assigned.Add(pair.Id);
                    notify.Add((pair.UserId, pair.Id));
                }
            }
        }
        finally { rounds.Release(); }

        foreach (var (user, job) in notify)
            await hub.Clients.User(user.ToString()).SendAsync("NearbyJob", job, ct);
    }
}

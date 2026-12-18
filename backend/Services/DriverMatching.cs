using Grab.Api.Data;
using Grab.Api.DTOs;
using Grab.Api.Models;
using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;

namespace Grab.Api.Services;

// Positions live only in memory on the API, apart from any location shared on an active trip.
public sealed class DriverMatching
{
    private sealed record Position(double Latitude, double Longitude, DateTimeOffset Until);
    private readonly ConcurrentDictionary<Guid, Position> positions = new();

    public void Update(Guid userId, RideLocationRequest? location)
    {
        if (location == null) positions.TryRemove(userId, out _);
        else positions[userId] = new(location.Latitude, location.Longitude, DateTimeOffset.UtcNow.AddMinutes(2));
    }

    public (double Latitude, double Longitude)? Current(Guid userId) =>
        positions.TryGetValue(userId, out var point) && point.Until > DateTimeOffset.UtcNow
            ? (point.Latitude, point.Longitude) : null;

    public double? Distance(Guid userId, double? latitude, double? longitude)
    {
        if (Current(userId) is not { } point ||
            latitude == null || longitude == null) return null;
        return Math.Round(DeliveryPricing.Kilometres(point.Latitude, point.Longitude, latitude.Value, longitude.Value), 2);
    }

    public void Expire()
    {
        foreach (var position in positions)
            if (position.Value.Until <= DateTimeOffset.UtcNow) positions.TryRemove(position);
    }

    internal Guid[] Online() => positions.Keys.Where(id => Current(id) != null).ToArray();

    internal static double TravelMinutes(double km, string vehicle) => km * 60 / (DriverService.Vehicle(vehicle) switch
    {
        RideVehicleType.Motorcycle => 24d, RideVehicleType.Rickshaw => 17d, _ => 20d
    });

    internal record Candidate(Guid UserId, string VehicleType, int Jobs);

    // Load workload once per dispatch round, not once per open job.
    internal async Task<List<Candidate>> Candidates(GrabDbContext db, CancellationToken ct)
    {
        var ids = Online();
        if (ids.Length == 0) return [];
        var since = DateTimeOffset.UtcNow.AddHours(-1);
        return await db.Drivers.AsNoTracking().Where(d => d.IsAvailable && ids.Contains(d.UserId) &&
            db.Users.Any(u => u.Id == d.UserId && u.IsActive && u.Role == Role.Driver))
            .Select(d => new Candidate(d.UserId, d.VehicleType,
                db.Rides.Count(r => r.DriverId == d.Id && r.Status == RideStatus.Completed && r.CompletedAt >= since)
                    + db.MerchantOrders.Count(o => o.DriverId == d.Id && o.Status == MerchantOrderStatus.Delivered && o.UpdatedAt >= since)
            )).ToListAsync(ct);
    }

    internal IEnumerable<(Guid UserId, double Score, double Km)> Rank(IEnumerable<Candidate> drivers, double? lat,
        double? lng, RideVehicleType? required, DateTimeOffset? ready, DateTimeOffset now)
    {
        var wait = Math.Max(0, (ready - now)?.TotalMinutes ?? 0);
        // Minimize late pickup and unnecessary waiting. A bounded workload penalty spreads comparable jobs.
        foreach (var d in drivers)
        {
            if (required != null && DriverService.Vehicle(d.VehicleType) != required) continue;
            if (Distance(d.UserId, lat, lng) is not double km || km > 10) continue;
            var travel = TravelMinutes(km, d.VehicleType);
            yield return (d.UserId, Math.Max(wait, travel) + 0.25 * Math.Max(0, wait - travel) + Math.Min(6, 2 * d.Jobs), km);
        }
    }

    public async Task<Guid?> Recommend(GrabDbContext db, double? lat, double? lng, RideVehicleType? required, DateTimeOffset? ready) =>
        Rank(await Candidates(db, default), lat, lng, required, ready, DateTimeOffset.UtcNow)
            .OrderBy(x => x.Score).ThenBy(x => x.Km).ThenBy(x => x.UserId).Select(x => (Guid?)x.UserId).FirstOrDefault();
}

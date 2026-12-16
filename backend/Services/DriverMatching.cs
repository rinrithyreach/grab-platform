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

    // An offer is a suggestion. Standard availability, claim and concurrency checks still apply.
    internal static double TravelMinutes(double km, string vehicle) => km * 60 / (DriverService.Vehicle(vehicle) switch
    {
        RideVehicleType.Motorcycle => 24d, RideVehicleType.Rickshaw => 17d, _ => 20d
    });

    public async Task<Guid?> Recommend(GrabDbContext db, double? lat, double? lng, RideVehicleType? required, DateTimeOffset? ready)
    {
        var nearby = positions.Keys.Select(id => new { Id = id, Km = Distance(id, lat, lng) })
            .Where(p => p.Km <= 10).ToDictionary(p => p.Id, p => p.Km!.Value);
        if (nearby.Count == 0) return null;
        var ids = nearby.Keys.ToList();
        var now = DateTimeOffset.UtcNow;
        var since = now.AddHours(-1);
        var wait = Math.Max(0, (ready - now)?.TotalMinutes ?? 0);
        var eligible = await db.Drivers.AsNoTracking().Where(d => d.IsAvailable && ids.Contains(d.UserId) &&
            db.Users.Any(u => u.Id == d.UserId && u.IsActive && u.Role == Role.Driver))
            .Select(d => new { d.UserId, d.VehicleType,
                Jobs = db.Rides.Count(r => r.DriverId == d.Id && r.Status == RideStatus.Completed && r.CompletedAt >= since)
                    + db.MerchantOrders.Count(o => o.DriverId == d.Id && o.Status == MerchantOrderStatus.Delivered && o.UpdatedAt >= since)
            }).ToListAsync();
        // Minimize late pickup and unnecessary waiting. A bounded workload penalty spreads comparable jobs.
        return eligible.Where(d => (required == null || DriverService.Vehicle(d.VehicleType) == required) && Current(d.UserId) != null)
            .OrderBy(d => {
                var travel = TravelMinutes(nearby[d.UserId], d.VehicleType);
                return Math.Max(wait, travel) + 0.25 * Math.Max(0, wait - travel) + Math.Min(6, 2 * d.Jobs);
            }).ThenBy(d => nearby[d.UserId]).ThenBy(d => d.UserId).Select(d => (Guid?)d.UserId).FirstOrDefault();
    }
}

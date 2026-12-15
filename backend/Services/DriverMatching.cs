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
    public async Task<Guid?> Nearest(GrabDbContext db, double? lat, double? lng, RideVehicleType? required)
    {
        var nearby = positions.Keys.Select(id => new { Id = id, Km = Distance(id, lat, lng) })
            .Where(p => p.Km <= 10).OrderBy(p => p.Km).Select(p => p.Id).ToList();
        if (nearby.Count == 0) return null;
        var eligible = await db.Drivers.AsNoTracking().Where(d => d.IsAvailable && nearby.Contains(d.UserId) &&
            db.Users.Any(u => u.Id == d.UserId && u.IsActive && u.Role == Role.Driver))
            .Select(d => new { d.UserId, d.VehicleType }).ToListAsync();
        var ids = eligible.Where(d => required == null || DriverService.Vehicle(d.VehicleType) == required)
            .Select(d => d.UserId).ToHashSet();
        return nearby.Where(ids.Contains).Select(id => (Guid?)id).FirstOrDefault();
    }
}

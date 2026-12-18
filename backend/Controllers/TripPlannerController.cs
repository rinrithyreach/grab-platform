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

[ApiController, Route("api/plus"), Authorize(Roles = "Customer")]
public sealed class TripPlannerController(GrabDbContext db, PlatformSettingsService platform, IHttpClientFactory clients, IConfiguration config) : ApiControllerBase
{
    public record Point([Required, MaxLength(90)] string Name, [Range(-90, 90)] double Lat, [Range(-180, 180)] double Lng);
    public record Plan([Required, MinLength(2), MaxLength(5)] List<Point> Stops, RideVehicleType Vehicle,
        DateTimeOffset? Start, [Range(1, 7)] int Count, bool Weekly, bool Pool, bool Road, decimal? Confirm = null);
    private record Price(double Km, int Minutes, bool Road, int Percent, decimal Fare);
    private async Task<Price> Estimate(Plan plan, CancellationToken ct)
    {
        await platform.RequireService(MerchantServiceKind.GrabRide, ct);
        var now = DateTimeOffset.UtcNow;
        var points = plan.Stops;
        if (!Enum.IsDefined(plan.Vehicle) || points.Any(p => p == null || !double.IsFinite(p.Lat) || !double.IsFinite(p.Lng)) ||
            points.Select(p => (p.Lat, p.Lng)).Distinct().Count() != points.Count)
            throw new ApiException(400, "Choose distinct stops and a valid vehicle.");
        if (plan.Start is DateTimeOffset at && (at < now.AddMinutes(30) || at > now.AddDays(7)) || plan.Count > 1 && plan.Start == null)
            throw new ApiException(400, "Schedule the first ride 30 minutes to seven days ahead.");
        if (plan.Pool && (plan.Start != null || plan.Vehicle != RideVehicleType.Classic || points.Count != 2))
            throw new ApiException(400, "Sharing requires a direct Classic ride now.");
        var direct = points.Zip(points.Skip(1), (a, b) => DeliveryPricing.Kilometres(a.Lat, a.Lng, b.Lat, b.Lng)).Sum();
        if (direct is < 0.05 or > 300) throw new ApiException(400, "Choose a route between 50 m and 300 km.");
        double km = direct;
        var minutes = (int)Math.Ceiling(km * 3);
        var road = false;
        if (plan.Road)
        {
            var url = (config["RideRouterUrl"] ?? "https://router.project-osrm.org").TrimEnd('/');
            var coordinates = string.Join(";", points.Select(p => FormattableString.Invariant($"{p.Lng:F6},{p.Lat:F6}")));
            try
            {
                var result = await clients.CreateClient("road").GetFromJsonAsync<RouteResult>($"{url}/route/v1/driving/{coordinates}?overview=false", ct);
                if (result?.Routes?.FirstOrDefault() is { Distance: > 0, Duration: > 0 } r && r.Distance / 1000 <= direct * 8 && r.Distance / 1000 >= direct * 0.85 && r.Duration <= 86400)
                {
                    km = r.Distance / 1000;
                    minutes = (int)Math.Ceiling(r.Duration / 60);
                    road = true;
                }
            }
            catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { }
        }
        var demand = await db.Rides.InDispatchWindow(now).CountAsync(x => x.Status == RideStatus.Pending && x.VehicleType == plan.Vehicle, ct);
        var available = await db.Drivers.Where(x => x.IsAvailable).Select(x => x.VehicleType).ToListAsync(ct);
        var supply = available.Count(x => DriverService.Vehicle(x) == plan.Vehicle);
        var hour = (plan.Start ?? now).ToOffset(TimeSpan.FromHours(7)).Hour;
        var peak = hour is 7 or 8 or 17 or 18;
        var percent = 100 + (peak ? 15 : 0) + (plan.Start == null ? Math.Clamp(demand - supply, 0, 5) * 10 : 0);
        var (start, rate) = plan.Vehicle switch { RideVehicleType.Motorcycle => (.75m, .35m), RideVehicleType.Rickshaw => (1.25m, .55m), _ => (2m, .85m) };
        return new(Math.Round(km, 3), minutes, road, percent, decimal.Round((start + rate * (decimal)km) * percent / 100, 2, MidpointRounding.AwayFromZero));
    }

    private record RouteResult(List<RoadResult>? Routes);
    private record RoadResult(double Distance, double Duration);

    [HttpPost("estimate"), EnableRateLimiting("delivery-quote")]
    public async Task<object> Quote(Plan plan, CancellationToken ct) => await Estimate(plan, ct);

    [HttpPost("trips"), EnableRateLimiting("delivery-booking")]
    public async Task<IActionResult> Book(Plan plan, CancellationToken ct)
    {
        var price = await Estimate(plan, ct);
        if (plan.Confirm != price.Fare) throw new ApiException(409, "Fare changed. Review the new estimate.");
        var a = plan.Stops.First();
        var b = plan.Stops.Last();
        if (plan.Pool)
        {
            var match = await db.Rides.InDispatchWindow(DateTimeOffset.UtcNow).Where(x => x.Pool && x.Status == RideStatus.Pending &&
                x.CoRiderId == null && x.CustomerId != UserId && x.PickupLatitude == a.Lat && x.PickupLongitude == a.Lng &&
                x.DestinationLatitude == b.Lat && x.DestinationLongitude == b.Lng && x.Fare <= price.Fare * 2)
                .OrderBy(x => x.CreatedAt).FirstOrDefaultAsync(ct);
            if (match != null)
            {
                match.CoRiderId = UserId;
                db.PushNotices.Add(new PushNotice { UserId = match.CustomerId!.Value, Title = "Shared Classic matched", Path = "/plus/trips" });
                await db.SaveChangesAsync(ct);
                return StatusCode(201, new { matched = true });
            }
        }
        for (int n = 0; n < plan.Count; n++)
        {
            var ride = new Ride
            {
                CustomerId = UserId,
                PickupLocation = a.Name,
                PickupLatitude = a.Lat,
                PickupLongitude = a.Lng,
                Destination = b.Name,
                DestinationLatitude = b.Lat,
                DestinationLongitude = b.Lng,
                Pool = plan.Pool,
                ScheduledFor = plan.Start?.AddDays(n * (plan.Weekly ? 7 : 1)),
                VehicleType = plan.Vehicle,
                Fare = price.Fare,
                Multiplier = price.Percent,
                StartPin = FoodDelivery.NewPin(),
                DistancePriced = true,
                Waypoints = plan.Stops.Count > 2 ? System.Text.Json.JsonSerializer.Serialize(plan.Stops.Skip(1).SkipLast(1).Select(s => new RideWaypoint(s.Name, s.Lat, s.Lng))) : null,
                RoadKm = price.Road ? price.Km : null,
                TripMinutes = price.Minutes
            };
            // Earlier unpaid cancellation fees are collected with the first trip of the plan.
            if (n == 0) await RideService.CarryDueFees(db, UserId, ride, ct);
            db.Rides.Add(ride);
        }
        await db.SaveChangesAsync(ct);
        return StatusCode(201, new { matched = false });
    }

    [HttpGet("trips")]
    public async Task<object> Mine(CancellationToken ct)
    {
        var trips = await db.Rides.Where(x => x.CustomerId == UserId || x.CoRiderId == UserId)
            .OrderByDescending(x => x.Status == RideStatus.Accepted || x.Status == RideStatus.InProgress || x.Status == RideStatus.Pending)
            .ThenByDescending(x => x.CreatedAt).Take(60).ToListAsync(ct);
        return trips.Select(x => new
        {
            x.Id,
            x.PickupLocation,
            x.Destination,
            waypoints = x.Dto().Waypoints,
            x.Status,
            x.ScheduledFor,
            x.TripMinutes,
            x.Pool,
            x.RoadKm,
            x.Multiplier,
            location = x.Dto().DriverLocation,
            matched = x.CoRiderId != null,
            guest = x.CoRiderId == UserId,
            x.Fare,
            share = x.CoRiderId == null ? x.Fare : x.CoRiderId == UserId ? decimal.Floor(x.Fare * 50) / 100 : x.Fare - decimal.Floor(x.Fare * 50) / 100,
            pin = x.Status == RideStatus.Accepted ? x.StartPin : null,
            shared = x.ShareKey != null && x.ShareUntil > DateTimeOffset.UtcNow
        });
    }

    [HttpPost("leave/{id:guid}")]
    public async Task<object> Leave(Guid id, CancellationToken ct)
    {
        var ride = await db.Rides.SingleOrDefaultAsync(x => x.Id == id && x.CoRiderId == UserId && x.Status == RideStatus.Pending, ct)
            ?? throw new ApiException(409, "Only a pending match can be left.");
        ride.CoRiderId = null;
        await db.SaveChangesAsync(ct);
        return new { saved = true };
    }
}

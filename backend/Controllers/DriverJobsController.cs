using Grab.Api.Data;
using Grab.Api.DTOs;
using Grab.Api.Middleware;
using Grab.Api.Models;
using Grab.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Controllers;

[ApiController, Route("api/driver-jobs")]
public sealed class DriverJobsController(GrabDbContext db, DriverMatching matching, AutomaticDispatch offers) : ApiControllerBase
{
    private async Task<Driver> Driver(CancellationToken ct) =>
        await db.Drivers.SingleOrDefaultAsync(d => d.UserId == UserId, ct)
        ?? throw new ApiException(403, "Driver profile required.");

    [HttpPost("{id:guid}/request"), Authorize(Roles = "Merchant")]
    public async Task<object> RequestDriver(Guid id, CancellationToken ct)
    {
        var order = await db.MerchantOrders.SingleOrDefaultAsync(o => o.Id == id && o.Merchant.UserId == UserId
            && o.Merchant.Service == MerchantServiceKind.GrabFood, ct) ?? throw new ApiException(404, "Food order not found.");
        if (order.Collect || order.Status != MerchantOrderStatus.Accepted || order.DriverId != null) throw new ApiException(409, "Order is not available for dispatch.");
        if (order.ScheduledFor > DateTimeOffset.UtcNow.AddMinutes(30)) throw new ApiException(409,"Dispatch within 30 minutes of the scheduled time.");
        order.DriverRequested = true;
        order.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return new { saved = true };
    }

    // Only aggregate vehicle categories are public, never driver details.
    [HttpGet("vehicles"), AllowAnonymous]
    public async Task<object> Vehicles(CancellationToken ct)
    {
        var types = await db.Drivers.Where(d => d.IsAvailable && db.Users.Any(u => u.Id == d.UserId && u.IsActive))
            .Select(d => d.VehicleType).Distinct().ToListAsync(ct);
        return types.Select(DriverService.Vehicle).Distinct();
    }

    [HttpPost("nearby"), Authorize(Roles = "Driver")]
    public async Task<object> Nearby([FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] RideLocationRequest? point, CancellationToken ct)
    {
        var driver = await Driver(ct);
        if (point != null && !driver.IsAvailable) throw new ApiException(409, "Finish your current job before matching again.");
        matching.Update(UserId, point);
        if (point == null) await offers.Refresh(db, ct);
        return new { enabled = point != null };
    }

    [HttpPost("offers/{offerId:guid}/pass"), Authorize(Roles = "Driver")]
    public async Task<object> Pass(Guid offerId, CancellationToken ct)
    {
        offers.Pass(UserId, offerId);
        await offers.Refresh(db, ct);
        return new { saved = true };
    }

    [HttpGet, Authorize(Roles = "Driver")]
    public async Task<object> Jobs([FromServices] ArrivalForecast forecast, CancellationToken ct)
    {
        var driver = await Driver(ct);
        var point = driver.IsAvailable ? matching.Current(UserId) : null;
        var (lat, lng) = point ?? (0d, 0d);
        var nearby = point != null;
        var offer = nearby ? offers.Current(UserId) : null;
        var offeredId = offer?.JobId;
        const double radians = Math.PI / 180;
        // Order by the dot product of the two unit vectors, then apply the feed limit in SQL.
        var north = Math.Sin(lat * radians);
        var east = Math.Cos(lat * radians);
        var food = await db.MerchantOrders.AsNoTracking()
            .Where(o => (o.DriverId == driver.Id && (o.Status == MerchantOrderStatus.Accepted || o.Status == MerchantOrderStatus.OnTheWay))
                || (driver.IsAvailable && o.DriverRequested && o.DriverId == null && o.Status == MerchantOrderStatus.Accepted))
            .OrderByDescending(o => o.Id == offeredId)
            .ThenByDescending(o => nearby && o.Merchant.PickupLatitude.HasValue && o.Merchant.PickupLongitude.HasValue
                ? north * Math.Sin(o.Merchant.PickupLatitude.Value * radians)
                  + east * Math.Cos(o.Merchant.PickupLatitude.Value * radians) * Math.Cos((o.Merchant.PickupLongitude.Value - lng) * radians)
                : -2.0)
            .ThenBy(o => o.CreatedAt).ThenBy(o => o.Id).Take(50)
            .Select(o => new { o.Id, o.Status, o.DeliveryFee, o.Merchant.PickupLatitude, o.Merchant.PickupLongitude, o.EstimatedReadyAt, o.ReadyAt, o.EstimatedDeliveryAt,
                requiresPin = o.DeliveryPin != null, o.DistanceKm,
                latitude = o.DriverId == driver.Id ? o.DeliveryLatitude : null, longitude = o.DriverId == driver.Id ? o.DeliveryLongitude : null, issue = o.DriverId == driver.Id ? o.DeliveryIssue : null, merchant = o.Merchant.BusinessName, pickup = o.Merchant.Address,
                assigned = o.DriverId == driver.Id, address = o.DriverId == driver.Id ? o.DeliveryAddress : null,
                cashDue = o.DriverId == driver.Id && o.PaymentMethod == OrderPaymentMethod.Cash ? o.Total : 0,
                o.Currency, o.ExchangeRate,
                phone = o.DriverId == driver.Id ? o.GuestPhone ?? db.Users.Where(u => u.Id == o.CustomerId).Select(u => u.PhoneNumber).FirstOrDefault() : null }).ToListAsync(ct);
        var vehicle = DriverService.Vehicle(driver.VehicleType);
        var rides = await db.Rides.AsNoTracking().InDispatchWindow(DateTimeOffset.UtcNow)
            .Where(r => (r.DriverId == driver.Id && (r.Status == RideStatus.Accepted || r.Status == RideStatus.InProgress))
                || (driver.IsAvailable && r.Status == RideStatus.Pending && r.VehicleType == vehicle))
            .OrderByDescending(r => r.Id == offeredId)
            .ThenByDescending(r => nearby
                ? north * Math.Sin(r.PickupLatitude * radians)
                  + east * Math.Cos(r.PickupLatitude * radians) * Math.Cos((r.PickupLongitude - lng) * radians)
                : -2.0)
            .ThenBy(r => r.CreatedAt).ThenBy(r => r.Id).Take(50).ToListAsync(ct);
        var pickupKm = new Dictionary<Guid, double>();
        if (nearby)
        {
            foreach (var ride in rides)
                if (matching.Distance(UserId, ride.PickupLatitude, ride.PickupLongitude) is double km)
                    pickupKm[ride.Id] = km;
            foreach (var job in food)
                if (matching.Distance(UserId, job.PickupLatitude, job.PickupLongitude) is double km)
                    pickupKm[job.Id] = km;
        }
        var active = rides.FirstOrDefault(r => r.DriverId == driver.Id);
        var rider = active == null ? null : active.CustomerId.HasValue
            ? await db.Users.AsNoTracking().Where(u => u.Id == active.CustomerId)
                .Select(u => new { rideId = active.Id, name = u.FullName, phone = u.PhoneNumber }).SingleAsync(ct)
            : new { rideId = active.Id, name = active.GuestName ?? "Guest", phone = active.GuestPhone ?? "" };
        var rideTotal = await db.Rides.Where(r => r.DriverId == driver.Id && r.Status == RideStatus.Completed).SumAsync(r => r.Fare, ct);
        var foodTotal = await db.MerchantOrders.Where(o => o.DriverId == driver.Id && o.Status == MerchantOrderStatus.Delivered).SumAsync(o => o.DeliveryFee, ct);
        var batches = await DeliveryBatches.Suggest(db, food.Where(o => !o.assigned && o.ReadyAt != null).Select(o => o.Id).ToList(), ct);
        var pickupMinutes = pickupKm.ToDictionary(x => x.Key, x => Math.Max(1, (int)Math.Ceiling(DriverMatching.TravelMinutes(x.Value, driver.VehicleType))));
        if (!driver.IsAvailable) food = food.OrderBy(o => o.DistanceKm).ThenBy(o => o.Id).ToList();
        if (!food.Any(o => o.Id == offeredId) && !rides.Any(r => r.Id == offeredId)) offer = null;
        var assigned = food.Where(o => o.assigned).Select(o => o.Id).ToList();
        Dictionary<Guid, ArrivalDto> arrivals = assigned.Count == 0 ? [] :
            await forecast.Food(await db.MerchantOrders.AsNoTracking().Where(o => assigned.Contains(o.Id) && o.DriverId == driver.Id).ToListAsync(ct), ct);
        return new { driver.IsAvailable, driver.VehicleType, food, pickupKm, pickupMinutes, batches, rider,
            rides = rides.Select(r => r.Dto()), rideTotal, foodTotal, offer, serverTime = DateTimeOffset.UtcNow, arrivals };
    }

    [HttpGet("demand"), Authorize(Roles = "Driver,Admin")]
    public async Task<object> Demand([FromServices] AdminAccessService access, CancellationToken ct)
    {
        bool includeRides;
        if (UserRole == Role.Admin)
            includeRides = (await access.Require(UserId, "orders.view", ct)).Has("rides.view");
        else
        {
            await Driver(ct);
            includeRides = true;
        }
        var now = DateTimeOffset.UtcNow;
        // Snap pickups to ~2 km cells. No individual pickup, destination, or driver coordinates leave this endpoint.
        var cells = new Dictionary<(int Y, int X), (int Rides, int Food)>();
        if (includeRides)
        {
            var rides = await db.Rides.InDispatchWindow(now).Where(r => r.Status == RideStatus.Pending)
                .GroupBy(r => new { Y = Math.Floor(r.PickupLatitude * 50), X = Math.Floor(r.PickupLongitude * 50) })
                .Select(g => new { g.Key.Y, g.Key.X, Count = g.Count() }).ToListAsync(ct);
            foreach (var r in rides) cells[((int)r.Y, (int)r.X)] = (r.Count, 0);
        }
        var stores = await db.MerchantOrders.Where(o => o.DriverRequested && o.DriverId == null &&
                o.Status == MerchantOrderStatus.Accepted && o.Merchant.Service == MerchantServiceKind.GrabFood)
            .GroupBy(o => new { o.MerchantId, o.Merchant.PickupLatitude, o.Merchant.PickupLongitude, o.Merchant.Address })
            .Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        int unmapped = 0;
        foreach (var store in stores)
        {
            var pickup = FoodDelivery.Pickup(new Merchant { Service = MerchantServiceKind.GrabFood,
                Address = store.Key.Address, PickupLatitude = store.Key.PickupLatitude, PickupLongitude = store.Key.PickupLongitude });
            if (pickup is not (double lat, double lng)) { unmapped += store.Count; continue; }
            var key = ((int)Math.Floor(lat * 50), (int)Math.Floor(lng * 50));
            var counts = cells.GetValueOrDefault(key);
            cells[key] = (counts.Rides, counts.Food + store.Count);
        }
        return new { at = now, unmapped, includeRides, cells = cells.Select(c => new {
            lat = (c.Key.Y + 0.5) / 50, lng = (c.Key.X + 0.5) / 50, c.Value.Rides, c.Value.Food
        }).OrderByDescending(c => c.Rides + c.Food) };
    }

    public record BatchClaim(Guid FirstId, Guid SecondId);

    [HttpPost("batch"), Authorize(Roles = "Driver")]
    public async Task<object> Batch(BatchClaim request, CancellationToken ct)
    {
        var driver = await Driver(ct);
        var jobs = await DeliveryBatches.Ready(db).Where(o => o.Id == request.FirstId || o.Id == request.SecondId).ToListAsync(ct);
        if (!driver.IsAvailable || jobs.Count != 2 || DeliveryBatches.Plan(jobs[0], jobs[1]) is not { } plan)
            throw new ApiException(409, "These deliveries can no longer be combined. Refresh the available jobs.");
        foreach (var order in jobs)
        {
            order.DriverId = driver.Id;
            order.DriverRequested = false;
            order.DeliveryIssue = null;
            order.UpdatedAt = DateTimeOffset.UtcNow;
        }
        driver.IsAvailable = false;
        await db.SaveChangesAsync(ct);
        return plan;
    }

    [HttpPost("{id:guid}/{actionName:regex(^(claim|pickup|deliver)$)}"), Authorize(Roles = "Driver")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("food-handoff")]
    public async Task<object> Move(Guid id, string actionName, CancellationToken ct,
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] DeliveryConfirmation? confirmation = null)
    {
        var driver = await Driver(ct);
        var order = await db.MerchantOrders.SingleOrDefaultAsync(o => o.Id == id && o.Merchant.Service == MerchantServiceKind.GrabFood, ct)
            ?? throw new ApiException(404, "Order not found.");
        if (actionName == "claim" && order.DriverRequested && order.DriverId == null && driver.IsAvailable && order.Status == MerchantOrderStatus.Accepted)
        {
            order.DeliveryIssue = null;
            order.DriverId = driver.Id;
            order.DriverRequested = false;
            driver.IsAvailable = false;
        }
        else if (actionName == "pickup" && order.DriverId == driver.Id && order.Status == MerchantOrderStatus.Accepted)
            FoodDelivery.PickUp(order);
        else if (actionName == "deliver" && order.DriverId == driver.Id && order.Status == MerchantOrderStatus.OnTheWay && order.DeliveryIssue == null)
        {
            FoodDelivery.Confirm(order, confirmation?.DeliveryPin);
            order.Status = MerchantOrderStatus.Delivered;
            await Accounting.Complete(db, order, ct);
            await DeliveryBatches.Release(db, driver, order.Id, ct);
            order.DriverLatitude = order.DriverLongitude = null;
            order.DriverUpdatedAt = null;
        }
        else throw new ApiException(409, "This job is unavailable or has changed.");
        order.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return new { saved = true };
    }

    [HttpPatch("{id:guid}/location"), Authorize(Roles = "Driver")]
    public Task<object> Location(Guid id, RideLocationRequest location, CancellationToken ct) => Share(id, location, ct);

    [HttpDelete("{id:guid}/location"), Authorize(Roles = "Driver")]
    public Task<object> Stop(Guid id, CancellationToken ct) => Share(id, null, ct);

    private async Task<object> Share(Guid id, RideLocationRequest? point, CancellationToken ct)
    {
        var driver = await Driver(ct);
        var order = await db.MerchantOrders.SingleOrDefaultAsync(o => o.Id == id && o.DriverId == driver.Id
            && o.Status == MerchantOrderStatus.OnTheWay && o.DeliveryIssue == null, ct) ?? throw new ApiException(404, "Active job not found.");
        order.DriverLatitude = point?.Latitude;
        order.DriverLongitude = point?.Longitude;
        order.DriverUpdatedAt = point == null ? null : DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return new { saved = true };
    }
}

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Grab.Api.Data;
using Grab.Api.DTOs;
using Grab.Api.Interfaces;
using Grab.Api.Middleware;
using Grab.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Services;
internal static class RideDispatch
{
    // Immediate bookings are visible for 15 minutes. Scheduled bookings open
    // 15 minutes before pickup and remain available until 15 minutes after it.
    internal static IQueryable<Ride> InDispatchWindow(this IQueryable<Ride> rides, DateTimeOffset now) =>
        rides.Where(r => r.Status != RideStatus.Pending ||
            ((r.ScheduledFor ?? r.CreatedAt) > now.AddMinutes(-15) &&
            (r.ScheduledFor == null || r.ScheduledFor <= now.AddMinutes(15))));

    internal static bool Open(Ride ride, DateTimeOffset now) =>
        (ride.ScheduledFor ?? ride.CreatedAt) > now.AddMinutes(-15) && !(ride.ScheduledFor > now.AddMinutes(15));
}

public class RideService(GrabDbContext db, PlatformSettingsService platform, AdminAccessService access, WalletService wallet) : IRideService
{
    internal const string FeeCharged = "Charged", FeeDue = "Due", FeeCarried = "Carried";

    private static RideVehicleType MerchantVehicleType(Merchant merchant) =>
        Enum.TryParse<RideVehicleType>(merchant.Category, out var selected) && Enum.IsDefined(selected)
            ? selected : RideVehicleType.Motorcycle;

    private async Task<Merchant> RideMerchant(Guid userId, CancellationToken ct) =>
        await db.Merchants.SingleOrDefaultAsync(m => m.UserId == userId && m.Approval == "Approved" && m.Service == MerchantServiceKind.GrabRide, ct)
        ?? throw new ApiException(403, "Only registered GrabRide merchants can receive ride requests.");

    public async Task<MerchantRideInboxDto> MerchantInbox(Guid userId, CancellationToken ct)
    {
        var merchant = await RideMerchant(userId, ct);
        var vehicleType = MerchantVehicleType(merchant);
        var active = await db.Rides.AsNoTracking().Include(r => r.Merchant)
            .SingleOrDefaultAsync(r => r.MerchantId == merchant.Id && (r.Status == RideStatus.Accepted || r.Status == RideStatus.InProgress), ct);
        if (active is not null)
        {
            // The accepted ride shows the rider phone so the merchant can call them at pickup.
            var customer = active.CustomerId is Guid customerId
                ? await db.Users.Where(u => u.Id == customerId).Select(u => new { u.FullName, u.PhoneNumber }).SingleAsync(ct)
                : new { FullName = active.GuestName ?? "Guest", PhoneNumber = active.GuestPhone ?? "" };
            return new([], new(active.Dto(), customer.FullName, customer.PhoneNumber));
        }
        var pending = await db.Rides.AsNoTracking().InDispatchWindow(DateTimeOffset.UtcNow)
            .Where(r => r.Status == RideStatus.Pending && r.VehicleType == vehicleType && r.DriverId == null && r.MerchantId == null
                && !db.RideMerchantResponses.Any(response => response.RideId == r.Id && response.MerchantId == merchant.Id))
            .OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id).Take(25)
            .Select(r => new { Ride = r, Name = r.GuestName ?? db.Users.Where(u => u.Id == r.CustomerId).Select(u => u.FullName).First() }).ToListAsync(ct);
        return new(pending.Select(row => new MerchantRideRequestDto(row.Ride.Dto(), row.Name)).ToList(), null);
    }

    public async Task<MerchantRideInboxDto> MerchantRespond(Guid userId, Guid rideId, bool accept, CancellationToken ct)
    {
        var merchant = await RideMerchant(userId, ct);
        var ride = await db.Rides.SingleOrDefaultAsync(r => r.Id == rideId, ct) ?? throw new ApiException(404, "Ride not found.");
        var previous = await db.RideMerchantResponses.SingleOrDefaultAsync(r => r.RideId == rideId && r.MerchantId == merchant.Id, ct);
        if (previous is not null)
        {
            if (previous.Accepted == accept) return await MerchantInbox(userId, ct);
            throw new ApiException(409, "You have already responded to this request.");
        }
        if (!RideDispatch.Open(ride, DateTimeOffset.UtcNow) || ride.Status != RideStatus.Pending || ride.DriverId is not null || ride.MerchantId is not null)
            throw new ApiException(409, "This ride request is no longer available.");
        if (ride.VehicleType != MerchantVehicleType(merchant))
            throw new ApiException(403, "This ride requires a different vehicle type.");
        if (accept)
        {
            if (await db.RideMerchantResponses.AnyAsync(r => r.MerchantId == merchant.Id && r.IsActive, ct))
                throw new ApiException(409, "Finish or cancel your current ride before accepting another.");
            ride.MerchantId = merchant.Id;
            ride.Merchant = merchant;
            ride.Status = RideStatus.Accepted;
            ride.AcceptedAt = DateTimeOffset.UtcNow;
        }
        db.RideMerchantResponses.Add(new RideMerchantResponse { RideId = rideId, MerchantId = merchant.Id, Accepted = accept, IsActive = accept });
        // The ride rowversion and filtered unique indexes make simultaneous claims atomic.
        await db.SaveChangesAsync(ct);
        return await MerchantInbox(userId, ct);
    }

    public async Task<RideDto> Book(Guid customerId, BookRideRequest r, CancellationToken ct)
    {
        var ride = await NewRide(customerId, r, ct);
        await CarryDueFees(db, customerId, ride, ct);
        db.Rides.Add(ride);
        await db.SaveChangesAsync(ct);
        return ride.Dto();
    }

    /// <summary>A ride without an account. The guest keeps a one-time token to track or cancel it.</summary>
    public async Task<GuestRideResponse> BookGuest(GuestRideRequest r, CancellationToken ct)
    {
        var name = r.ContactName?.Trim() ?? "";
        if (name.Length is < 2 or > 120 || !name.Any(char.IsLetter) || name.Any(char.IsControl))
            throw new ApiException(400, "Enter your full name (2 to 120 characters).");
        var phone = PhoneNumbers.Normalize(r.ContactPhone)
            ?? throw new ApiException(400, "Enter a valid phone number so the driver can reach you.");
        var ride = await NewRide(null, r.Ride, ct);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        ride.GuestName = name; ride.GuestPhone = phone; ride.GuestTokenHash = TokenHash(token);
        db.Rides.Add(ride);
        await db.SaveChangesAsync(ct);
        return new(ride.Dto(), token);
    }

    private static string TokenHash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public async Task<RideDto> GuestRide(Guid id, string? token, bool cancel, CancellationToken ct)
    {
        // A ride ID alone never grants access to a guest ride.
        if (token is null || token.Length != 64) throw new ApiException(404, "Ride not found.");
        var hash = TokenHash(token);
        var ride = await db.Rides.Include(x => x.Merchant)
            .SingleOrDefaultAsync(x => x.Id == id && x.CustomerId == null && x.GuestTokenHash == hash, ct)
            ?? throw new ApiException(404, "Ride not found.");
        if (!cancel) return ride.Dto();
        if (ride.Status is not (RideStatus.Pending or RideStatus.Accepted))
            throw new ApiException(409, "Only pending or accepted rides can be cancelled.");
        ride.CancelledBy = "Guest";
        return await Apply(ride, RideStatus.Cancelled, ct);
    }

    private async Task<Ride> NewRide(Guid? customerId, BookRideRequest r, CancellationToken ct)
    {
        await platform.RequireService(MerchantServiceKind.GrabRide, ct);
        var now = DateTimeOffset.UtcNow;
        if (r.ScheduledFor is DateTimeOffset pickup && (pickup < now.AddMinutes(30) || pickup > now.AddDays(7)))
            throw new ApiException(400, "Schedule pickup 30 minutes to seven days ahead.");
        if (string.IsNullOrWhiteSpace(r.PickupLocation) || string.IsNullOrWhiteSpace(r.Destination))
            throw new ApiException(400, "Pickup and destination are required.");
        if (!double.IsFinite(r.PickupLatitude) || r.PickupLatitude is < -90 or > 90
            || !double.IsFinite(r.PickupLongitude) || r.PickupLongitude is < -180 or > 180
            || !double.IsFinite(r.DestinationLatitude) || r.DestinationLatitude is < -90 or > 90
            || !double.IsFinite(r.DestinationLongitude) || r.DestinationLongitude is < -180 or > 180)
            throw new ApiException(400, "Valid pickup and destination coordinates are required.");
        if (r.PickupLatitude == r.DestinationLatitude && r.PickupLongitude == r.DestinationLongitude)
            throw new ApiException(400, "Pickup and destination must be different locations.");
        if (!Enum.IsDefined(r.VehicleType)) throw new ApiException(400, "Choose Motorcycle, Rickshaw or Classic.");
        var km = (decimal)DeliveryPricing.Kilometres(r.PickupLatitude, r.PickupLongitude, r.DestinationLatitude, r.DestinationLongitude);
        var (start, rate) = r.VehicleType switch
        {
            RideVehicleType.Motorcycle => (0.75m, 0.35m),
            RideVehicleType.Rickshaw => (1.25m, 0.55m),
            _ => (2m, 0.85m)
        };
        return new Ride { StartPin = customerId.HasValue && r.VerifyPickup ? FoodDelivery.NewPin() : null, ScheduledFor = r.ScheduledFor, CustomerId = customerId, PickupLocation = r.PickupLocation.Trim(), Destination = r.Destination.Trim(),
            PickupLatitude = r.PickupLatitude, PickupLongitude = r.PickupLongitude,
            DestinationLatitude = r.DestinationLatitude, DestinationLongitude = r.DestinationLongitude,
            DistancePriced = true, Fare = decimal.Round(start + rate * km, 2, MidpointRounding.AwayFromZero), VehicleType = r.VehicleType };
    }
    public async Task<List<RideDto>> List(Guid userId, Role role, bool mine, int page, CancellationToken ct)
    {
        if (role == Role.Admin) await access.Require(userId, "rides.view", ct);
        var q = db.Rides.AsNoTracking().Include(r => r.Merchant).AsQueryable();
        if (role == Role.Customer) q = q.Where(x => x.CustomerId == userId);
        if (role == Role.Driver)
        {
            var driver = await db.Drivers.SingleOrDefaultAsync(x => x.UserId == userId, ct) ?? throw new ApiException(403, "Driver profile required.");
            var vehicle = DriverService.Vehicle(driver.VehicleType);
            q = q.InDispatchWindow(DateTimeOffset.UtcNow).Where(x => x.DriverId == driver.Id || (!mine && driver.IsAvailable && x.Status == RideStatus.Pending && x.VehicleType == vehicle));
        }
        if (role == Role.Merchant)
        {
            var merchant = await RideMerchant(userId, ct);
            q = q.Where(r => r.MerchantId == merchant.Id);
        }
        var rides = await q.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Skip((page - 1) * 50).Take(50).ToListAsync(ct);
        if (role != Role.Customer) return rides.Select(x => x.Dto()).ToList();
        var ids = rides.Select(x => x.Id).ToList();
        var reviewed = await db.Reviews.Where(x => x.CustomerId == userId && ids.Contains(x.RideId)).Select(x => x.RideId)
            .Concat(db.MerchantFeedback.Where(x => x.CustomerId == userId && x.RideId.HasValue && ids.Contains(x.RideId.Value)).Select(x => x.RideId!.Value))
            .ToListAsync(ct);
        return rides.Select(x => x.Dto() with { Reviewed = reviewed.Contains(x.Id), PickupPin = x.Status==RideStatus.Accepted ? x.StartPin : null }).ToList();
    }
    public async Task<RideDto> Get(Guid userId, Role role, Guid id, CancellationToken ct)
    {
        if (role == Role.Admin) await access.Require(userId, "rides.view", ct);
        var ride = await db.Rides.AsNoTracking().Include(r => r.Merchant).SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new ApiException(404, "Ride not found.");
        var driverOwns = role == Role.Driver && await db.Drivers.AnyAsync(x => x.Id == ride.DriverId && x.UserId == userId, ct);
        var merchantOwns = role == Role.Merchant && ride.Merchant?.UserId == userId && ride.Merchant.Service == MerchantServiceKind.GrabRide;
        if (role != Role.Admin && ride.CustomerId != userId && !driverOwns && !merchantOwns) throw new ApiException(404, "Ride not found.");
        if (role == Role.Customer && ride.Status == RideStatus.Completed)
        {
            var reviewed = ride.MerchantId.HasValue
                ? await db.MerchantFeedback.AnyAsync(f => f.RideId == id && f.CustomerId == userId, ct)
                : await db.Reviews.AnyAsync(r => r.RideId == id && r.CustomerId == userId, ct);
            return ride.Dto() with { Reviewed = reviewed };
        }
        return ride.Dto() with { PickupPin = role==Role.Customer && ride.Status==RideStatus.Accepted ? ride.StartPin : null };
    }
    public async Task<RideDto> Transition(Guid userId, Role role, Guid id, RideStatus next, CancellationToken ct, string? pin = null,
        string? reason = null, decimal? acceptFee = null)
    {
        if (role == Role.Admin) await access.Require(userId, "rides.manage", ct);
        var ride = await db.Rides.Include(r => r.Merchant).SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new ApiException(404, "Ride not found.");
        Driver? driver = role == Role.Driver ? await db.Drivers.SingleOrDefaultAsync(x => x.UserId == userId, ct) : null;
        if (role == Role.Customer)
        {
            if (ride.CustomerId != userId) throw new ApiException(404, "Ride not found.");
            if (next != RideStatus.Cancelled || ride.Status is not (RideStatus.Pending or RideStatus.Accepted))
                throw new ApiException(409, "Customers may cancel only pending or accepted rides.");
        }
        else if (role == Role.Driver && driver is not null)
        {
            if (ride.Status == RideStatus.Pending && next == RideStatus.Accepted)
            {
                if (!RideDispatch.Open(ride, DateTimeOffset.UtcNow)) throw new ApiException(409, "This ride is outside the dispatch window.");
                if (ride.VehicleType != DriverService.Vehicle(driver.VehicleType)) throw new ApiException(403, "This ride requires another vehicle.");
                if (!driver.IsAvailable) throw new ApiException(409, "Driver is already on a ride.");
                ride.DriverId = driver.Id;
                ride.AcceptedAt = DateTimeOffset.UtcNow;
                driver.IsAvailable = false;
            }
            else
            {
                if (ride.DriverId != driver.Id) throw new ApiException(403, "Only the assigned driver may update this ride.");
                if (!((ride.Status == RideStatus.Accepted && next is RideStatus.InProgress or RideStatus.Cancelled)
                    || (ride.Status == RideStatus.InProgress && next == RideStatus.Completed)))
                    throw new ApiException(409, "Invalid ride status transition.");
            }
        }
        else if (role == Role.Merchant)
        {
            var merchant = await RideMerchant(userId, ct);
            if (ride.MerchantId != merchant.Id) throw new ApiException(403, "Only the assigned GrabRide merchant may update this ride.");
            if (!((ride.Status == RideStatus.Accepted && next is RideStatus.InProgress or RideStatus.Cancelled)
                || (ride.Status == RideStatus.InProgress && next == RideStatus.Completed)))
                throw new ApiException(409, "Invalid ride status transition.");
        }
        else if (role == Role.Admin)
        {
            if (next != RideStatus.Cancelled || ride.Status is RideStatus.Completed or RideStatus.Cancelled)
                throw new ApiException(409, "Admins may cancel active rides only.");
        }
        else throw new ApiException(403, "Driver profile required.");
        if(next==RideStatus.Completed && ride.Stops().Any(s=>!s.Visited))
            throw new ApiException(409,"Confirm the remaining stops before finishing this ride.");
        if(next==RideStatus.InProgress && ride.StartPin != null)
        {
            if(ride.StartPin!=pin) throw new ApiException(409,"Ask the passenger for the six-digit pickup PIN.");
            ride.StartPin=null;
        }
        if (next == RideStatus.Cancelled) await Cancel(ride, role, reason, acceptFee, ct);
        return await Apply(ride, next, ct);
    }

    /// <summary>Records who cancelled and why, and charges a late-cancellation or no-show fee when one applies.</summary>
    private async Task Cancel(Ride ride, Role role, string? reason, decimal? acceptFee, CancellationToken ct)
    {
        reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (reason is not null && (reason.Length > 120 || reason.Any(char.IsControl)))
            throw new ApiException(400, "Keep the reason to one line of at most 120 characters.");
        var now = DateTimeOffset.UtcNow;
        decimal fee = 0;
        if (role == Role.Customer)
        {
            var quote = RideCancellation.ForPassenger(ride, now);
            // The passenger must have seen the exact fee; a quote that changed in the meantime is refused.
            if (quote.Fee > 0 && acceptFee != quote.Fee)
                throw new ApiException(409, $"Cancelling now has a {quote.Fee.ToString("0.00", CultureInfo.InvariantCulture)} USD fee. Review it and confirm to cancel.");
            fee = quote.Fee;
        }
        else if (role is Role.Driver or Role.Merchant && reason == RideCancellation.NoShowReason)
        {
            var from = RideCancellation.NoShowFrom(ride)
                ?? throw new ApiException(409, "Tell the passenger you are at the pickup point before reporting a no-show.");
            if (now < from) throw new ApiException(409, "Wait five minutes at the pickup point before reporting a no-show.");
            fee = RideCancellation.NoShowFee(ride);
        }
        ride.CancelledBy = role.ToString();
        ride.CancelReason = reason;
        if (fee > 0) await Charge(ride, fee, ct);
    }

    /// <summary>Takes the fee from a funded wallet and pays it to the driver or merchant; otherwise it is added to the next booking.</summary>
    private async Task Charge(Ride ride, decimal fee, CancellationToken ct)
    {
        ride.CancellationFee = fee;
        var account = await db.Wallets.SingleOrDefaultAsync(w => w.UserId == ride.CustomerId && w.Demo == wallet.Demo, ct);
        if (account is null || account.Balance < fee)
        {
            ride.FeeStatus = FeeDue;
            return;
        }
        var route = $"Cancellation fee · {ride.PickupLocation} → {ride.Destination}";
        wallet.Record(account, ride.Id, "cancel-fee", -fee, route.Length > 180 ? route[..179] + "…" : route);
        ride.FeeStatus = FeeCharged;
        var partner = ride.Merchant is { } merchant ? merchant.UserId
            : await db.Drivers.Where(d => d.Id == ride.DriverId).Select(d => d.UserId).SingleAsync(ct);
        db.Earnings.Add(new Earning { OrderId = ride.Id, UserId = partner, Demo = account.Demo, Source = "RideCancel", Gross = fee });
    }

    /// <summary>Adds the customer's uncollected cancellation fees to a new booking, in the caller's SaveChanges.</summary>
    internal static async Task CarryDueFees(GrabDbContext db, Guid customerId, Ride ride, CancellationToken ct)
    {
        var due = await db.Rides.Where(r => r.CustomerId == customerId && r.FeeStatus == FeeDue).ToListAsync(ct);
        if (due.Count == 0) return;
        foreach (var old in due) { old.FeeStatus = FeeCarried; old.CarriedToRideId = ride.Id; }
        ride.CarriedFee = due.Sum(r => r.CancellationFee ?? 0);
    }

    /// <summary>A cancelled booking no longer collects earlier fees; they wait for the next one again.</summary>
    internal static async Task ReleaseCarriedFees(GrabDbContext db, Ride ride, CancellationToken ct)
    {
        if (ride.CarriedFee is not > 0) return;
        foreach (var old in await db.Rides.Where(r => r.CarriedToRideId == ride.Id).ToListAsync(ct))
        {
            old.FeeStatus = FeeDue;
            old.CarriedToRideId = null;
        }
        ride.CarriedFee = null;
    }

    private async Task<Ride> AssignedRide(Guid userId, Role role, Guid id, CancellationToken ct)
    {
        var ride = await db.Rides.Include(r => r.Merchant).SingleOrDefaultAsync(r => r.Id == id, ct)
            ?? throw new ApiException(404, "Ride not found.");
        var assigned = role == Role.Merchant
            ? ride.Merchant?.UserId == userId && ride.Merchant.Service == MerchantServiceKind.GrabRide
            : role == Role.Driver && await db.Drivers.AnyAsync(d => d.Id == ride.DriverId && d.UserId == userId, ct);
        if (!assigned) throw new ApiException(404, "Ride not found.");
        return ride;
    }

    public async Task<RideDto> ArrivedAtPickup(Guid userId, Role role, Guid id, CancellationToken ct)
    {
        var ride = await AssignedRide(userId, role, id, ct);
        if (ride.Status != RideStatus.Accepted) throw new ApiException(409, "Report your arrival while heading to the pickup point.");
        var now = DateTimeOffset.UtcNow;
        // A recent shared location far from the pickup point cannot start the no-show wait.
        if (ride.DriverLatitude is double lat && ride.DriverLongitude is double lng && ride.DriverLocationUpdatedAt > now.AddMinutes(-2)
            && DeliveryPricing.Kilometres(lat, lng, ride.PickupLatitude, ride.PickupLongitude) > 0.5)
            throw new ApiException(409, "Your shared location is not near the pickup point yet.");
        if (ride.ArrivedAt is null)
        {
            ride.ArrivedAt = now;
            if (ride.CustomerId is Guid customer)
                db.PushNotices.Add(new PushNotice { UserId = customer, Title = "Your driver is at the pickup point", Path = "/rides" });
            await db.SaveChangesAsync(ct);
        }
        return ride.Dto();
    }

    public async Task<RideCancellationDto> Cancellation(Guid userId, Role role, Guid id, CancellationToken ct)
    {
        var ride = role == Role.Customer
            ? await db.Rides.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id && r.CustomerId == userId, ct) ?? throw new ApiException(404, "Ride not found.")
            : role is Role.Driver or Role.Merchant ? await AssignedRide(userId, role, id, ct) : throw new ApiException(404, "Ride not found.");
        var quote = role == Role.Customer ? RideCancellation.ForPassenger(ride, DateTimeOffset.UtcNow)
            : new(0, "partner", "Cancelling is free for the passenger unless you report a no-show.", null);
        return new(quote.Fee, quote.Code, quote.Message, quote.FreeUntil, RideCancellation.ArriveBy(ride),
            RideCancellation.NoShowFrom(ride), RideCancellation.NoShowFee(ride));
    }

    /// <summary>Moves an authorized ride to its next status and frees the assigned driver or merchant when it ends.</summary>
    private async Task<RideDto> Apply(Ride ride, RideStatus next, CancellationToken ct)
    {
        if (next == RideStatus.InProgress && ride.ScheduledFor > DateTimeOffset.UtcNow)
            throw new ApiException(409, "Wait until the scheduled pickup time to start this ride.");
        if (next is RideStatus.Completed or RideStatus.Cancelled && ride.DriverId.HasValue)
        {
            var assigned = await db.Drivers.SingleAsync(x => x.Id == ride.DriverId, ct);
            assigned.IsAvailable = true;
        }
        if (next is RideStatus.Completed or RideStatus.Cancelled && ride.MerchantId.HasValue)
        {
            var response = await db.RideMerchantResponses.SingleAsync(r => r.RideId == ride.Id && r.MerchantId == ride.MerchantId, ct);
            response.IsActive = false;
        }
        ride.Status = next;
        if (next is RideStatus.Completed or RideStatus.Cancelled)
        {
            ride.StartPin = null;
            ride.ShareKey = null;
            ride.DriverLatitude = null;
            ride.DriverLongitude = null;
            ride.DriverLocationAccuracy = null;
            ride.DriverLocationUpdatedAt = null;
        }
        if (next == RideStatus.Completed) ride.CompletedAt = DateTimeOffset.UtcNow;
        if (next == RideStatus.Cancelled)
        {
            ride.CancelledAt = DateTimeOffset.UtcNow;
            await ReleaseCarriedFees(db, ride, ct);
        }
        // One atomic SaveChanges transaction plus ride AND driver rowversions prevents double acceptance.
        await db.SaveChangesAsync(ct);
        return ride.Dto();
    }

    public async Task<RideDto> UpdateLocation(Guid userId, Role role, Guid id, RideLocationRequest? location, CancellationToken ct)
    {
        var ride = await AssignedRide(userId, role, id, ct);
        if (ride.Status is not (RideStatus.Accepted or RideStatus.InProgress))
            throw new ApiException(409, "Location sharing is available only during an active assigned ride.");
        if (location is not null && (!double.IsFinite(location.Latitude) || location.Latitude is < -90 or > 90
            || !double.IsFinite(location.Longitude) || location.Longitude is < -180 or > 180
            || location.Accuracy is double accuracy && (!double.IsFinite(accuracy) || accuracy < 0)))
            throw new ApiException(400, "A valid GPS location is required.");
        ride.DriverLatitude = location?.Latitude;
        ride.DriverLongitude = location?.Longitude;
        ride.DriverLocationAccuracy = location?.Accuracy;
        ride.DriverLocationUpdatedAt = location is null ? null : DateTimeOffset.UtcNow;
        // The ride rowversion prevents a GPS write from racing a cancellation or completion.
        await db.SaveChangesAsync(ct);
        return ride.Dto();
    }
}

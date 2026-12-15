using Grab.Api.Data;
using Grab.Api.DTOs;
using Grab.Api.Interfaces;
using Grab.Api.Middleware;
using Grab.Api.Models;
using Microsoft.EntityFrameworkCore;
namespace Grab.Api.Services;
public class DriverService(GrabDbContext db, AdminAccessService access) : IDriverService
{
    public static RideVehicleType Vehicle(string type) => type.Trim().ToLowerInvariant() switch
    {
        "car" or "classic" or "sedan" => RideVehicleType.Classic,
        "rickshaw" or "tuktuk" or "tuk tuk" or "tuk-tuk" => RideVehicleType.Rickshaw,
        _ => RideVehicleType.Motorcycle
    };

    public async Task<List<DriverDto>> Available(Guid viewerId, Role viewerRole, CancellationToken ct)
    {
        var showDetails = viewerRole == Role.Admin;
        if (showDetails) await access.Require(viewerId, "drivers.view", ct);
        return await (from d in db.Drivers.AsNoTracking() join u in db.Users on d.UserId equals u.Id
            where d.IsAvailable && u.IsActive orderby d.Id
            select new DriverDto(d.Id, u.FullName, d.VehicleType, showDetails ? d.VehiclePlate : null,
                d.IsAvailable, showDetails ? d.CurrentLatitude : null, showDetails ? d.CurrentLongitude : null))
            .Take(100).ToListAsync(ct);
    }
    public async Task<DriverDto> Create(DriverRequest r, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(x => x.Id == r.UserId, ct) ?? throw new ApiException(404, "User not found.");
        if (!user.IsActive) throw new ApiException(409, "Choose an active customer account.");
        if (user.Role != Role.Customer || await db.Rides.AnyAsync(x => x.CustomerId == user.Id, ct)
            || await db.MerchantOrders.AnyAsync(x => x.CustomerId == user.Id, ct)
            || await db.FoodGroupMembers.AnyAsync(x => x.UserId == user.Id && x.WalletId != null, ct)
            || await db.ParcelDeliveries.AnyAsync(x => x.CustomerId == user.Id, ct))
            throw new ApiException(409, "Use a dedicated customer account with no ride or order history for driver onboarding.");
        if (await db.Wallets.AnyAsync(w => w.UserId == user.Id && w.Balance > 0, ct)
            || await db.WalletTopUps.AnyAsync(t => t.UserId == user.Id && t.Status == "pending", ct))
            throw new ApiException(409, "Choose an account without a wallet balance or pending top-ups.");
        if (string.IsNullOrWhiteSpace(r.VehicleType) || string.IsNullOrWhiteSpace(r.VehiclePlate)) throw new ApiException(400, "Vehicle details are required.");
        var d = new Driver { UserId = user.Id, VehicleType = r.VehicleType.Trim(), VehiclePlate = r.VehiclePlate.Trim().ToUpperInvariant() };
        user.Role = Role.Driver;
        db.Drivers.Add(d);
        await db.SaveChangesAsync(ct);
        return new(d.Id, user.FullName, d.VehicleType, d.VehiclePlate, d.IsAvailable, null, null);
    }
}

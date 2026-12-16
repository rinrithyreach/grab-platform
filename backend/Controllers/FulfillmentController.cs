using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using Grab.Api.Data;
using Grab.Api.Models;
using Grab.Api.Services;
using Grab.Api.Middleware;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Controllers;

[ApiController, Route("api"), Authorize]
public class FulfillmentController(GrabDbContext db, AdminAccessService access) : ApiControllerBase
{
    public record Availability(DateTimeOffset? PausedUntil, DeliveryVehicleType CourierVehicle,
        [Range(-90,90)] double? PickupLatitude = null, [Range(-180,180)] double? PickupLongitude = null, bool ClearPickup = false);
    public record Issue([Required,StringLength(300,MinimumLength=3)] string Reason, bool Returned = false);

    [HttpPost("merchants/availability"),Authorize(Roles="Merchant")]
    public async Task<object> Pause(Availability r,CancellationToken ct)
    {
        var m = await db.Merchants.SingleAsync(m => m.UserId == UserId,ct);
        if (!Enum.IsDefined(r.CourierVehicle) || r.PausedUntil <= DateTimeOffset.UtcNow || r.PausedUntil > DateTimeOffset.UtcNow.AddYears(1))
            throw new ApiException(400,"Choose an upcoming reopening time within one year and a valid vehicle.");
        if (r.CourierVehicle != m.CourierVehicle && await db.ParcelDeliveries.AnyAsync(p => p.CourierMerchantId == m.Id &&
            (p.Status == ParcelDeliveryStatus.Accepted || p.Status == ParcelDeliveryStatus.PickedUp || p.Status == ParcelDeliveryStatus.InTransit),ct))
            throw new ApiException(409,"Finish the current delivery before changing vehicles.");
        if (m.Service == MerchantServiceKind.GrabExpress) m.CourierVehicle = r.CourierVehicle;
        if (m.Service == MerchantServiceKind.GrabFood && r.ClearPickup)
        {
            m.PickupLatitude = null;
            m.PickupLongitude = null;
        }
        else if (m.Service == MerchantServiceKind.GrabFood && (r.PickupLatitude.HasValue || r.PickupLongitude.HasValue))
        {
            if (!r.PickupLatitude.HasValue || !r.PickupLongitude.HasValue)
                throw new ApiException(400, "Choose both restaurant coordinates.");
            m.PickupLatitude = r.PickupLatitude;
            m.PickupLongitude = r.PickupLongitude;
        }
        m.PausedUntil = r.PausedUntil;
        await db.SaveChangesAsync(ct);
        return new { saved=true };
    }

    [HttpGet("admin/dispatch"),Authorize(Roles="Admin")]
    public async Task<object> Dispatch(CancellationToken ct)
    {
        await access.Require(UserId,"orders.view",ct);
        return await db.MerchantOrders.Where(o => o.DriverId != null &&
            (o.Status == MerchantOrderStatus.Accepted || o.Status == MerchantOrderStatus.OnTheWay))
            .OrderByDescending(o => o.DeliveryIssue != null).ThenBy(o => o.UpdatedAt)
            .Select(o => new { o.Id,o.Merchant.BusinessName,o.DeliveryIssue,o.Status }).Take(100).ToListAsync(ct);
    }

    [HttpPost("driver-jobs/{id:guid}/issue"),Authorize(Roles="Driver,Admin,Merchant")]
    public async Task<object> Problem(Guid id,Issue input,CancellationToken ct)
    {
        var order = await db.MerchantOrders.Include(o => o.Merchant).SingleOrDefaultAsync(o => o.Id == id && o.DriverId != null &&
            (o.Status == MerchantOrderStatus.Accepted || o.Status == MerchantOrderStatus.OnTheWay),ct)
            ?? throw new ApiException(409,"This job is no longer assigned.");
        var driver = await db.Drivers.SingleAsync(d => d.Id == order.DriverId,ct);
        if (UserRole == Role.Admin)
        {
            var actor = await access.Require(UserId,"orders.manage",ct);
            db.AdminAudits.Add(new() { ActorId=UserId, ActorName=actor.FullName, Resource="orders", TargetId=id,
                Action=input.Returned ? "Confirmed return" : "Reported dispatch problem",Reason=input.Reason.Trim() });
        }
        else if (UserId != driver.UserId && UserId != order.Merchant.UserId)
            throw new ApiException(404,"Assignment not found.");
        if (input.Reason.Trim().Length < 3) throw new ApiException(400,"Please describe the problem.");
        order.DeliveryIssue = input.Reason.Trim();
        order.DriverUpdatedAt = null;
        order.DriverLatitude = order.DriverLongitude = null;
        if (input.Returned && (UserRole == Role.Driver || order.Status != MerchantOrderStatus.OnTheWay))
            throw new ApiException(403,"Only the store or administrator can verify a returned delivery.");
        if (order.Status == MerchantOrderStatus.Accepted || input.Returned)
        {
            await DeliveryBatches.Release(db, driver, order.Id, ct);
            order.Status = MerchantOrderStatus.Accepted;
            order.DriverId = null;
            order.DriverRequested = !input.Returned;
        }
        order.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return new { saved=true };
    }

    [HttpGet("deliveries/courier/outstanding"),Authorize(Roles="Merchant")]
    public async Task<object> Outstanding(CancellationToken ct) =>
        await db.ParcelDeliveries.Where(p => p.CourierMerchant != null && p.CourierMerchant.UserId == UserId)
            .SelectMany(p => p.Stops.Where(s => s.Status == DeliveryStopStatus.Failed ||
                (s.Status == DeliveryStopStatus.Delivered && s.CodCollected && !s.CodPaidOut))
            .Select(s => new { id=p.Id, stopId=s.Id, s.Status, s.Address, s.CodAmount, s.CodCollected, s.FailureReason, s.Position }))
            .OrderBy(s => s.id).ThenBy(s => s.Position).Take(100).ToListAsync(ct);

    [HttpPost("deliveries/{id:guid}/stops/{stopId:guid}/{operation:regex(^(return|retry)$)}"),Authorize(Roles="Merchant")]
    public async Task<object> FailedStop(Guid id,Guid stopId,string operation,CancellationToken ct)
    {
        var delivery = await db.ParcelDeliveries.Include(p => p.Stops).SingleOrDefaultAsync(p => p.Id == id &&
            p.CourierMerchant != null && p.CourierMerchant.UserId == UserId,ct) ?? throw new ApiException(404,"Parcel not found.");
        var s = delivery.Stops.SingleOrDefault(x => x.Id == stopId && x.Status == DeliveryStopStatus.Failed)
            ?? throw new ApiException(409,"Choose a failed stop.");
        if (operation == "retry")
        {
            if (await db.ParcelDeliveries.AnyAsync(p => p.CourierMerchantId == delivery.CourierMerchantId && p.Id != id &&
                (p.Status == ParcelDeliveryStatus.Accepted || p.Status == ParcelDeliveryStatus.PickedUp || p.Status == ParcelDeliveryStatus.InTransit),ct))
                throw new ApiException(409,"Finish your active delivery first.");
            s.Status = DeliveryStopStatus.Pending;
            s.FailureReason = null;
            s.DeliveryPin = RandomNumberGenerator.GetInt32(100000,1000000).ToString();
            delivery.Status = ParcelDeliveryStatus.InTransit;
            delivery.CompletedAt = null;
        }
        else
        {
            s.Status = DeliveryStopStatus.Returned;
            s.CodReturned = s.CodCollected;
        }
        delivery.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return new { saved=true };
    }

    [HttpGet("admin/feedback"),Authorize(Roles="Admin")]
    public async Task<object> Reviews(CancellationToken ct,[Range(1,100000)] int page=1)
    {
        await access.Require(UserId,"reviews.view",ct);
        return await db.MerchantFeedback.OrderByDescending(f => f.CreatedAt).ThenBy(f => f.Id)
            .Select(f => new { f.Id,f.Rating,f.Comment,f.IsHidden,f.ListingId,f.RideId,
                store=db.Merchants.Where(m => m.Id == f.MerchantId).Select(m => m.BusinessName).First() }).Skip((page-1)*20).Take(21).ToListAsync(ct);
    }

    [HttpPost("admin/feedback/{id:guid}"),Authorize(Roles="Admin")]
    public async Task<object> Moderate(Guid id,OperationsController.Decision action,CancellationToken ct)
    {
        var actor = await access.Require(UserId,"reviews.manage",ct);
        if (action.Action is not ("Hide" or "Restore") || action.Reason.Trim().Length < 3) throw new ApiException(400,"Select a valid action and reason.");
        var item = await db.MerchantFeedback.SingleOrDefaultAsync(x => x.Id == id,ct) ?? throw new ApiException(404,"Feedback not found.");
        item.IsHidden = action.Action == "Hide";
        db.AdminAudits.Add(new() { ActorId=UserId, ActorName=actor.FullName, Resource="reviews", TargetId=id, Action=action.Action,Reason=action.Reason.Trim() });
        await db.SaveChangesAsync(ct);
        return new { saved=true };
    }
}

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

[ApiController, Route("api/plus/claims"), Authorize]
public sealed class ClaimsController(GrabDbContext db, AdminAccessService access, WalletService wallet) : ApiControllerBase
{
    [HttpPost("{id:guid}"), Authorize(Roles = "Customer"), EnableRateLimiting("delivery-booking")]
    public async Task<object> Submit(Guid id, IFormFile photo, [FromForm] string reason, [FromForm] decimal amount, CancellationToken ct)
    {
        var p = await db.ParcelDeliveries.SingleOrDefaultAsync(x => x.CustomerId == UserId &&
            x.Stops.Any(s => s.Id == id && (s.Status == DeliveryStopStatus.Delivered || s.Status == DeliveryStopStatus.Returned)), ct)
            ?? throw new ApiException(409, "Claims open after delivery or return.");
        var cap = p.InsuranceTier switch { DeliveryInsuranceTier.Premium => 200, DeliveryInsuranceTier.Standard => 100, _ => 25 };
        if (!wallet.Demo || amount <= 0 || amount > cap || decimal.Round(amount, 2) != amount || reason.Trim().Length is < 3 or > 500 ||
            photo.Length is < 4 or > 1000000 || await db.DamageClaims.AnyAsync(x => x.StopId == id, ct))
            throw new ApiException(400, $"One demo claim per parcel. Include a JPEG up to 1 MB, a reason and up to ${cap}.");
        using var stream = new MemoryStream();
        await photo.CopyToAsync(stream, ct);
        var bytes = stream.ToArray();
        if (bytes[0] != 255 || bytes[1] != 216 || bytes[2] != 255) throw new ApiException(400, "Upload a JPEG photo.");
        db.DamageClaims.Add(new DamageClaim { StopId = id, CustomerId = UserId, Amount = amount, Photo = bytes, Reason = reason.Trim() });
        await db.SaveChangesAsync(ct);
        return new { saved = true };
    }

    [HttpGet, Authorize(Roles = "Customer,Admin")]
    public async Task<object> List(CancellationToken ct)
    {
        var admin = UserRole == Role.Admin;
        if (admin) await access.Require(UserId, "refunds.view", ct);
        return await db.DamageClaims.Where(x => admin || x.CustomerId == UserId).OrderByDescending(x => x.Status == "Pending").Take(100)
            .Select(x => new { x.StopId, x.Reason, x.Amount, x.Status, x.Reply }).ToListAsync(ct);
    }

    [HttpGet("{id:guid}"), Authorize(Roles = "Admin")]
    public async Task<object> Evidence(Guid id, CancellationToken ct)
    {
        await access.Require(UserId, "refunds.view", ct);
        var row = await db.DamageClaims.SingleOrDefaultAsync(x => x.StopId == id, ct) ?? throw new ApiException(404, "Claim not found.");
        return new { url = "data:image/jpeg;base64," + Convert.ToBase64String(row.Photo) };
    }

    [HttpPost("{id:guid}/decision"), Authorize(Roles = "Admin")]
    public async Task<object> Decide(Guid id, OperationsController.Decision input, CancellationToken ct)
    {
        var actor = await access.Require(UserId, "refunds.manage", ct);
        var claim = await db.DamageClaims.SingleOrDefaultAsync(x => x.StopId == id && x.Status == "Pending", ct)
            ?? throw new ApiException(409, "Claim no longer pending.");
        if (!wallet.Demo || input.Action is not ("Approved" or "Rejected") || input.Reason.Trim().Length < 3)
            throw new ApiException(400, "Choose a demo claim decision and give a reason.");
        if (input.Action == "Approved")
        {
            var w = await db.Wallets.SingleOrDefaultAsync(x => x.UserId == claim.CustomerId && x.Demo, ct);
            if (w == null) { w = new Wallet { UserId = claim.CustomerId, Demo = true }; db.Wallets.Add(w); }
            wallet.Record(w, id, "insurance", claim.Amount, "Parcel damage · demo compensation");
        }
        claim.Status = input.Action;
        claim.Reply = input.Reason.Trim();
        db.AdminAudits.Add(new() { ActorId = UserId, ActorName = actor.FullName, Resource = "claims", TargetId = id, Action = input.Action, Reason = claim.Reply });
        await db.SaveChangesAsync(ct);
        return new { saved = true };
    }
}

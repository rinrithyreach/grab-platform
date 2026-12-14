using System.ComponentModel.DataAnnotations;
using Grab.Api.Data;
using Grab.Api.Models;
using Grab.Api.Middleware;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Controllers;

[ApiController, Route("api/feedback")]
public class FeedbackController(GrabDbContext db) : ApiControllerBase
{
    public record Feedback([Range(1,5)] int Rating, [StringLength(1000)] string? Comment,
        Guid? OrderId = null, Guid? ListingId = null, Guid? RideId = null);

    [Authorize(Roles = "Customer"), HttpPost]
    public async Task<object> Write(Feedback r, CancellationToken ct)
    {
        Guid? merchant = null;
        if (r.OrderId.HasValue && r.RideId == null)
            merchant = await db.MerchantOrders.Where(o => o.Id == r.OrderId && o.CustomerId == UserId
                && o.Status == MerchantOrderStatus.Delivered && (r.ListingId == null || o.Items.Any(i => i.ListingId == r.ListingId)))
                .Select(o => (Guid?)o.MerchantId).SingleOrDefaultAsync(ct);
        if (r.RideId.HasValue && r.OrderId == null && r.ListingId == null)
            merchant = await db.Rides.Where(x => x.Id == r.RideId && x.CustomerId == UserId && x.Status == RideStatus.Completed)
                .Select(x => x.MerchantId).SingleOrDefaultAsync(ct);
        if (merchant is null) throw new ApiException(400, "Only a completed purchase or ride can be reviewed.");
        var entry = new MerchantFeedback { MerchantId = merchant.Value, CustomerId = UserId, OrderId = r.OrderId,
            ListingId = r.ListingId, RideId = r.RideId, Rating = r.Rating, Comment = r.Comment?.Trim() ?? "" };
        db.MerchantFeedback.Add(entry);
        await db.SaveChangesAsync(ct);
        return new { entry.Id };
    }

    [AllowAnonymous, HttpGet("{merchantId:guid}")]
    public async Task<object> List(Guid merchantId, CancellationToken ct, Guid? listingId = null)
    {
        var query = db.MerchantFeedback.AsNoTracking().Where(x => !x.IsHidden && x.MerchantId == merchantId && x.ListingId == listingId);
        var summary = await query.GroupBy(x => x.MerchantId)
            .Select(g => new { count = g.Count(), rating = g.Average(x => x.Rating) }).SingleOrDefaultAsync(ct);
        var recent = await query.OrderByDescending(x => x.CreatedAt).Take(10)
            .Select(x => new { x.Id, x.Rating, x.Comment, x.CreatedAt }).ToListAsync(ct);
        return new { count = summary?.count ?? 0, rating = summary?.rating ?? 0, recent };
    }

    [Authorize(Roles = "Customer"), HttpGet("orders/{orderId:guid}/mine")]
    public async Task<object> Mine(Guid orderId, CancellationToken ct) =>
        await db.MerchantFeedback.Where(x => x.OrderId == orderId && x.CustomerId == UserId)
            .Select(x => x.ListingId).ToListAsync(ct);
}

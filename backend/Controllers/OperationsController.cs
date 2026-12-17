using System.ComponentModel.DataAnnotations;
using Grab.Api.Data;
using Grab.Api.Middleware;
using Grab.Api.Models;
using Grab.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Controllers;

[ApiController, Route("api"), Authorize]
public sealed class OperationsController(GrabDbContext db, AdminAccessService access, WalletService wallet) : ApiControllerBase
{
    public record Decision([Required, StringLength(12)] string Action, [Required, StringLength(300, MinimumLength=3)] string Reason);
    public record TicketBody([Required, StringLength(120)] string Subject, [Required, StringLength(2000)] string Message);
    public record RefundBody([Required, StringLength(500)] string Reason, Guid? LineId = null);

    [HttpGet("support")]
    public async Task<object> Tickets(CancellationToken ct) =>
        await db.SupportTickets.AsNoTracking().Where(t => t.UserId == UserId).OrderByDescending(t => t.CreatedAt)
            .Select(t => new { t.Id, t.Subject, t.Message, t.Reply, t.CreatedAt, t.ResolvedAt }).Take(100).ToListAsync(ct);

    [HttpPost("support"), EnableRateLimiting("delivery-booking")]
    public async Task<object> Open(TicketBody input, CancellationToken ct)
    {
        if (input.Subject.Trim().Length < 3 || input.Message.Trim().Length < 5) throw new ApiException(400, "Provide a subject and describe the issue.");
        var ticket = new SupportTicket { UserId = UserId, Subject = input.Subject.Trim(), Message = input.Message.Trim() };
        db.SupportTickets.Add(ticket);
        await db.SaveChangesAsync(ct);
        return new { ticket.Id };
    }

    [HttpPost("orders/{id:guid}/refund"), Authorize(Roles="Customer")]
    public async Task<object> RequestRefund(Guid id, RefundBody input, CancellationToken ct)
    {
        if (input.Reason.Trim().Length < 3) throw new ApiException(400, "Give the reason for your request.");
        var order = await db.MerchantOrders.Include(o => o.Refund).SingleOrDefaultAsync(o => o.Id == id && o.CustomerId == UserId, ct)
            ?? throw new ApiException(404, "Order not found.");
        if (order.WalletId == null || order.Status != MerchantOrderStatus.Delivered || order.Refund != null)
            throw new ApiException(409, "Only delivered wallet orders with no prior request are eligible.");
        decimal? amount = null;
        var reason = input.Reason.Trim();
        if (input.LineId.HasValue)
        {
            if (await db.FoodGroups.AnyAsync(x=>x.OrderId==id,ct)) throw new ApiException(409,"Group payments require a full refund.");
            var line = await db.MerchantOrderItems.SingleOrDefaultAsync(x=>x.OrderId==id && x.Id==input.LineId,ct)
                ?? throw new ApiException(404,"Order item not found.");
            amount = decimal.Round((order.Total-order.DeliveryFee)*line.Quantity*line.UnitPrice/order.Subtotal,2);
            if (amount <= 0 || amount >= order.Total) throw new ApiException(409,"Choose a full refund or a paid line below the order total.");
            reason = $"Item · {line.Quantity} × {line.Title} · {reason}";
        }
        db.Refunds.Add(new() { OrderId=id, LineId=input.LineId, Amount=amount, Reason=reason[..Math.Min(reason.Length,500)] });
        await db.SaveChangesAsync(ct);
        return new { saved = true };
    }

    [HttpGet("admin/operations/{kind}"), Authorize(Roles="Admin")]
    public async Task<object> Queue(string kind, CancellationToken ct, [Range(1, 100000)] int page = 1)
    {
        // The last item tells the dashboard whether another page exists.
        var offset = (page - 1) * 25;
        await access.Require(UserId, kind + ".view", ct);
        switch (kind)
        {
            case "merchants":
                return await db.Merchants.Where(m => m.Approval != "Approved").OrderBy(m => m.Approval).ThenBy(m => m.CreatedAt).ThenBy(m => m.Id)
                    .Select(m => new { m.Id, title = m.BusinessName, body = m.OwnerName + " · " + m.ContactPhone + " · " + m.Address,
                        m.Service, status = m.Approval, reply = m.ApprovalNote, m.CreatedAt }).Skip(offset).Take(26).ToListAsync(ct);
            case "support":
                return await db.SupportTickets.OrderBy(t => t.ResolvedAt != null).ThenByDescending(t => t.CreatedAt).ThenBy(t => t.Id)
                    .Select(t => new { t.Id, title = t.Subject, body = t.Message, t.Reply, t.CreatedAt,
                        status = t.ResolvedAt == null ? "Open" : "Resolved" }).Skip(offset).Take(26).ToListAsync(ct);
            case "refunds":
                return await db.MerchantOrders.Where(o => o.Refund != null).OrderBy(o => o.Refund!.DecidedAt != null)
                    .ThenByDescending(o => o.Refund!.CreatedAt).ThenBy(o => o.Id)
                    .Select(o => new { o.Id, title = o.Merchant.BusinessName, body = o.Refund!.Reason, Total = o.Refund.Amount ?? o.Total,
                        o.Refund.Status, reply = o.Refund.Response, o.Refund.CreatedAt }).Skip(offset).Take(26).ToListAsync(ct);
            default: throw new ApiException(404, "Queue not found.");
        }
    }

    [HttpPost("admin/operations/{kind}/{id:guid}"), Authorize(Roles="Admin")]
    public async Task<object> Decide(string kind, Guid id, Decision input, CancellationToken ct)
    {
        var admin = await access.Require(UserId, kind + ".manage", ct);
        var reason = input.Reason.Trim();
        if (reason.Length < 3 || (kind == "support" ? input.Action != "Resolved" : input.Action is not ("Approved" or "Rejected")))
            throw new ApiException(400, "Choose an action and give a reason.");
        switch (kind)
        {
            case "merchants":
                var merchant = await db.Merchants.SingleOrDefaultAsync(m => m.Id == id, ct) ?? throw new ApiException(404, "Merchant not found.");
                if (merchant.Approval == "Approved" || merchant.Approval == input.Action) throw new ApiException(409, "Application already processed.");
                merchant.Approval = input.Action;
                merchant.ApprovalNote = reason;
                break;
            case "support":
                var ticket = await db.SupportTickets.SingleOrDefaultAsync(t => t.Id == id, ct) ?? throw new ApiException(404, "Ticket not found.");
                if (ticket.ResolvedAt != null) throw new ApiException(409, "Ticket already resolved.");
                ticket.Reply = reason;
                ticket.ResolvedAt = DateTimeOffset.UtcNow;
                break;
            case "refunds":
                var order = await db.MerchantOrders.Include(o => o.Merchant).Include(o => o.Refund)
                    .SingleOrDefaultAsync(o => o.Id == id, ct) ?? throw new ApiException(404, "Order not found.");
                if (order.Refund?.Status != "Pending" || order.WalletId == null || order.Status != MerchantOrderStatus.Delivered)
                    throw new ApiException(409, "No pending refund for this order.");
                if (input.Action == "Approved")
                {
                    if (order.Refund.Amount is decimal amount)
                    {
                        var payer = await db.Wallets.SingleAsync(x=>x.Id==order.WalletId && x.UserId==order.CustomerId,ct);
                        wallet.Record(payer,id,"refund",amount,"Partial refund · " + order.Merchant.BusinessName);
                        var sale = await db.Earnings.SingleOrDefaultAsync(x=>x.OrderId==id && x.Source=="Store" && !x.Refund,ct);
                        if (sale != null) db.Earnings.Add(new Earning { OrderId=id,UserId=sale.UserId,Source=sale.Source,Demo=sale.Demo,
                            Gross=-amount,Fee=-decimal.Round(sale.Fee*amount/(order.Total-order.DeliveryFee),2),Refund=true });
                        var member = await Accounting.Member(db,order.CustomerId!.Value,ct);
                        member.Points -= Math.Max(0,order.PointsEarned-(int)decimal.Floor(order.Total-order.DeliveryFee-amount));
                    }
                    else
                    {
                        await wallet.Refund(order, ct);
                        await Accounting.Reverse(db, order, ct);
                    }
                }
                order.Refund.Status = input.Action;
                order.Refund.Response = reason;
                order.Refund.DecidedAt = DateTimeOffset.UtcNow;
                break;
            default: throw new ApiException(404, "Queue not found.");
        }
        db.AdminAudits.Add(new() { ActorId = UserId, ActorName = admin.FullName, Resource = kind, TargetId = id,
            Action = input.Action, Reason = kind == "support" ? "Replied to ticket" : reason });
        await db.SaveChangesAsync(ct);
        return new { saved = true };
    }

    [HttpGet("admin/operations/analytics/daily"), Authorize(Roles="Admin")]
    public async Task<object> Trends(CancellationToken ct, int days = 7)
    {
        await access.Require(UserId, "analytics.view", ct);
        if (days is not (7 or 30 or 90)) throw new ApiException(400, "Choose a 7, 30 or 90 day report.");
        var offset = TimeSpan.FromHours(7);
        var start = new DateTimeOffset(DateTimeOffset.UtcNow.ToOffset(offset).Date, offset).AddDays(1-days);
        var orders = await db.MerchantOrders.Where(o => o.CreatedAt >= start)
            .Select(o => new { o.CreatedAt, o.Status, o.Total, o.Merchant.Service, refunded = o.Refund != null && o.Refund.Status == "Approved" ? (o.Refund.Amount ?? o.Total) : 0 }).ToListAsync(ct);
        var rides = await db.Rides.Where(r => r.CreatedAt >= start).Select(r => new { r.CreatedAt, r.Status, r.Fare }).ToListAsync(ct);
        var parcels = await db.ParcelDeliveries.Where(p => p.CreatedAt >= start).Select(p => new { p.CreatedAt, p.Status, p.TotalFare }).ToListAsync(ct);
        var byOrder = orders.ToLookup(o => o.CreatedAt.ToOffset(offset).Date);
        var byRide = rides.ToLookup(r => r.CreatedAt.ToOffset(offset).Date);
        var byParcel = parcels.ToLookup(p => p.CreatedAt.ToOffset(offset).Date);
        return Enumerable.Range(0, days).Select(i =>
        {
            var day = start.AddDays(i).Date;
            var done = byOrder[day].Where(o => o.Status == MerchantOrderStatus.Delivered).ToList();
            var trips = byRide[day].Where(r => r.Status == RideStatus.Completed).ToList();
            var deliveries = byParcel[day].Where(p => p.Status == ParcelDeliveryStatus.Delivered).ToList();
            return new { date = DateOnly.FromDateTime(day), bookings = byOrder[day].Count() + byRide[day].Count() + byParcel[day].Count(),
                completed = done.Count + trips.Count + deliveries.Count,
                food = done.Where(o => o.Service == MerchantServiceKind.GrabFood).Sum(o => o.Total),
                shop = done.Where(o => o.Service == MerchantServiceKind.GrabExpress).Sum(o => o.Total),
                rides = trips.Sum(r => r.Fare), parcels = deliveries.Sum(p => p.TotalFare), refunds = done.Sum(o => o.refunded) };
        });
    }
}

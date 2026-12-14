using System.ComponentModel.DataAnnotations;
using System.Data;
using Grab.Api.Data;
using Grab.Api.Middleware;
using Grab.Api.Models;
using Grab.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Controllers;

[ApiController, Authorize, Route("api")]
public sealed class FinanceController(GrabDbContext db, AdminAccessService access, WalletService wallet) : ApiControllerBase
{
    public record Invitation([Required,StringLength(12)] string Code);
    public record PayoutDecision(bool Paid, [Required,StringLength(120, MinimumLength=3)] string Note);
    public record Policy(decimal Rate);

    [HttpGet("rewards"), Authorize(Roles="Customer")]
    public async Task<object> Rewards(CancellationToken ct)
    {
        var member = await Accounting.Member(db,UserId,ct);
        await db.SaveChangesAsync(ct);
        return new { member.Code, member.Points, canRefer = member.InvitedBy == null && !await db.MerchantOrders.AnyAsync(o => o.CustomerId == UserId,ct),
            referrals = await db.Members.CountAsync(m => m.InvitedBy == UserId && m.BonusOrderId != null,ct) };
    }

    [HttpPost("rewards/invite"), Authorize(Roles="Customer")]
    public async Task<object> Invite(Invitation body, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var member = await Accounting.Member(db,UserId,ct);
        var inviter = await db.Members.SingleOrDefaultAsync(m => m.Code == body.Code.Trim().ToUpper() && m.UserId != UserId,ct);
        if (inviter == null || inviter.InvitedBy == UserId || member.InvitedBy.HasValue || await db.MerchantOrders.AnyAsync(o => o.CustomerId == UserId,ct))
            throw new ApiException(409,"Use another customer’s valid invitation once before your first order.");
        member.InvitedBy = inviter.UserId;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new { saved=true };
    }

    private async Task<decimal> Available(Guid userId, CancellationToken ct)
    {
        var total = await db.Earnings.Where(x => x.UserId == userId && x.Demo == wallet.Demo).SumAsync(x => x.Gross - x.Fee,ct);
        return total - await db.Payouts.Where(p => p.UserId == userId && p.Demo == wallet.Demo && p.Status == "Paid").SumAsync(p => p.Amount,ct);
    }

    [HttpGet("earnings"), Authorize(Roles="Merchant,Driver")]
    public async Task<object> Earnings(CancellationToken ct) => new {
        wallet.Demo, balance=await Available(UserId,ct),
        payments=await db.Payouts.Where(p => p.UserId == UserId && p.Demo == wallet.Demo).OrderByDescending(p => p.CreatedAt).Take(50).ToListAsync(ct),
        entries=await db.Earnings.Where(x => x.UserId == UserId && x.Demo == wallet.Demo).OrderByDescending(x => x.CreatedAt).Take(100).ToListAsync(ct)
    };

    [HttpPost("earnings/request"), Authorize(Roles="Merchant,Driver")]
    public async Task<object> RequestFunds(CancellationToken ct)
    {
        var amount = await Available(UserId,ct);
        if (amount <= 0 || await db.Payouts.AnyAsync(p => p.UserId == UserId && p.Demo == wallet.Demo && p.Status == "Pending",ct))
            throw new ApiException(409,"No available earnings or a payout is already pending.");
        var request = new Payout { UserId=UserId, Demo=wallet.Demo, Amount=amount };
        db.Payouts.Add(request);
        await db.SaveChangesAsync(ct);
        return new { request.Id };
    }

    [HttpGet("admin/finance"), Authorize(Roles="Admin")]
    public async Task<object> Report(CancellationToken ct, [Range(1,365)] int days=30)
    {
        var actor = await access.Require(UserId,"payments.view",ct);
        var tz = TimeSpan.FromHours(7);
        var start = new DateTimeOffset(DateTimeOffset.UtcNow.ToOffset(tz).Date,tz).AddDays(1-days);
        var rows = await db.Earnings.Where(e => e.Demo == wallet.Demo && e.CreatedAt >= start)
            .GroupBy(e => new { e.Source,e.Refund }).Select(g => new { g.Key.Source,g.Key.Refund, gross=g.Sum(x => x.Gross),fee=g.Sum(x => x.Fee) }).ToListAsync(ct);
        var pending = await (from p in db.Payouts join u in db.Users on p.UserId equals u.Id
            where p.Demo == wallet.Demo && (p.Status == "Pending" || p.DecidedAt >= start)
            orderby p.DecidedAt != null, p.CreatedAt descending
            select new { p.Id,p.UserId,p.Amount,p.Status,p.CreatedAt,p.Note,u.FullName,u.Role }).Take(200).ToListAsync(ct);
        var checks = await db.WalletTopUps.Where(t => t.Demo == wallet.Demo && t.Status == "pending")
            .OrderBy(t => t.CreatedAt).Select(t => new { t.Id,t.Amount,t.ExpiresAt }).Take(100).ToListAsync(ct);
        return new { wallet.Demo, rate=await db.CommissionRules.Select(c => c.Rate).SingleOrDefaultAsync(ct), rows, pending, checks, manage=actor.IsSuper };
    }

    private async Task Audit(Guid target, string action, string reason, CancellationToken ct)
    {
        var admin = await access.RequireSuper(UserId,"Super administrator required.",ct);
        db.AdminAudits.Add(new() { ActorId=UserId,ActorName=admin.FullName,TargetId=target,Resource="payments",Action=action,Reason=reason });
        await db.SaveChangesAsync(ct);
    }

    [HttpPost("admin/finance/rate"), Authorize(Roles="Admin")]
    public async Task<object> Rate(Policy input,CancellationToken ct)
    {
        if (input.Rate < 0 || input.Rate > 100 || decimal.Round(input.Rate,2) != input.Rate) throw new ApiException(400,"Enter a percentage between 0 and 100.");
        var policy = await db.CommissionRules.SingleOrDefaultAsync(ct);
        if (policy == null) db.CommissionRules.Add(policy = new CommissionRule());
        policy.Rate = input.Rate;
        await Audit(UserId,"Updated commission",$"Future wallet sales at {input.Rate}%",ct);
        return new { saved=true };
    }

    [HttpPost("admin/finance/{id:guid}"), Authorize(Roles="Admin")]
    public async Task<object> Record(Guid id,PayoutDecision input,CancellationToken ct)
    {
        await access.RequireSuper(UserId,"Super administrator required.",ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var p = await db.Payouts.SingleOrDefaultAsync(x => x.Id == id && x.Demo == wallet.Demo && x.Status == "Pending",ct)
            ?? throw new ApiException(409,"No pending payout.");
        if (input.Paid && await Available(p.UserId,ct) < p.Amount)
            throw new ApiException(409,"Balance changed. Reject and request a new payout.");
        if (input.Note.Trim().Length < 3) throw new ApiException(400,"Enter the transfer reference or rejection reason.");
        p.Status = input.Paid ? "Paid" : "Rejected";
        p.Note = input.Note.Trim();
        p.DecidedAt = DateTimeOffset.UtcNow;
        await Audit(p.Id,p.Status,p.Note,ct);
        await tx.CommitAsync(ct);
        return new { saved=true };
    }
}

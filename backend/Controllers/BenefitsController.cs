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

[ApiController, Authorize(Roles = "Customer"), Route("api/plus")]
public sealed class BenefitsController(GrabDbContext db, WalletService wallet, OrderService orders) : ApiControllerBase
{
    private async Task<Wallet> Account(Guid owner, CancellationToken ct)
    {
        if (!wallet.Demo) throw new ApiException(409, "This service requires the demo wallet.");
        var row = await db.Wallets.SingleOrDefaultAsync(x => x.UserId == owner && x.Demo, ct);
        if (row != null) return row;
        row = new Wallet { UserId = owner, Demo = true };
        db.Wallets.Add(row);
        return row;
    }

    [HttpGet("benefits")]
    public async Task<object> Benefits(CancellationToken ct)
    {
        var w = await db.Wallets.SingleOrDefaultAsync(x => x.UserId == UserId && x.Demo, ct);
        var gifts = await db.Gifts.Where(x => x.Recipient == UserId && x.Redeemed == null)
            .Select(x => new { x.Id, x.Message, x.Amount }).ToListAsync(ct);
        return new { wallet.Demo, balance = w?.Balance ?? 0, w?.UnlimitedUntil, gifts };
    }

    public record BenefitPayment([Required] string Action, Guid Target, decimal Amount = 0, [MaxLength(140)] string? Message = null);

    [HttpPost("pay"), EnableRateLimiting("delivery-booking")]
    public async Task<IActionResult> Pay(BenefitPayment input, CancellationToken ct)
    {
        var account = await Account(UserId, ct);
        var reference = Guid.NewGuid();
        switch (input.Action)
        {
            case "unlimited":
                if (account.UnlimitedUntil > DateTimeOffset.UtcNow) throw new ApiException(409, "Membership is active.");
                wallet.Record(account, reference, "membership", -4.99m, "GrabUnlimited · one month");
                account.UnlimitedUntil = DateTimeOffset.UtcNow.AddMonths(1);
                break;
            case "redeem":
                var gift = await db.Gifts.SingleOrDefaultAsync(x => x.Id == input.Target && x.Recipient == UserId && x.Redeemed == null, ct)
                    ?? throw new ApiException(409, "No unused gift found.");
                wallet.Record(account, gift.Id, "redeem", gift.Amount, "Gift card redeemed");
                gift.Redeemed = DateTimeOffset.UtcNow;
                break;
            case "transfer":
            case "gift":
                if (input.Amount is < 0.01m or > 200 || decimal.Round(input.Amount, 2) != input.Amount)
                    throw new ApiException(400, "Choose $0.01–200 with at most two decimals.");
                if (input.Target == UserId || !await db.Users.AnyAsync(x => x.Id == input.Target && x.Role == Role.Customer && x.IsActive, ct))
                    throw new ApiException(400, "Choose another active customer.");
                var isGift = input.Action == "gift";
                wallet.Record(account, reference, input.Action, -input.Amount, (isGift ? "Gift" : "Transfer") + " to " + input.Target.ToString("N")[..8]);
                if (isGift) db.Gifts.Add(new Gift { Id = reference, Sender = UserId, Recipient = input.Target, Amount = input.Amount, Message = input.Message?.Trim() ?? "" });
                else wallet.Record(await Account(input.Target, ct), reference, "receive", input.Amount, "Received from " + UserId.ToString("N")[..8]);
                db.PushNotices.Add(new PushNotice { UserId = input.Target, Title = isGift ? "New gift card" : "Demo transfer received", Path = "/plus" });
                break;
            default: throw new ApiException(400, "Unknown payment.");
        }
        await db.SaveChangesAsync(ct);
        return StatusCode(201, new { reference, account.Balance });
    }

    public record Meals([Required] PlaceOrderRequest Order, [Range(2, 7)] int Count, bool Weekly);

    [HttpPost("meals")]
    public async Task<IActionResult> MealsPlan(Meals input, CancellationToken ct)
    {
        var r = input.Order;
        if (!wallet.Demo || r.ScheduledFor is not DateTimeOffset start || r.PaymentMethod != OrderPaymentMethod.Wallet ||
            r.ExpectedTotal == null || start > DateTimeOffset.UtcNow.AddDays(7) || r.UsePoints)
            throw new ApiException(400, "Choose scheduled food, a confirmed price and demo wallet without points.");
        await using var tx = db.Database.CurrentTransaction == null ? await db.Database.BeginTransactionAsync(ct) : null;
        var plan = Guid.NewGuid();
        var placed = new List<MerchantOrderDto>();
        for (int i = 0; i < input.Count; i++)
            placed.Add(await orders.Place(UserId, r with { ScheduledFor = start.AddDays(i * (input.Weekly ? 7 : 1)) }, ct, plan));
        if (tx != null) await tx.CommitAsync(ct);
        return StatusCode(201, placed);
    }
}

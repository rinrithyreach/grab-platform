using Grab.Api.Data;
using Grab.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Services;

// Persist allocations and rewards in the caller's order transaction.
public static class Accounting
{
    public static async Task<LoyaltyMember> Member(GrabDbContext db, Guid id, CancellationToken ct)
    {
        var member = await db.Members.SingleOrDefaultAsync(x => x.UserId == id,ct);
        if (member != null) return member;
        member = new LoyaltyMember { UserId = id };
        db.Members.Add(member);
        return member;
    }

    public static async Task Complete(GrabDbContext db, MerchantOrder order, CancellationToken ct)
    {
        if (order.CustomerId is Guid buyer)
        {
            var member = await Member(db, buyer, ct);
            order.PointsEarned = (int)decimal.Floor(order.Total - order.DeliveryFee);
            member.Points += order.PointsEarned;
            if (member.InvitedBy is Guid inviter && member.BonusOrderId == null)
            {
                member.BonusOrderId = order.Id;
                member.Points += 25;
                (await Member(db, inviter, ct)).Points += 25;
            }
        }
        // Cash is collected offline. Simulated cards and ride fares create no payable balance.
        if (order.WalletId is not Guid walletId) return;
        var demo = await db.Wallets.Where(w => w.Id == walletId).Select(w => w.Demo).SingleAsync(ct);
        var merchant = await db.Merchants.Where(m => m.Id == order.MerchantId).Select(m => m.UserId).SingleAsync(ct);
        var rate = await db.CommissionRules.Select(r => r.Rate).SingleOrDefaultAsync(ct);
        var goods = order.Total - order.DeliveryFee;
        db.Earnings.Add(new Earning { OrderId=order.Id, Source="Store", Demo=demo, UserId=merchant,
            Gross=goods + (order.DriverId == null ? order.DeliveryFee : 0),
            Fee=decimal.Round(goods * rate / 100,2,MidpointRounding.AwayFromZero) });
        if (order.DriverId is Guid driverId)
        {
            var driver = await db.Drivers.Where(d => d.Id == driverId).Select(d => d.UserId).SingleAsync(ct);
            db.Earnings.Add(new Earning { OrderId=order.Id, Source="Driver", Demo=demo, UserId=driver, Gross=order.DeliveryFee });
        }
    }

    public static async Task Reverse(GrabDbContext db, MerchantOrder order, CancellationToken ct)
    {
        if (order.CustomerId is Guid buyer && (order.PointsSpent > 0 || order.Status == MerchantOrderStatus.Delivered))
        {
            var member = await Member(db,buyer,ct);
            member.Points += order.PointsSpent - order.PointsEarned;
            if (member.BonusOrderId == order.Id && member.InvitedBy is Guid inviter)
            {
                member.Points -= 25;
                (await Member(db,inviter,ct)).Points -= 25;
                member.BonusOrderId = null;
            }
        }
        if (order.Status != MerchantOrderStatus.Delivered || order.WalletId == null) return;
        foreach (var sale in await db.Earnings.Where(x => x.OrderId == order.Id && !x.Refund).ToListAsync(ct))
            db.Earnings.Add(new Earning { OrderId=order.Id, UserId=sale.UserId, Source=sale.Source, Demo=sale.Demo,
                Gross=-sale.Gross, Fee=-sale.Fee, Refund=true });
    }
}

using Grab.Api.Data;
using Grab.Api.Middleware;
using Grab.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Services;

public sealed class WalletService(GrabDbContext db, BakongClient bakong)
{
    public bool Demo => bakong.Demo;

    public async Task<object> Read(Guid userId, CancellationToken ct)
    {
        var wallet = await db.Wallets.AsNoTracking().SingleOrDefaultAsync(w => w.UserId == userId && w.Demo == Demo, ct);
        var walletId = wallet?.Id ?? Guid.Empty;
        var txns = await db.WalletEntries.AsNoTracking().Where(x => x.WalletId == walletId)
            .OrderByDescending(x => x.CreatedAt).Take(100).ToListAsync(ct);
        var pending = await db.WalletTopUps.Where(x => x.UserId == userId && x.Demo == Demo && x.Status == "pending")
            .OrderByDescending(x => x.CreatedAt).Take(20).Select(x => new { x.Id, x.Amount, x.CreatedAt }).ToListAsync(ct);
        return new { balance = wallet?.Balance ?? 0, txns, pending, demo = Demo };
    }

    // The caller commits the ledger entry, balance and related order in one SaveChanges.
    internal void Record(Wallet wallet, Guid reference, string kind, decimal amount, string description)
    {
        if (wallet.Balance + amount < 0) throw new ApiException(409, "Insufficient wallet balance. Top up or choose a different payment method.");
        wallet.Balance += amount;
        db.WalletEntries.Add(new WalletEntry { WalletId = wallet.Id, Reference = reference, Kind = kind, Amount = amount, Description = description });
    }

    public async Task Debit(MerchantOrder order, CancellationToken ct)
    {
        if (!order.CustomerId.HasValue || order.Currency != PaymentCurrency.USD)
            throw new ApiException(400, "Wallet payments require a signed-in customer and USD.");
        var wallet = await db.Wallets.SingleOrDefaultAsync(w => w.UserId == order.CustomerId && w.Demo == Demo, ct)
            ?? throw new ApiException(409, "Top up your wallet before checkout.");
        order.WalletId = wallet.Id;
        Record(wallet, order.Id, "payment", -order.Total, order.Merchant.BusinessName);
    }

    internal async Task DebitCheckout(Guid customerId, List<MerchantOrder> orders, CancellationToken ct)
    {
        var wallet = await db.Wallets.SingleOrDefaultAsync(w => w.UserId == customerId && w.Demo == Demo, ct)
            ?? throw new ApiException(409, "Top up your wallet before checkout.");
        var reference = Guid.NewGuid();
        foreach (var order in orders)
        {
            order.WalletId = wallet.Id;
            order.CheckoutId = reference;
        }
        Record(wallet, reference, "payment", -orders.Sum(o => o.Total), $"Multi-store checkout · {orders.Count} stores · {reference.ToString("N")[..8]}");
    }

    internal async Task<Wallet> CheckShare(FoodGroupMember person, CancellationToken ct)
    {
        var account = await db.Wallets.SingleOrDefaultAsync(w => w.UserId == person.UserId && w.Demo == Demo, ct);
        if (account == null || account.Balance < person.Amount)
            throw new ApiException(409, "Each member needs a funded wallet covering their share. Check balances and retry.");
        return account;
    }

    internal async Task DebitGroup(FoodGroup group, MerchantOrder order, CancellationToken ct)
    {
        if (group.People.Sum(p => p.Amount) != order.Total || group.Demo != Demo)
            throw new ApiException(409, "Reopen the cart and review the new total.");
        foreach (var person in group.People.OrderBy(p => p.UserId))
        {
            var account = await CheckShare(person, ct);
            person.WalletId = account.Id;
            if (person.UserId == group.HostId) order.WalletId = account.Id;
            Record(account, person.Id, "payment", -person.Amount, $"Group order · {order.Merchant.BusinessName}");
        }
    }

    public async Task Refund(MerchantOrder order, CancellationToken ct)
    {
        if (order.WalletId == null) return;
        var shares = await db.FoodGroups.Where(g => g.OrderId == order.Id).SelectMany(g => g.People).ToListAsync(ct);
        if (shares.Count > 0)
        {
            if (shares.Sum(p => p.Amount) != order.Total) throw new InvalidOperationException("Invalid group payment total.");
            foreach (var person in shares.OrderBy(p => p.UserId))
            {
                var payer = await db.Wallets.SingleAsync(w => w.Id == person.WalletId && w.UserId == person.UserId, ct);
                Record(payer, person.Id, "refund", person.Amount, $"Group refund · {order.Merchant.BusinessName}");
            }
            return;
        }
        var wallet = await db.Wallets.SingleAsync(w => w.Id == order.WalletId && w.UserId == order.CustomerId, ct);
        Record(wallet, order.Id, "refund", order.Total, $"Refund · {order.Merchant.BusinessName}");
    }

    private static object View(WalletTopUp t) => new { t.Id, t.Status, t.Amount, t.PaidAmount, t.Currency, t.Qr,
        t.CreatedAt, t.ExpiresAt, t.PaidAt, t.Demo, method = "bakong_khqr" };

    public async Task<object> Create(Guid userId, decimal amount, PaymentCurrency currency, CancellationToken ct)
    {
        if (amount is < 1 or > 500 || amount != decimal.Round(amount, 2) || !Enum.IsDefined(currency)
            || currency == PaymentCurrency.KHR && amount != decimal.Truncate(amount))
            throw new ApiException(400, "Choose $1 to $500. KHR top-ups use whole dollar amounts.");
        var row = new WalletTopUp { UserId = userId, Amount = amount, Demo = Demo, Currency = currency,
            PaidAmount = currency == PaymentCurrency.USD ? amount : Currencies.ToKhr(amount) };
        row.ExpiresAt = row.CreatedAt.AddMinutes(5);
        row.Qr = Demo ? $"DEMO-ONLY|{row.Id}|{currency}|{row.PaidAmount}" : bakong.Generate(row);
        db.WalletTopUps.Add(row);
        await db.SaveChangesAsync(ct);
        return View(row);
    }

    public async Task<object> Check(Guid userId, Guid id, bool simulate, bool cancel, CancellationToken ct)
    {
        var t = await db.WalletTopUps.SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId && x.Demo == Demo, ct)
            ?? throw new ApiException(404, "Top-up not found.");
        if (simulate && !Demo) throw new ApiException(403, "Simulation is disabled.");
        if (t.Status != "pending") return View(t);
        var now = DateTimeOffset.UtcNow;
        // Live codes can settle while the dialog is closed. Keep them available for reconciliation.
        var hash = Demo ? simulate && now < t.ExpiresAt ? $"demo:{id}" : null : await bakong.Verify(t, ct);
        if (hash != null)
        {
            var wallet = await db.Wallets.SingleOrDefaultAsync(w => w.UserId == userId && w.Demo == Demo, ct);
            if (wallet == null) db.Wallets.Add(wallet = new Wallet { UserId = userId, Demo = Demo });
            Record(wallet, t.Id, "topup", t.Amount, Demo ? "Demo credit" : "Bakong KHQR");
            t.Status = "paid";
            t.PaymentHash = hash;
            t.PaidAt = now;
        }
        else if (now >= t.ExpiresAt) t.Status = "expired";
        else if (Demo && cancel) t.Status = "cancelled";
        await db.SaveChangesAsync(ct);
        return View(t);
    }
}

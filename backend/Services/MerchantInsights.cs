using Grab.Api.DTOs;
using Grab.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Services;

public partial class MerchantService
{
    public async Task<object> InventoryReport(Guid userId, CancellationToken ct)
    {
        var store = await Mine(userId, ct);
        var movements = from m in db.StockMovements
                        join l in db.MerchantListings on m.ListingId equals l.Id
                        where l.MerchantId == store.Id
                        select new { m.Id, l.Title, m.Variant, m.Before, m.After, m.Reason, m.CreatedAt };
        var start = DateTimeOffset.UtcNow.AddDays(-30);
        var restocked = await movements.Where(x => x.CreatedAt >= start && x.Reason == "Restocked")
            .SumAsync(x => (long?)x.After - x.Before, ct) ?? 0;
        var recent = await movements.OrderByDescending(x => x.Id).Take(50).ToListAsync(ct);
        var sales = await (from order in db.MerchantOrders
                           where order.MerchantId == store.Id && order.Status == MerchantOrderStatus.Delivered &&
                               order.UpdatedAt >= start
                           from line in order.Items
                           where order.Refund == null || order.Refund.Status != "Approved" || (order.Refund.LineId != null && order.Refund.LineId != line.Id)
                           group line by new { line.ListingId, line.ChoiceId } into product
                           select new { product.Key.ListingId, product.Key.ChoiceId, Sold = product.Sum(i => (long)i.Quantity) })
            .ToDictionaryAsync(s => (s.ListingId, s.ChoiceId), s => s.Sold, ct);
        var listings = db.MerchantListings.Where(l => l.MerchantId == store.Id && l.IsPublished);
        var products = await listings.Where(l => l.Stock != null)
            .Select(l => new { l.Id, Choice = (Guid?)null, l.Title, Variant = (string?)null, Stock = l.Stock!.Value, l.LowStockThreshold })
            .Concat(listings.SelectMany(l => l.Choices.Select(v => new {
                l.Id, Choice = (Guid?)v.Id, l.Title, Variant = (string?)v.Name, v.Stock, l.LowStockThreshold
            }))).ToListAsync(ct);
        var forecast = products.Select(p => {
            var sold = sales.GetValueOrDefault((p.Id, p.Choice));
            var nextWeek = (long)decimal.Ceiling(sold * 7m / 30);
            return new {
                p.Id, p.Choice, p.Title, p.Variant, p.Stock, sold, nextWeek,
                daysLeft = sold == 0 ? (decimal?)null : decimal.Round(p.Stock * 30m / sold, 1),
                restock = Math.Max(0, nextWeek + p.LowStockThreshold - p.Stock)
            };
        }).OrderByDescending(p => p.restock).ThenByDescending(p => p.sold).ThenBy(p => p.Title);
        return new { restocked, recent, forecast };
    }

    public async Task<object> Recommendations(Guid customerId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var delivered = db.MerchantOrders.Where(o => o.Status == MerchantOrderStatus.Delivered &&
            (o.Refund == null || o.Refund.Status != "Approved" || o.Refund.LineId != null));
        var purchases = await (from o in delivered
                               where o.CustomerId == customerId
                               from i in o.Items
                               where o.Refund == null || o.Refund.Status != "Approved" || o.Refund.LineId != i.Id
                               join l in db.MerchantListings on i.ListingId equals l.Id
                               orderby o.CreatedAt descending
                               select new { i.ListingId, l.MerchantId, l.CategoryId, i.Quantity }).Take(100).ToListAsync(ct);
        var popular = delivered.Where(o => o.CreatedAt >= now.AddDays(-30)).SelectMany(o => o.Items.Where(i=>o.Refund==null || o.Refund.Status!="Approved" || o.Refund.LineId!=i.Id))
            .GroupBy(i => i.ListingId).Select(g => new { Id = g.Key, Sold = g.Sum(i => (long)i.Quantity) });
        var products = purchases.Select(p => p.ListingId).Distinct().ToArray();
        var stores = purchases.Select(p => p.MerchantId).Distinct().ToArray();
        var categories = purchases.Where(p => p.CategoryId.HasValue).Select(p => p.CategoryId!.Value).Distinct().ToArray();
        // Keep the candidate set bounded while including repeat purchases and related products.
        var candidates = await (from l in db.MerchantListings.AsNoTracking()
            join sales in popular on l.Id equals sales.Id into matches
            from sale in matches.DefaultIfEmpty()
            where l.IsPublished && l.Merchant.Approval == "Approved" && l.Merchant.Service != MerchantServiceKind.GrabRide
                && (l.Merchant.PausedUntil == null || l.Merchant.PausedUntil <= now)
                && (l.Stock == null || l.Stock > 0 || l.Choices.Any(c => c.Stock > 0))
                && db.Users.Any(u => u.Id == l.Merchant.UserId && u.IsActive)
            orderby products.Contains(l.Id) descending, (stores.Contains(l.MerchantId) ||
                l.CategoryId.HasValue && categories.Contains(l.CategoryId.Value)) descending,
                sale.Sold descending, l.UpdatedAt descending, l.Id
            select new { l.Id, l.MerchantId, l.CategoryId, Sold = (long?)sale.Sold ?? 0 }).Take(150).ToListAsync(ct);
        var ranked = candidates.OrderByDescending(l =>
            purchases.Sum(p => p.ListingId == l.Id ? 6 + Math.Min(3, p.Quantity)
                : p.CategoryId != null && p.CategoryId == l.CategoryId ? 3 : p.MerchantId == l.MerchantId ? 2 : 0)
            + Math.Min(5, Math.Log2(1 + l.Sold))).ToList();
        var ids = ranked.Select(l => l.Id).ToArray();
        var available = await db.MerchantListings.AsNoTracking().Include(l => l.Merchant).Include(l => l.Choices)
            .Where(l => ids.Contains(l.Id) && l.IsPublished && l.Merchant.Approval == "Approved")
            .ToDictionaryAsync(l => l.Id, ct);
        var offers = ids.Where(available.ContainsKey).Select(id => available[id])
            .Where(l => BusinessHours.Open(l.Merchant.OpeningHours, now)).Take(8).Select(Offer).ToList();
        return new { personalized = purchases.Count > 0, offers };
    }
}

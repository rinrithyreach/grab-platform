using Grab.Api.Data;
using Grab.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Services;

internal static class Inventory
{
    // Audit the actual balance change in the same transaction as the order or edit.
    internal static void Record(GrabDbContext db)
    {
        var changes = db.ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToList();
        var orders = changes.Where(e => e.Entity is MerchantOrder).Select(e => (MerchantOrder)e.Entity).ToList();
        foreach (var entry in changes)
        {
            Guid listingId;
            ProductChoice? variant = null;
            if (entry.Entity is MerchantListing listing) listingId = listing.Id;
            else if (entry.Entity is ProductChoice choice)
            {
                variant = choice;
                listingId = choice.ListingId;
            }
            else continue;
            var stock = entry.Property("Stock");
            int? before = entry.State == EntityState.Added ? null : (int?)stock.OriginalValue;
            int? after = entry.State == EntityState.Deleted ? null : (int?)stock.CurrentValue;
            if (before == after) continue;
            var order = orders.FirstOrDefault(o => o.Items.Any(i => i.StockReserved &&
                i.ListingId == listingId && i.ChoiceId == variant?.Id));
            var reason = order != null ? after < before ? "Reserved" : "Released"
                : before == null ? "Opening" : after == null ? "Stopped" : after > before ? "Restocked" : "Adjusted";
            db.StockMovements.Add(new StockMovement {
                ListingId = listingId, ChoiceId = variant?.Id, Variant = variant?.Name,
                Before = before, After = after, Reason = reason
            });
            if (reason != "Reserved" || order?.Merchant == null) continue;
            var product = db.MerchantListings.Local.FirstOrDefault(l => l.Id == listingId);
            if (product == null || !(before > product.LowStockThreshold && after <= product.LowStockThreshold || after == 0)) continue;
            var title = $"{(after == 0 ? "Sold out" : "Low stock")} · {variant?.Name ?? product.Title}";
            db.PushNotices.Add(new PushNotice {
                UserId = order.Merchant.UserId, Title = title.Length <= 64 ? title : title[..62] + "…", Path = "/merchant"
            });
        }
    }
}

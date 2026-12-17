using System.Text.Json;
using Grab.Api.Data;
using Grab.Api.Middleware;
using Grab.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Services;

internal static class Kitchen
{
    internal static async Task Restock(GrabDbContext db, Ingredient item, CancellationToken ct)
    {
        if (item.Stock <= item.Threshold && !await db.SupplyOrders.AnyAsync(x => x.IngredientId == item.Id && x.Received == null, ct))
            db.SupplyOrders.Add(new SupplyOrder { IngredientId = item.Id, Units = item.Batch });
    }

    internal static async Task Reserve(GrabDbContext db, MerchantOrder order, bool reserve, CancellationToken ct)
    {
        var store = order.Merchant;
        if (store.Service != MerchantServiceKind.GrabFood) return;
        if (store.KitchenLimit > 0)
        {
            var at = order.ScheduledFor ?? order.CreatedAt;
            var start = new DateTimeOffset(at.Year, at.Month, at.Day, at.Hour, at.Minute / 15 * 15, 0, at.Offset);
            var end = start.AddMinutes(15);
            var count = await db.MerchantOrders.CountAsync(o => o.MerchantId == store.Id && (o.ScheduledFor ?? o.CreatedAt) >= start &&
                (o.ScheduledFor ?? o.CreatedAt) < end && o.Status != MerchantOrderStatus.Cancelled && o.Status != MerchantOrderStatus.Rejected, ct);
            if (count >= store.KitchenLimit) throw new ApiException(409, "Kitchen full for this quarter hour. Choose a later time.");
            order.PrepDelay = count * 15 / store.KitchenLimit;
            if (reserve)
            {
                db.Entry(store).Property(m => m.KitchenRevision).CurrentValue = Guid.NewGuid();
                db.Entry(store).Property(m => m.KitchenRevision).IsModified = true;
            }
        }
        var quantities = order.Items.GroupBy(x => x.ListingId).ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));
        var ids = quantities.Keys.ToArray();
        var recipes = await db.Recipes.Where(x => ids.Contains(x.ListingId)).ToListAsync(ct);
        if (recipes.Count == 0) return;
        var used = recipes.GroupBy(r => r.IngredientId).ToDictionary(g => g.Key, g => g.Sum(r => r.Units * quantities[r.ListingId]));
        var keys = used.Keys.ToArray();
        decimal cost = 0;
        foreach (var item in await db.Ingredients.Where(x => x.MerchantId == store.Id && keys.Contains(x.Id)).ToListAsync(ct))
        {
            if (item.Stock < used[item.Id]) throw new ApiException(409, "The kitchen is out of an ingredient. Select another dish.");
            if (!reserve) continue;
            item.Stock -= used[item.Id];
            cost += item.UnitCost * used[item.Id];
            await Restock(db, item, ct);
        }
        if (!reserve) return;
        order.IngredientCostCents = (long)decimal.Round(cost * 100, 0, MidpointRounding.AwayFromZero);
        order.Ingredients = JsonSerializer.Serialize(used);
    }

    internal static async Task Restore(GrabDbContext db, MerchantOrder order, CancellationToken ct)
    {
        if (order.Ingredients == null) return;
        var used = JsonSerializer.Deserialize<Dictionary<Guid, int>>(order.Ingredients)!;
        var keys = used.Keys.ToArray();
        foreach (var item in await db.Ingredients.Where(x => x.MerchantId == order.MerchantId && keys.Contains(x.Id)).ToListAsync(ct))
            item.Stock += used[item.Id];
        order.Ingredients = null;
    }
}

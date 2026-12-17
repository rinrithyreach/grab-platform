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

[ApiController, Route("api/plus")]
public sealed class KitchenController(GrabDbContext db) : ApiControllerBase
{
    private async Task<Merchant> Store(CancellationToken ct) =>
        await db.Merchants.SingleOrDefaultAsync(x => x.UserId == UserId && x.Approval == "Approved" && x.Service == MerchantServiceKind.GrabFood, ct)
            ?? throw new ApiException(403, "An approved restaurant account is required.");

    [HttpGet("branches/{id:guid}"), Authorize(Roles = "Customer")]
    public async Task<object> Branches(Guid id, CancellationToken ct) =>
        await db.Branches.Where(b => b.MerchantId == id && b.Open && db.Merchants.Any(m => m.Id == id && m.Approval == "Approved")).ToListAsync(ct);

    [HttpGet("kitchen"), Authorize(Roles = "Merchant")]
    public async Task<object> Read(CancellationToken ct)
    {
        var m = await Store(ct);
        var since = DateTimeOffset.UtcNow.AddDays(-30);
        var listings = db.MerchantListings.Where(x => x.MerchantId == m.Id);
        var ingredients = db.Ingredients.Where(x => x.MerchantId == m.Id);
        var sales = db.MerchantOrders.Where(x => x.MerchantId == m.Id && x.UpdatedAt >= since && x.Status == MerchantOrderStatus.Delivered);
        var rows = await sales.Select(o => new
        {
            o.BranchId,
            revenue = o.Total - o.DeliveryFee,
            refund = o.Refund != null && o.Refund.Status == "Approved" ? o.Refund.Amount ?? (o.Total - o.DeliveryFee) : 0,
            o.IngredientCostCents
        }).ToListAsync(ct);
        var commission = await db.Earnings.Where(e => e.Source == "Store" && e.UserId == UserId && sales.Any(o => o.Id == e.OrderId)).SumAsync(e => e.Fee, ct);
        var expenses = await db.Expenses.Where(x => x.MerchantId == m.Id && x.CreatedAt >= since).OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
        var revenue = rows.Sum(x => x.revenue - x.refund);
        var cost = rows.Sum(x => x.IngredientCostCents) / 100m;
        var other = expenses.Sum(x => x.Amount);
        var branches = await db.Branches.Where(x => x.MerchantId == m.Id).ToListAsync(ct);
        return new
        {
            m.KitchenLimit,
            branches = branches.Select(b => new
            {
                b.Id,
                b.Name,
                b.Address,
                b.Open,
                sales = rows.Where(x => x.BranchId == b.Id).Sum(x => x.revenue - x.refund)
            }),
            ingredients = await ingredients.ToListAsync(ct),
            listings = await listings.Select(x => new { x.Id, x.Title }).ToListAsync(ct),
            recipes = await db.Recipes.Where(x => listings.Any(l => l.Id == x.ListingId)).ToListAsync(ct),
            supplies = await db.SupplyOrders.Where(x => ingredients.Any(i => i.Id == x.IngredientId) && x.Received == null).ToListAsync(ct),
            revenue,
            cost,
            commission,
            other,
            profit = revenue - cost - other - commission,
            expenses
        };
    }

    public record KitchenChange([Required] string Action, Guid Id, Guid ListingId, [MaxLength(80)] string? Name,
        [MaxLength(180)] string? Detail, [Range(0, 1000000)] int Units, [Range(0, 1000000)] int Threshold,
        [Range(0, 1000000)] int Batch, [Range(0, 100000)] decimal Cost);

    [HttpPost("kitchen"), Authorize(Roles = "Merchant")]
    public async Task<object> ChangeKitchen(KitchenChange r, CancellationToken ct)
    {
        var store = await Store(ct);
        string Text(string? raw) => string.IsNullOrWhiteSpace(raw) ? throw new ApiException(400, "Fill in the required text.") : raw.Trim();
        switch (r.Action)
        {
            case "capacity":
                if (r.Units > 200) throw new ApiException(400, "Limit must be 0–200.");
                store.KitchenLimit = r.Units;
                store.KitchenRevision = Guid.NewGuid();
                break;
            case "branch":
                db.Branches.Add(new Branch { MerchantId = store.Id, Name = Text(r.Name), Address = Text(r.Detail) });
                break;
            case "toggle":
                var branch = await db.Branches.SingleOrDefaultAsync(x => x.MerchantId == store.Id && x.Id == r.Id, ct) ?? throw new ApiException(404, "Unknown branch.");
                branch.Open = !branch.Open;
                break;
            case "expense":
                if (r.Cost < 0.01m) throw new ApiException(400, "Enter an expense amount.");
                db.Expenses.Add(new Expense { MerchantId = store.Id, Name = Text(r.Name), Amount = decimal.Round(r.Cost, 2) });
                break;
            case "ingredient":
                if (r.Batch <= r.Threshold || r.Detail?.Length > 120) throw new ApiException(400, "Choose a batch larger than the threshold and a supplier up to 120 characters.");
                var item = new Ingredient { MerchantId = store.Id, Name = Text(r.Name), Supplier = Text(r.Detail), Stock = r.Units, UnitCost = r.Cost, Threshold = r.Threshold, Batch = r.Batch };
                db.Ingredients.Add(item);
                await Kitchen.Restock(db, item, ct);
                break;
            case "recipe":
                if (r.Units > 10000 || !await db.Ingredients.AnyAsync(i => i.Id == r.Id && i.MerchantId == store.Id, ct) ||
                    !await db.MerchantListings.AnyAsync(i => i.Id == r.ListingId && i.MerchantId == store.Id, ct))
                    throw new ApiException(400, "Select your own product and ingredient, up to 10,000 units.");
                var recipe = await db.Recipes.SingleOrDefaultAsync(x => x.ListingId == r.ListingId && x.IngredientId == r.Id, ct);
                if (recipe != null && r.Units == 0) db.Recipes.Remove(recipe);
                else if (recipe != null) recipe.Units = r.Units;
                else if (r.Units > 0) db.Recipes.Add(new Recipe { IngredientId = r.Id, ListingId = r.ListingId, Units = r.Units });
                break;
            case "receive":
                var supply = await db.SupplyOrders.SingleOrDefaultAsync(x => x.Id == r.Id && x.Received == null, ct) ?? throw new ApiException(409, "No open purchase order.");
                var ingredient = await db.Ingredients.SingleOrDefaultAsync(x => x.Id == supply.IngredientId && x.MerchantId == store.Id, ct)
                    ?? throw new ApiException(404, "Unknown ingredient.");
                ingredient.Stock = checked(ingredient.Stock + supply.Units);
                supply.Received = DateTimeOffset.UtcNow;
                break;
            default: throw new ApiException(400, "Unknown change.");
        }
        await db.SaveChangesAsync(ct);
        return new { saved = true };
    }
}

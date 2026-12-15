using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Grab.Api.Data;
using Grab.Api.DTOs;
using Grab.Api.Middleware;
using Grab.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Services;

public record StartGroup(Guid MerchantId, [Required, MaxLength(300)] string Address,
    [Required, MaxLength(32)] string Name, double? Latitude = null, double? Longitude = null);
public record GroupChange([Required] string Action, int Revision, [MaxLength(32)] string? Name = null,
    [MaxLength(OrderLimits.MaxLines)] List<OrderItemRequest>? Items = null, Guid? MemberId = null,
    [MaxLength(64)] string? CartVersion = null);

public sealed class FoodGroupService(GrabDbContext db, OrderService orders, WalletService wallet, PlatformSettingsService platform)
{
    private static List<MerchantOrderItemDto> Lines(FoodGroupMember p) =>
        JsonSerializer.Deserialize<List<MerchantOrderItemDto>>(p.ItemsJson)!;

    // An edit made while a friend was adding food can still be applied if this person's lines are unchanged.
    private static string CartVersion(FoodGroupMember p) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(p.Id + p.ItemsJson)));

    private static FoodGroupMember NewMember(Guid userId, string? name, int seat)
    {
        var label = name?.Trim() ?? "";
        if (label.Length is < 1 or > 32 || label.Any(char.IsControl))
            throw new ApiException(400, "Choose a display name for this group.");
        return new() { UserId = userId, Name = label, Seat = seat };
    }

    public async Task<object> Create(Guid userId, StartGroup input, CancellationToken ct)
    {
        await platform.RequireService(MerchantServiceKind.GrabFood, ct);
        var store = await db.Merchants.SingleOrDefaultAsync(m => m.Id == input.MerchantId &&
            m.Service == MerchantServiceKind.GrabFood && m.Approval == "Approved" &&
            db.Users.Any(u => u.Id == m.UserId && u.IsActive), ct)
            ?? throw new ApiException(404, "Restaurant unavailable.");
        var now = DateTimeOffset.UtcNow;
        if (store.PausedUntil > now || !BusinessHours.Open(store.OpeningHours, now))
            throw new ApiException(409, "This restaurant is closed.");
        FoodDelivery.Price(new MerchantOrder { Merchant = store }, input.Latitude, input.Longitude);
        var group = new FoodGroup {
            HostId = userId, MerchantId = store.Id, Address = OrderService.Address(input.Address),
            Latitude = input.Latitude, Longitude = input.Longitude, Demo = wallet.Demo,
            People = [NewMember(userId, input.Name, 1)]
        };
        db.FoodGroups.Add(group);
        await db.SaveChangesAsync(ct);
        return new { group.Id };
    }

    public async Task<object> Mine(Guid userId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        return await (from g in db.FoodGroups
                      join m in db.Merchants on g.MerchantId equals m.Id
                      where g.People.Any(p => p.UserId == userId) && !g.Cancelled &&
                            (g.OrderId != null || g.ExpiresAt > now)
                      orderby g.CreatedAt descending
                      select new { g.Id, m.BusinessName, g.CreatedAt, g.OrderId, g.Locked,
                          count = g.People.Count, host = g.HostId == userId }).Take(50).ToListAsync(ct);
    }

    public async Task<object> Read(Guid userId, Guid id, CancellationToken ct)
    {
        var g = await db.FoodGroups.AsNoTracking().Include(g => g.People).SingleOrDefaultAsync(g => g.Id == id, ct)
            ?? throw new ApiException(404, "Group not found.");
        var store = await db.Merchants.Where(m => m.Id == g.MerchantId).Select(m => m.BusinessName).SingleAsync(ct);
        var state = g.OrderId != null ? "Placed" : g.Cancelled ? "Cancelled" :
            g.ExpiresAt <= DateTimeOffset.UtcNow ? "Expired" : g.Locked ? "Locked" : "Open";
        // An invitation alone cannot read the address, cart, or tracking data.
        var me = g.People.SingleOrDefault(p => p.UserId == userId);
        if (me == null || state is "Expired" or "Cancelled")
            return new { g.Id, store, state, g.Revision, joined = false };
        var tracking = g.OrderId == null ? null : await db.MerchantOrders.Where(o => o.Id == g.OrderId)
            .Select(o => new {
                o.Id, o.Status, o.EstimatedDeliveryAt, o.ReadyAt, o.Expired, assigned = o.DriverId != null,
                refund = o.Refund == null ? null : o.Refund.Status,
                driverLocation = o.Status == MerchantOrderStatus.OnTheWay && o.DriverLatitude != null &&
                    o.DriverLongitude != null && o.DriverUpdatedAt != null
                    ? new { latitude = o.DriverLatitude, longitude = o.DriverLongitude, updatedAt = o.DriverUpdatedAt } : null
            }).SingleAsync(ct);
        return new {
            g.Id, store, state, g.Revision, joined = true, g.MerchantId, g.Address, g.ExpiresAt, g.Demo, tracking,
            cartVersion = CartVersion(me),
            people = g.People.OrderBy(p => p.Seat).Select(p => new {
                p.Id, p.Name, p.Seat, host = p.UserId == g.HostId, me = p.UserId == userId,
                items = Lines(p), p.Fee, p.Discount, p.Amount, p.Approved
            })
        };
    }

    public async Task<object> Change(Guid userId, Guid id, GroupChange input, CancellationToken ct)
    {
        // Serialize edits and the last two concurrent approvals on the same cart.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var g = await db.FoodGroups.FromSqlInterpolated($"SELECT * FROM [FoodGroups] WITH (UPDLOCK) WHERE [Id] = {id}")
            .Include(x => x.People).SingleOrDefaultAsync(ct) ?? throw new ApiException(404, "Group not found.");
        var me = g.People.SingleOrDefault(p => p.UserId == userId);
        if (me == null && input.Action != "join") throw new ApiException(403, "Join this group first.");
        if (g.OrderId != null && input.Action == "approve") return new { g.Id };
        if (g.Cancelled || g.OrderId != null || g.ExpiresAt <= DateTimeOffset.UtcNow)
            throw new ApiException(409, "This group is closed.");
        if (input.Action is "lock" or "cancel" or "remove" && g.HostId != userId)
            throw new ApiException(403, "Only the host can do this.");
        var sameCart = input.Action == "items" && input.CartVersion == CartVersion(me!);
        if (input.Action != "join" && g.Revision != input.Revision && !sameCart)
            throw new ApiException(409, "The cart changed. Review the latest items and try again.");
        switch (input.Action)
        {
            case "join" when !g.Locked && me == null:
                if (g.People.Count >= 10) throw new ApiException(409, "This group is full.");
                var newcomer = NewMember(userId, input.Name, g.People.Max(p => p.Seat) + 1);
                newcomer.GroupId = g.Id;
                db.FoodGroupMembers.Add(newcomer);
                break;
            case "items" when !g.Locked && input.Items != null:
                if (input.Items.Count + g.People.Where(p => p != me).Sum(p => Lines(p).Count) > OrderLimits.MaxLines)
                    throw new ApiException(400, "The group can order up to 30 lines.");
                me!.ItemsJson = input.Items.Count == 0 ? "[]" : JsonSerializer.Serialize(
                    (await orders.Build(userId, g.MerchantId, input.Items, ct, null)).Items.Select(ProductOptions.Receipt));
                break;
            case "leave" when userId != g.HostId && !g.Locked:
                g.People.Remove(me!);
                break;
            case "remove" when !g.Locked:
                var member = g.People.SingleOrDefault(p => p.Id == input.MemberId && p.UserId != userId)
                    ?? throw new ApiException(404, "Member not found.");
                g.People.Remove(member);
                break;
            case "cancel":
                g.Cancelled = true;
                break;
            case "lock" when !g.Locked:
                if (g.People.Count < 2 || g.People.Any(p => Lines(p).Count == 0))
                    throw new ApiException(409, "Invite at least one friend. Everyone needs to choose their items.");
                g.Demo = wallet.Demo;
                await Price(g, false, ct);
                g.Locked = true;
                break;
            case "reopen" when g.Locked:
                g.Locked = false;
                foreach (var p in g.People)
                {
                    p.Approved = false;
                    p.Fee = p.Discount = p.Amount = 0;
                }
                break;
            case "approve" when g.Locked && g.Demo == wallet.Demo:
                await wallet.CheckShare(me!, ct);
                me!.Approved = true;
                if (g.People.All(p => p.Approved))
                {
                    foreach (var p in g.People.OrderBy(p => p.UserId)) await orders.RequireCustomer(p.UserId, ct);
                    var order = await Price(g, true, ct);
                    await wallet.DebitGroup(g, order, ct);
                    db.MerchantOrders.Add(order);
                    g.OrderId = order.Id;
                    db.PushNotices.Add(new() { UserId = order.Merchant.UserId, Title = "New group order", Path = "/merchant" });
                    foreach (var p in g.People)
                        db.PushNotices.Add(new() { UserId = p.UserId, Title = "Group order placed", Path = "/groups" });
                }
                break;
            default:
                throw new ApiException(409, "Refresh this group or reopen the cart to make changes.");
        }
        // Approvals share a revision. Any new cart or quote invalidates all prior consent.
        if (input.Action != "approve") g.Revision++;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new { g.Id };
    }

    private static string ProductKey(MerchantOrderItemDto line) =>
        $"{line.ListingId}/{line.ChoiceId}/" + string.Join(",", (line.AddOns ?? []).Select(a => a.Id).Order());

    private async Task<MerchantOrder> Price(FoodGroup g, bool checkout, CancellationToken ct)
    {
        var people = g.People.OrderBy(p => p.Seat).ToList();
        var items = people.SelectMany(Lines).Select(i =>
            new OrderItemRequest(i.ListingId, i.Quantity, i.ChoiceId, i.AddOns?.Select(a => a.Id).ToList())).ToList();
        var request = new PlaceOrderRequest(g.MerchantId, items, g.Address, $"Group order · {people.Count} people",
            OrderPaymentMethod.Wallet, DeliveryLatitude: g.Latitude, DeliveryLongitude: g.Longitude);
        var order = await orders.Prepare(g.HostId, request, ct, reserve: checkout);
        if (order.Merchant.Service != MerchantServiceKind.GrabFood) throw new ApiException(409, "Restaurant unavailable.");
        var prices = order.Items.Select(ProductOptions.Receipt).ToDictionary(ProductKey);
        decimal previous = 0;
        for (var index = 0; index < people.Count; index++)
        {
            var p = people[index];
            var lines = Lines(p).Select(i => {
                var current = prices[ProductKey(i)];
                return current with { Quantity = i.Quantity, LineTotal = i.Quantity * current.UnitPrice };
            }).ToList();
            var snapshot = JsonSerializer.Serialize(lines);
            var subtotal = lines.Sum(l => l.LineTotal);
            // Difference of cumulative allocations keeps even odd cents exact.
            decimal Discount(decimal amount) => decimal.Round(order.Discount * amount / order.Subtotal, 2);
            decimal Fee(int count) => decimal.Round(order.DeliveryFee * count / people.Count, 2);
            var fee = Fee(index + 1) - Fee(index);
            var discount = Discount(previous + subtotal) - Discount(previous);
            previous += subtotal;
            if (checkout && (snapshot != p.ItemsJson || p.Fee != fee || p.Discount != discount))
                throw new ApiException(409, "Prices changed. Reopen the cart for everyone to review their share.");
            p.ItemsJson = snapshot;
            p.Fee = fee;
            p.Discount = discount;
            p.Amount = subtotal - discount + fee;
        }
        return order;
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Grab.Api.Data;
using Grab.Api.DTOs;
using Grab.Api.Models;
using Microsoft.Extensions.DependencyInjection;

namespace Grab.Api.Tests;

public partial class ApiTests
{
    private static async Task FundGroupWallet(HttpClient buyer)
    {
        var top = await Success(buyer.PostAsJsonAsync("/api/wallet/topups", new { amount = 30, currency = "USD" }));
        await Success(buyer.PostAsync($"/api/wallet/topups/{top.GetProperty("id")}/simulate", null));
    }

    private static async Task<decimal> GroupBalance(HttpClient buyer) =>
        (await Success(buyer.GetAsync("/api/wallet"))).GetProperty("balance").GetDecimal();

    [Fact]
    public async Task Friends_edit_concurrently_and_split_odd_cents_without_losing_variant_or_addon_details()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var merchant = f.CreateClient();
        using var host = f.CreateClient();
        using var second = f.CreateClient();
        using var third = f.CreateClient();
        using var fourth = f.CreateClient();
        HttpClient[] buyers = [host, second, third, fourth];
        foreach (var buyer in buyers) await Register(buyer, f.Password);
        await MerchantAccount(merchant, f.Password);
        var (store, item) = await PublishedListing(merchant);
        var edit = new MerchantListingRequest(item.Title, item.Description, item.Price, item.ImageId, true, false,
            Stock: 0, Choices: [new(null, "Large", 6m, 4)], AddOns: [new(Guid.Empty, "Egg", 1m)]);
        var updated = await Read<MerchantListingDto>(await merchant.PatchAsJsonAsync($"/api/merchants/listings/{item.Id}", edit, Json));
        var choice = updated.Choices!.Single().Id;
        var egg = updated.AddOns!.Single().Id;
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GrabDbContext>();
            db.Promotions.Add(new Promotion { Name = "Lunch deal", Kind = "amount", Value = 1.01m });
            await db.SaveChangesAsync();
        }
        var created = await Success(host.PostAsJsonAsync("/api/food-groups", new { merchantId = store.Id, name = "Host", address = "Gate 1 RULE" }));
        var path = "/api/food-groups/" + created.GetProperty("id");
        await Task.WhenAll(buyers.Skip(1).Select((b, i) => Success(b.PostAsJsonAsync(path, new { action = "join", name = "Guest " + i }))));
        var views = await Task.WhenAll(buyers.Select(b => Success(b.GetAsync(path))));
        Task<HttpResponseMessage> Edit(int i) => buyers[i].PostAsJsonAsync(path, new {
            action = "items", revision = 3, cartVersion = views[i].GetProperty("cartVersion").GetString(),
            items = new[] { new OrderItemRequest(item.Id, 1, choice, i == 0 ? [egg] : []) }
        });
        await Task.WhenAll(Enumerable.Range(0, 4).Select(i => Success(Edit(i))));
        Assert.Equal(HttpStatusCode.Conflict, (await Edit(0)).StatusCode);
        await Success(host.PostAsJsonAsync(path, new { action = "lock", revision = 7 }));
        var people = (await Success(host.GetAsync(path))).GetProperty("people").EnumerateArray().ToList();
        Assert.Equal(1.50m, people.Sum(p => p.GetProperty("fee").GetDecimal()));
        Assert.All(people, p => Assert.InRange(p.GetProperty("fee").GetDecimal(), 0.37m, 0.38m));
        Assert.Equal(1.01m, people.Sum(p => p.GetProperty("discount").GetDecimal()));
        Assert.Equal(25.49m, people.Sum(p => p.GetProperty("amount").GetDecimal()));
        Assert.Contains("Egg", people[0].GetProperty("items")[0].GetProperty("title").GetString());
        Assert.All(people, p => Assert.Equal(choice, p.GetProperty("items")[0].GetProperty("choiceId").GetGuid()));
        Assert.Single((await Success(second.GetAsync("/api/food-groups"))).EnumerateArray());
        await Success(host.PostAsJsonAsync(path, new { action = "cancel", revision = 8 }));
        Assert.False((await Success(second.GetAsync(path))).TryGetProperty("address", out _));
        Assert.Empty((await Success(host.GetAsync("/api/food-groups"))).EnumerateArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Group_approvals_create_one_order_and_refund_each_original_payer(bool cancel)
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var host = f.CreateClient();
        using var friend = f.CreateClient();
        using var merchant = f.CreateClient();
        using var stranger = f.CreateClient();
        await MerchantAccount(merchant, f.Password);
        await Register(host, f.Password);
        await Register(friend, f.Password);
        await Register(stranger, f.Password);
        await FundGroupWallet(host);
        var (store, item) = await PublishedListing(merchant);
        var listing = $"/api/merchants/listings/{item.Id}";
        var edit = new MerchantListingRequest(item.Title, item.Description, item.Price, item.ImageId, true, false, Stock: 3);
        await Success(merchant.PatchAsJsonAsync(listing, edit, Json));
        const string root = "/api/food-groups";
        var start = await Success(host.PostAsJsonAsync(root, new { merchantId = store.Id, name = "Host", address = "RULE Gate 1" }));
        var path = root + "/" + start.GetProperty("id");
        Task<JsonElement> ReadGroup(HttpClient c) => Success(c.GetAsync(path));
        Task<HttpResponseMessage> Act(HttpClient c, string action, int revision, int qty = 1) =>
            c.PostAsJsonAsync(path, new { action, revision, name = "Friend", items = new[] { new OrderItemRequest(item.Id, qty) } });
        var preview = await ReadGroup(friend);
        Assert.False(preview.TryGetProperty("address", out _));
        Assert.False(preview.TryGetProperty("people", out _));
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(stranger, "approve", 0)).StatusCode);
        await Success(Act(friend, "join", 0));
        await Success(Act(host, "items", 1));
        await Success(Act(friend, "items", 2, 2));
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(friend, "lock", 3)).StatusCode);
        await Success(Act(host, "lock", 3));
        var people = (await ReadGroup(friend)).GetProperty("people");
        Assert.Equal(5.25m, people[0].GetProperty("amount").GetDecimal());
        Assert.Equal(9.75m, people[1].GetProperty("amount").GetDecimal());
        Assert.Equal(HttpStatusCode.Conflict, (await Act(host, "items", 4)).StatusCode);
        await Success(Act(host, "approve", 4));
        Assert.Equal(HttpStatusCode.Conflict, (await Act(friend, "approve", 4)).StatusCode);
        Assert.Equal(30m, await GroupBalance(host));
        await FundGroupWallet(friend);
        await Success(merchant.PatchAsJsonAsync(listing, edit with { Price = 5, OriginalStock = 3 }, Json));
        Assert.Equal(HttpStatusCode.Conflict, (await Act(friend, "approve", 4)).StatusCode);
        Assert.Equal(30m, await GroupBalance(friend));
        await Success(Act(friend, "reopen", 4));
        await Success(Act(host, "lock", 5));
        Assert.Equal(HttpStatusCode.Conflict, (await Act(host, "approve", 4)).StatusCode);
        Assert.All((await ReadGroup(host)).GetProperty("people").EnumerateArray(), p => Assert.False(p.GetProperty("approved").GetBoolean()));
        await Task.WhenAll(Success(Act(host, "approve", 6)), Success(Act(friend, "approve", 6)));
        await Success(Act(friend, "approve", 6));
        var placed = await ReadGroup(friend);
        Assert.Equal("Placed", placed.GetProperty("state").GetString());
        Assert.DoesNotContain("deliveryPin", placed.ToString());
        Assert.False((await ReadGroup(stranger)).TryGetProperty("tracking", out _));
        var order = Assert.Single(await Read<List<MerchantOrderDto>>(await host.GetAsync("/api/orders/mine")));
        Assert.Equal(order.Id, placed.GetProperty("tracking").GetProperty("id").GetGuid());
        Assert.Equal(3, Assert.Single(order.Items).Quantity);
        Assert.Equal(16.50m, order.Total);
        Assert.Equal(24.25m, await GroupBalance(host));
        Assert.Equal(19.25m, await GroupBalance(friend));
        Assert.Equal(HttpStatusCode.NotFound, (await friend.PostAsync($"/api/orders/{order.Id}/cancel", null)).StatusCode);
        if (cancel)
        {
            await Success(host.PostAsync($"/api/orders/{order.Id}/cancel", null));
            var report = await Success(merchant.GetAsync("/api/merchants/inventory"));
            Assert.Equal(3, report.GetProperty("recent")[0].GetProperty("after").GetInt32());
        }
        else
        {
            await FulfillFood(merchant, order);
            var forecast = (await Success(merchant.GetAsync("/api/merchants/inventory"))).GetProperty("forecast")[0];
            Assert.Equal(3, forecast.GetProperty("sold").GetInt32());
            Assert.Equal(1, forecast.GetProperty("nextWeek").GetInt32());
            Assert.Equal(0, forecast.GetProperty("daysLeft").GetDecimal());
            Assert.Equal(6, forecast.GetProperty("restock").GetInt32());
            using var admin = await Admin(f);
            await Success(host.PostAsJsonAsync($"/api/orders/{order.Id}/refund", new { reason = "Incorrect meal" }));
            await Success(admin.PostAsJsonAsync($"/api/admin/operations/refunds/{order.Id}", new { action = "Approved", reason = "Confirmed" }));
            Assert.Equal("Approved", (await ReadGroup(friend)).GetProperty("tracking").GetProperty("refund").GetString());
            var after = (await Success(merchant.GetAsync("/api/merchants/inventory"))).GetProperty("forecast")[0];
            Assert.Equal(0, after.GetProperty("sold").GetInt32());
            Assert.Equal(JsonValueKind.Null, after.GetProperty("daysLeft").ValueKind);
        }
        Assert.Equal(30m, await GroupBalance(host));
        Assert.Equal(30m, await GroupBalance(friend));
    }
}

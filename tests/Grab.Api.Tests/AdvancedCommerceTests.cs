using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Grab.Api.DTOs;
using Grab.Api.Models;

namespace Grab.Api.Tests;

public partial class ApiTests
{
    [Fact]
    public async Task Addons_are_priced_by_server_and_share_one_stock_balance_and_audit_history()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var buyer = f.CreateClient();
        using var merchant = f.CreateClient();
        await Register(buyer, f.Password);
        await MerchantAccount(merchant, f.Password);
        var (store, item) = await PublishedListing(merchant);
        var path = $"/api/merchants/listings/{item.Id}";
        var edit = new MerchantListingRequest(item.Title, item.Description, item.Price, item.ImageId, true, false,
            Stock: 3, LowStockThreshold: 1, AddOns: [new(Guid.Empty, "Egg", 1m),
                new(Guid.Empty, "Spicy", 0, "Heat"), new(Guid.Empty, "Mild", 0, "heat")]);
        var saved = await Read<MerchantListingDto>(await merchant.PatchAsJsonAsync(path, edit, Json));
        Assert.Equal(1, saved.LowStockThreshold);
        var egg = saved.AddOns![0].Id;
        var hot = saved.AddOns[1].Id;
        var mild = saved.AddOns[2].Id;
        var body = OrderFor(store.Id) with { Items = [new(item.Id, 1, null, [egg, hot]),
            new(item.Id, 1, null, [hot, egg]), new(item.Id, 1, null, [mild])] };
        Task<HttpResponseMessage> Quote(params OrderItemRequest[] lines) => buyer.PostAsJsonAsync("/api/orders/quote",
            new OrderQuoteRequest(store.Id, lines.ToList()), Json);
        Assert.Equal(HttpStatusCode.BadRequest, (await Quote(new OrderItemRequest(item.Id, 1, null, [mild, hot]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Quote(new OrderItemRequest(item.Id, 1, null, [egg, egg]))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Quote(new OrderItemRequest(item.Id, 1, null, [Guid.NewGuid()]))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Quote(new(item.Id, 2), new(item.Id, 2, null, [egg]))).StatusCode);
        var quote = await Read<OrderQuoteDto>(await Quote(body.Items.ToArray()));
        Assert.Equal(15.50m, quote.Subtotal);
        var placed = await Read<MerchantOrderDto>(await buyer.PostAsJsonAsync("/api/orders", body, Json));
        Assert.Equal(2, placed.Items.Count);
        var doubled = Assert.Single(placed.Items, i => i.Quantity == 2);
        Assert.Contains("Egg", doubled.Title);
        Assert.Equal(5.50m, doubled.UnitPrice);
        Assert.Equal(2, doubled.AddOns!.Count);
        await Success(merchant.PatchAsJsonAsync(path, edit with { AddOns = [], Stock = 0, OriginalStock = 0 }, Json));
        var cancelled = await Read<MerchantOrderDto>(await buyer.PostAsync($"/api/orders/{placed.Id}/cancel", null));
        Assert.Contains(cancelled.Items, i => i.Title.Contains("Egg"));
        await Success(merchant.PatchAsJsonAsync(path, edit with { AddOns = [], Stock = 8, OriginalStock = 3 }, Json));
        var report = await Success(merchant.GetAsync("/api/merchants/inventory"));
        Assert.Equal(5, report.GetProperty("restocked").GetInt32());
        Assert.Equal(new[] { "Restocked", "Released", "Reserved", "Opening" },
            report.GetProperty("recent").EnumerateArray().Select(m => m.GetProperty("reason").GetString()).ToArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await buyer.GetAsync("/api/merchants/inventory")).StatusCode);
    }

    [Fact]
    public async Task Recommendations_use_delivered_orders_and_hide_unpublished_items()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var buyer = f.CreateClient();
        using var merchant = f.CreateClient();
        await Register(buyer, f.Password);
        await MerchantAccount(merchant, f.Password);
        var (store, item) = await PublishedListing(merchant);
        var (_, other) = await PublishedListing(merchant);
        const string path = "/api/merchants/recommendations";
        Assert.False((await Success(buyer.GetAsync(path))).GetProperty("personalized").GetBoolean());
        var order = await Read<MerchantOrderDto>(await buyer.PostAsJsonAsync("/api/orders", OrderFor(store.Id, (item.Id, 1)), Json));
        await FulfillFood(merchant, order);
        var result = await Success(buyer.GetAsync(path));
        Assert.True(result.GetProperty("personalized").GetBoolean());
        Assert.Equal(item.Id, result.GetProperty("offers")[0].GetProperty("id").GetGuid());
        await Success(merchant.PatchAsJsonAsync($"/api/merchants/listings/{item.Id}",
            new MerchantListingRequest(item.Title, item.Description, item.Price, item.ImageId, false, false), Json));
        var remaining = (await Success(buyer.GetAsync(path))).GetProperty("offers");
        Assert.Equal(other.Id, Assert.Single(remaining.EnumerateArray()).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Nearby_driver_gets_a_live_offer_and_nearest_first_until_opting_out()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var driver = f.CreateClient();
        using var customer = f.CreateClient();
        using var admin = await Admin(f);
        const string negotiate = "/api/live/negotiate?negotiateVersion=1";
        Assert.Equal(HttpStatusCode.Unauthorized, (await driver.PostAsync(negotiate, null)).StatusCode);
        await Driver(f, admin, driver);
        await Register(customer, f.Password);
        await Success(customer.PostAsJsonAsync("/api/rides", Booking() with { PickupLatitude = 11.6 }));
        await Success(driver.PostAsJsonAsync("/api/driver-jobs/nearby", new { latitude = 11.56, longitude = 104.92 }));
        var session = await Success(driver.PostAsync(negotiate, null));
        var poll = "/api/live?id=" + session.GetProperty("connectionToken").GetString();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var first = await driver.GetAsync(poll, timeout.Token);
        first.EnsureSuccessStatusCode();
        var hello = new StringContent("{\"protocol\":\"json\",\"version\":1}\u001e", Encoding.UTF8, "text/plain");
        (await driver.PostAsync(poll, hello, timeout.Token)).EnsureSuccessStatusCode();
        Assert.Contains("{}", await driver.GetStringAsync(poll, timeout.Token));
        var ride = await Read<RideDto>(await customer.PostAsJsonAsync("/api/rides", Booking()));
        var message = await driver.GetStringAsync(poll, timeout.Token);
        if (!message.Contains("NearbyJob")) message += await driver.GetStringAsync(poll, timeout.Token);
        Assert.Contains("Changed", message);
        Assert.Contains("NearbyJob", message);
        Assert.Contains(ride.Id.ToString(), message);
        Assert.DoesNotContain(ride.PickupLocation, message);
        await driver.DeleteAsync(poll, timeout.Token);
        var jobs = await Success(driver.GetAsync("/api/driver-jobs"));
        Assert.Equal(ride.Id, jobs.GetProperty("rides")[0].GetProperty("id").GetGuid());
        Assert.Equal(0, jobs.GetProperty("pickupKm").GetProperty(ride.Id.ToString()).GetDouble());
        await Success(driver.PostAsync("/api/driver-jobs/nearby", null));
        Assert.Empty((await Success(driver.GetAsync("/api/driver-jobs"))).GetProperty("pickupKm").EnumerateObject());
    }
}

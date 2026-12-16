using System.Net;
using System.Net.Http.Json;
using Grab.Api.Data;
using Grab.Api.DTOs;
using Grab.Api.Models;
using Grab.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Grab.Api.Tests;

public partial class ApiTests
{
    [Fact]
    public async Task Multi_store_checkout_is_atomic_retryable_and_refundable_by_store()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var buyer = f.CreateClient();
        using var food = f.CreateClient();
        using var shop = f.CreateClient();
        await Register(buyer, f.Password);
        await MerchantAccount(food, f.Password);
        await MerchantAccount(shop, f.Password, MerchantServiceKind.GrabExpress);
        var (a, x) = await PublishedListing(food);
        var (b, y) = await PublishedListing(shop);
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GrabDbContext>();
        db.Promotions.Add(new Promotion { Name = "First purchase", Kind = "percent", Value = 50, FirstOrderOnly = true });
        foreach (var row in await db.MerchantListings.ToListAsync()) row.Stock = 2;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        await Fund(buyer, 8);
        const string path = "/api/orders/multi";
        var request = new MultiCheckoutRequest([new(a.Id, [new(x.Id, 1)]), new(b.Id, [new(y.Id, 1)])], "Street 123, House 5");
        var quotes = await Read<List<StoreQuote>>(await buyer.PostAsJsonAsync(path + "/quote", request, Json));
        Assert.Equal(2.25m, quotes[0].Discount);
        Assert.Equal(0m, quotes[1].Discount);
        Assert.Equal(9.75m, quotes.Sum(q => q.Total));
        Assert.Equal(HttpStatusCode.BadRequest, (await buyer.PostAsJsonAsync(path, request, Json)).StatusCode);
        request = request with { Stores = request.Stores.Select((s, i) => s with { ExpectedTotal = quotes[i].Total }).ToList() };
        Assert.Equal(HttpStatusCode.Conflict, (await buyer.PostAsJsonAsync(path, request, Json)).StatusCode);
        Assert.Empty(await db.MerchantOrders.ToListAsync());
        Assert.All(await db.MerchantListings.AsNoTracking().ToListAsync(), l => Assert.Equal(2, l.Stock));
        Assert.Equal(8m, (await db.Wallets.AsNoTracking().SingleAsync()).Balance);
        await Fund(buyer, 12);
        var stale = request with { Stores = [request.Stores[0], request.Stores[1] with { ExpectedTotal = 1m }] };
        Assert.Equal(HttpStatusCode.Conflict, (await buyer.PostAsJsonAsync(path, stale, Json)).StatusCode);
        buyer.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var orders = await Read<List<MerchantOrderDto>>(await buyer.PostAsJsonAsync(path, request, Json));
        var replay = await Read<List<MerchantOrderDto>>(await buyer.PostAsJsonAsync(path, request, Json));
        Assert.Equal(orders.Select(o => o.Id), replay.Select(o => o.Id));
        var debit = await db.WalletEntries.SingleAsync(e => e.Kind == "payment");
        Assert.Equal(-9.75m, debit.Amount);
        Assert.Equal(2, orders.Count);
        Assert.All(orders, o => Assert.Equal(debit.Reference, o.CheckoutId));
        var cancelled = await Read<MerchantOrderDto>(await buyer.PostAsync($"/api/orders/{orders[0].Id}/cancel", null));
        Assert.Equal(debit.Reference, cancelled.CheckoutId);
        Assert.Equal(14m, (await db.Wallets.AsNoTracking().SingleAsync()).Balance);
        Assert.Equal(2, (await db.MerchantListings.SingleAsync(l => l.Id == x.Id)).Stock);
        Assert.Equal(1, (await db.MerchantListings.SingleAsync(l => l.Id == y.Id)).Stock);
        Assert.Equal(MerchantOrderStatus.Pending, (await db.MerchantOrders.SingleAsync(o => o.Id == orders[1].Id)).Status);
    }

    [Fact]
    public async Task Batch_claim_preserves_privacy_and_occupies_driver_until_last_handoff()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var driver = f.CreateClient();
        using var buyer = f.CreateClient();
        using var seller = f.CreateClient();
        using var admin = await Admin(f);
        await Driver(f, admin, driver);
        await Register(buyer, f.Password);
        await MerchantAccount(seller, f.Password);
        var (store, item) = await PublishedListing(seller);
        await Success(seller.PostAsJsonAsync("/api/merchants/availability",
            new { pickupLatitude = 11.563, pickupLongitude = 104.921, courierVehicle = "Motorcycle" }));
        const string path = "/api/driver-jobs";
        async Task<MerchantOrderDto> ReadyOrder(double lat)
        {
            var body = OrderFor(store.Id, (item.Id, 1)) with { DeliveryAddress = "Home 56, Street 38", DeliveryLatitude = lat, DeliveryLongitude = 104.921 };
            var order = await Read<MerchantOrderDto>(await buyer.PostAsJsonAsync("/api/orders", body, Json));
            await Success(seller.PostAsJsonAsync($"/api/merchants/orders/{order.Id}/status", new { status = "Accepted" }));
            await Success(seller.PostAsync($"/api/merchants/orders/{order.Id}/ready", null));
            await Success(seller.PostAsync($"{path}/{order.Id}/request", null));
            return order;
        }
        var first = await ReadyOrder(11.58);
        var second = await ReadyOrder(11.585);
        var far = await ReadyOrder(11.64);
        await Success(buyer.PostAsJsonAsync("/api/rides", Booking()));
        Assert.Equal(HttpStatusCode.Forbidden, (await buyer.GetAsync(path + "/demand")).StatusCode);
        var demand = await Success(admin.GetAsync(path + "/demand"));
        Assert.Equal(3, demand.GetProperty("cells").EnumerateArray().Sum(c => c.GetProperty("food").GetInt32()));
        Assert.Equal(1, demand.GetProperty("cells").EnumerateArray().Sum(c => c.GetProperty("rides").GetInt32()));
        Assert.DoesNotContain(first.Id.ToString(), demand.GetRawText());
        var feed = await Success(driver.GetAsync(path));
        var batch = Assert.Single(feed.GetProperty("batches").EnumerateArray());
        Assert.Equal(first.Id, batch.GetProperty("firstId").GetGuid());
        Assert.DoesNotContain(first.DeliveryAddress, feed.GetRawText());
        Assert.Equal(HttpStatusCode.Conflict, (await driver.PostAsJsonAsync(path + "/batch",
            new { firstId = first.Id, secondId = far.Id })).StatusCode);
        await Success(driver.PostAsJsonAsync(path + "/batch", batch));
        Assert.Equal(HttpStatusCode.Conflict, (await driver.PostAsJsonAsync(path + "/batch", batch)).StatusCode);
        var assigned = await Success(driver.GetAsync(path));
        Assert.Equal(2, assigned.GetProperty("food").GetArrayLength());
        foreach (var o in new[] { first, second }) await Success(driver.PostAsync($"{path}/{o.Id}/pickup", null));
        await Success(driver.PostAsJsonAsync($"{path}/{first.Id}/deliver", new { first.DeliveryPin }));
        Assert.False((await Success(driver.GetAsync(path))).GetProperty("isAvailable").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await driver.PostAsync($"{path}/{far.Id}/claim", null)).StatusCode);
        await Success(driver.PostAsJsonAsync($"{path}/{second.Id}/deliver", new { second.DeliveryPin }));
        Assert.True((await Success(driver.GetAsync(path))).GetProperty("isAvailable").GetBoolean());

        var nearby = await ReadyOrder(11.642);
        await Success(driver.PostAsJsonAsync(path + "/batch", new { firstId = far.Id, secondId = nearby.Id }));
        await Success(driver.PostAsJsonAsync($"{path}/{far.Id}/issue", new { reason = "One bag damaged" }));
        Assert.False((await Success(driver.GetAsync(path))).GetProperty("isAvailable").GetBoolean());
        await Success(seller.PostAsJsonAsync($"{path}/{nearby.Id}/issue", new { reason = "Second bag reassigned" }));
        Assert.True((await Success(driver.GetAsync(path))).GetProperty("isAvailable").GetBoolean());
    }

    [Fact]
    public async Task Dispatch_accounts_for_workload_and_pickup_time()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var admin = await Admin(f);
        using var first = f.CreateClient();
        using var second = f.CreateClient();
        var a = await Driver(f, admin, first);
        var b = await Driver(f, admin, second);
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GrabDbContext>();
        var matching = scope.ServiceProvider.GetRequiredService<DriverMatching>();
        await Success(first.PostAsJsonAsync("/api/driver-jobs/nearby", new { latitude = 11.561, longitude = 104.92 }));
        await Success(second.PostAsJsonAsync("/api/driver-jobs/nearby", new { latitude = 11.565, longitude = 104.92 }));
        Task<Guid?> Suggest(DateTimeOffset? ready = null) => matching.Recommend(db, 11.56, 104.92, null, ready);
        Assert.Equal(a.User.Id, await Suggest());
        Assert.Equal(b.User.Id, await Suggest(DateTimeOffset.UtcNow.AddMinutes(8)));
        Assert.Null(await matching.Recommend(db, 11.56, 104.92, RideVehicleType.Classic, null));
        using var customer = f.CreateClient();
        await Register(customer, f.Password);
        var ride = await Success(customer.PostAsJsonAsync("/api/rides", Booking()));
        var id = ride.GetProperty("id").GetGuid();
        foreach (var status in new[] { "Accepted", "InProgress", "Completed" })
            await Success(first.PatchAsJsonAsync($"/api/rides/{id}/status", new { status }));
        Assert.Equal(b.User.Id, await Suggest());
    }
}

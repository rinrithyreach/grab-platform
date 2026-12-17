using System.Net;
using System.Net.Http.Json;
using Grab.Api.Data;
using Grab.Api.DTOs;
using Grab.Api.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Grab.Api.Tests;

public partial class ApiTests
{
    private sealed class DemoRouter : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Contains("104.910000,11.550000;104.920000,11.560000", request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { routes = new[] { new { distance = 2400, duration = 480 } } })
            });
        }
    }

    [Fact]
    public async Task Plus_road_distance_prices_every_booking_in_a_recurring_series()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        await using var host = f.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddHttpClient("road").ConfigurePrimaryHttpMessageHandler(() => new DemoRouter())));
        using var buyer = host.CreateClient();
        await Register(buyer, f.Password);
        var date = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).Date.AddDays(2);
        var request = new
        {
            stops = new[] { new { name = "School", lat = 11.55, lng = 104.91 }, new { name = "Market", lat = 11.56, lng = 104.92 } },
            start = new DateTimeOffset(date.AddHours(8), TimeSpan.FromHours(7)), road = true, count = 3, weekly = true,
            vehicle = "Classic", confirm = 0m
        };
        var quote = await Success(buyer.PostAsJsonAsync("/api/plus/estimate", request));
        Assert.True(quote.GetProperty("road").GetBoolean());
        Assert.Equal(115, quote.GetProperty("percent").GetInt32());
        Assert.Equal(8, quote.GetProperty("minutes").GetInt32());
        Assert.Equal(4.65m, quote.GetProperty("fare").GetDecimal());
        Assert.Equal(HttpStatusCode.Conflict, (await buyer.PostAsJsonAsync("/api/plus/trips", request)).StatusCode);
        await Success(buyer.PostAsJsonAsync("/api/plus/trips", request with { confirm = 4.65m }));
        var trips = await Success(buyer.GetAsync("/api/plus/trips"));
        var times = trips.EnumerateArray().Select(t => t.GetProperty("scheduledFor").GetDateTimeOffset()).Order().ToArray();
        Assert.Equal(new[] { request.start, request.start.AddDays(7), request.start.AddDays(14) }, times);
        Assert.All(trips.EnumerateArray(), trip => Assert.Equal(4.65m, trip.GetProperty("fare").GetDecimal()));
    }

    [Fact]
    public async Task Plus_wallet_transfers_gifts_and_pass_are_scoped_and_retryable()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var a = f.CreateClient();
        using var b = f.CreateClient();
        await Register(a, f.Password);
        var target = (await Register(b, f.Password)).User.Id;
        await Fund(a, 25);
        a.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var pay = new { target, action = "transfer", amount = 5 };
        await Success(a.PostAsJsonAsync("/api/plus/pay", pay));
        await Success(a.PostAsJsonAsync("/api/plus/pay", pay));
        a.DefaultRequestHeaders.Remove("Idempotency-Key");
        Assert.Equal(5m, (await Success(b.GetAsync("/api/plus/benefits"))).GetProperty("balance").GetDecimal());
        var gift = await Success(a.PostAsJsonAsync("/api/plus/pay", pay with { action = "gift" }));
        var redeem = new { target = gift.GetProperty("reference").GetGuid(), action = "redeem" };
        Assert.Equal(HttpStatusCode.Conflict, (await a.PostAsJsonAsync("/api/plus/pay", redeem)).StatusCode);
        await Success(b.PostAsJsonAsync("/api/plus/pay", redeem));
        Assert.Equal(HttpStatusCode.Conflict, (await b.PostAsJsonAsync("/api/plus/pay", redeem)).StatusCode);
        await Success(a.PostAsJsonAsync("/api/plus/pay", new { action = "unlimited" }));
        Assert.Equal(10.01m, (await Success(a.GetAsync("/api/wallet"))).GetProperty("balance").GetDecimal());
        using var merchant = f.CreateClient();
        await MerchantAccount(merchant, f.Password);
        var (m, l) = await PublishedListing(merchant, 10);
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GrabDbContext>();
        db.Promotions.AddRange(new Promotion { Name = "Shipping", Code = "SHIP", Kind = "freeDelivery" },
            new Promotion { Name = "Voucher", Code = "SAVE", Kind = "amount", Value = 1.20m });
        await db.SaveChangesAsync();
        var smart = await Success(a.PostAsJsonAsync("/api/orders/quote", OrderFor(m.Id, (l.Id, 1)) with { BestCode = true }, Json));
        Assert.Equal("SAVE", smart.GetProperty("promoCode").GetString());
        Assert.Equal(8.36m, smart.GetProperty("total").GetDecimal());
        var quote = await Success(a.PostAsJsonAsync("/api/orders/quote", OrderFor(m.Id, (l.Id, 1)), Json));
        Assert.Equal(9.50m, quote.GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task Plus_kitchen_orders_reserve_and_restore_ingredients_and_charge_partial_refunds()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var a = f.CreateClient();
        using var merchant = f.CreateClient();
        using var admin = await Admin(f);
        await Register(a, f.Password);
        await Fund(a, 40);
        await MerchantAccount(merchant, f.Password);
        var (m, l) = await PublishedListing(merchant);
        const string kitchen = "/api/plus/kitchen";
        await Success(merchant.PostAsJsonAsync(kitchen, new { action = "capacity", units = 5 }));
        await Success(merchant.PostAsJsonAsync(kitchen, new { action = "branch", name = "West", detail = "Street 123" }));
        await Success(merchant.PostAsJsonAsync(kitchen, new { action = "ingredient", name = "Eggs", detail = "Local farm", units = 3, threshold = 2, batch = 6, cost = .2m }));
        var dashboard = await Success(merchant.GetAsync(kitchen));
        var id = dashboard.GetProperty("ingredients")[0].GetProperty("id").GetGuid();
        var branch = dashboard.GetProperty("branches")[0].GetProperty("id").GetGuid();
        await Success(merchant.PostAsJsonAsync(kitchen, new { action = "recipe", listingId = l.Id, id, units = 1 }));
        var order = OrderFor(m.Id, (l.Id, 1)) with { PaymentMethod = OrderPaymentMethod.Wallet };
        var pickup = await Read<MerchantOrderDto>(await a.PostAsJsonAsync("/api/orders", order with { Collect = true, BranchId = branch }, Json));
        Assert.Equal(0, pickup.DeliveryFee);
        Assert.Single((await Success(merchant.GetAsync(kitchen))).GetProperty("supplies").EnumerateArray());
        await Success(a.PostAsync($"/api/orders/{pickup.Id}/cancel", null));
        Assert.Equal(3, (await Success(merchant.GetAsync(kitchen))).GetProperty("ingredients")[0].GetProperty("stock").GetInt32());
        await Success(a.PostAsJsonAsync("/api/plus/events", new { listingId = l.Id, added = true }));
        var placed = await Read<MerchantOrderDto>(await a.PostAsJsonAsync("/api/orders", order, Json));
        await FulfillFood(merchant, placed);
        await Success(a.PostAsJsonAsync($"/api/orders/{placed.Id}/refund", new { placed.Items[0].LineId, reason = "Missing dish" }));
        await Success(admin.PostAsJsonAsync($"/api/admin/operations/refunds/{placed.Id}", new { action = "Approved", reason = "Verified" }));
        Assert.Equal(38.50m, (await Success(a.GetAsync("/api/wallet"))).GetProperty("balance").GetDecimal());
        Assert.Equal(-.20m, (await Success(merchant.GetAsync(kitchen))).GetProperty("profit").GetDecimal());
        Assert.Equal(1, (await Success(admin.GetAsync("/api/plus/insights"))).GetProperty("converted").GetInt32());
        var meals = await Success(a.PostAsJsonAsync("/api/plus/meals", new { order = order with { ScheduledFor = DateTimeOffset.UtcNow.AddDays(1), ExpectedTotal = 6 }, count = 2, weekly = true }, Json));
        Assert.Equal(2, meals.GetArrayLength());
        Assert.Equal(meals[0].GetProperty("planId").GetGuid(), meals[1].GetProperty("planId").GetGuid());
    }

    [Fact]
    public async Task Plus_pin_and_sharing_never_disclose_customer_credentials()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var a = f.CreateClient();
        using var b = f.CreateClient();
        using var driver = f.CreateClient();
        using var admin = await Admin(f);
        using var guest = f.CreateClient();
        await Register(a, f.Password);
        await Register(b, f.Password);
        await Driver(f, admin, driver);
        var stops = new[] { new { name = "School", lat = 11.55, lng = 104.91 }, new { name = "Market", lat = 11.56, lng = 104.92 } };
        var request = new { stops = new[] { stops[0], new { name = "Palace", lat = 11.57, lng = 104.94 }, stops[1] }, vehicle = "Motorcycle", count = 1, pool = false, confirm = 0m };
        var price = await Success(a.PostAsJsonAsync("/api/plus/estimate", request));
        await Success(a.PostAsJsonAsync("/api/plus/trips", request with { confirm = price.GetProperty("fare").GetDecimal() }));
        var id = (await Success(a.GetAsync("/api/plus/trips")))[0].GetProperty("id").GetGuid();
        var path = $"/api/rides/{id}/status";
        var accepted = await Success(driver.PatchAsJsonAsync(path, new { status = "Accepted" }));
        Assert.False(accepted.TryGetProperty("pin", out _));
        Assert.True(accepted.GetProperty("needsPin").GetBoolean());
        var pin = (await Success(a.GetAsync("/api/plus/trips")))[0].GetProperty("pin").GetString();
        var share = await Success(a.PostAsync($"/api/plus/share/ride/{id}", null));
        var tracked = await Success(guest.PostAsJsonAsync("/api/plus/track", share));
        Assert.False(tracked.TryGetProperty("pin", out _));
        Assert.Equal(HttpStatusCode.Conflict, (await driver.PatchAsJsonAsync(path, new { status = "InProgress" })).StatusCode);
        await Success(driver.PatchAsJsonAsync(path, new { status = "InProgress", pin }));
        Assert.Equal(HttpStatusCode.Conflict, (await driver.PatchAsJsonAsync(path, new { status = "Completed" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await b.PostAsJsonAsync($"/api/rides/{id}/arrive", request.stops[1])).StatusCode);
        await Success(driver.PostAsJsonAsync($"/api/rides/{id}/arrive", request.stops[1]));
        await Success(driver.PatchAsJsonAsync(path, new { status = "Completed" }));
        Assert.Equal(HttpStatusCode.NotFound, (await guest.PostAsJsonAsync("/api/plus/track", share)).StatusCode);
        var pool = request with { stops = stops, vehicle = "Classic", pool = true };
        foreach (var customer in new[] { a, b })
        {
            var q = await Success(customer.PostAsJsonAsync("/api/plus/estimate", pool));
            await Success(customer.PostAsJsonAsync("/api/plus/trips", pool with { confirm = q.GetProperty("fare").GetDecimal() }));
        }
        var match = (await Success(b.GetAsync("/api/plus/trips")))[0];
        Assert.True(match.GetProperty("matched").GetBoolean());
        var parcel = await Read<ParcelDeliveryDto>(await a.PostAsJsonAsync("/api/deliveries", Parcel(), Json));
        var key = (await Success(a.PostAsync($"/api/plus/share/parcel/{parcel.Stops[0].Id}", null))).GetProperty("key").GetGuid();
        await Success(guest.PostAsJsonAsync("/api/plus/window", new { key, start = DateTimeOffset.UtcNow.AddHours(1), end = DateTimeOffset.UtcNow.AddHours(2) }));
        var info = await Success(guest.PostAsJsonAsync("/api/plus/track", new { key }));
        Assert.False(info.TryGetProperty("recipientPhone", out _));
        Assert.NotNull(info.GetProperty("windowStart").GetString());
        await Success(a.PostAsync($"/api/plus/share/parcel/{parcel.Stops[0].Id}?revoke=true", null));
        Assert.Equal(HttpStatusCode.NotFound, (await guest.PostAsJsonAsync("/api/plus/track", new { key })).StatusCode);
    }

    [Fact]
    public async Task Plus_scan_and_insurance_compensation_are_scoped_and_single_use()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var customer = f.CreateClient();
        using var courier = f.CreateClient();
        using var admin = await Admin(f);
        await Register(customer, f.Password);
        await MerchantAccount(courier, f.Password, MerchantServiceKind.GrabExpress);
        var p = await Read<ParcelDeliveryDto>(await customer.PostAsJsonAsync("/api/deliveries", Parcel() with { RequireDeliveryPin = true }, Json));
        var stop = p.Stops.Single();
        var url = "/api/deliveries/" + p.Id;
        var scan = "/api/plus/scan/" + stop.Id;
        Assert.Equal(HttpStatusCode.NotFound, (await courier.PostAsync(scan, null)).StatusCode);
        await Success(courier.PostAsync(url + "/accept", null));
        await Success(courier.PostAsync(scan, null));
        await Success(courier.PatchAsJsonAsync(url + "/status", new { status = "PickedUp" }));
        await Success(courier.PatchAsJsonAsync(url + "/status", new { status = "InTransit" }));
        await Success(courier.PostAsync(scan, null));
        var finish = url + "/stops/" + stop.Id + "/status";
        Assert.Equal(HttpStatusCode.Conflict, (await courier.PatchAsJsonAsync(finish, new { status = "Delivered" })).StatusCode);
        await Success(courier.PatchAsJsonAsync(finish, new { status = "Delivered", stop.DeliveryPin }));
        var claim = "/api/plus/claims/" + stop.Id;
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("Box was damaged"), "reason");
        form.Add(new StringContent("10"), "amount");
        form.Add(new ByteArrayContent([255, 216, 255, 224, 255, 217]), "photo", "evidence.jpg");
        await Success(customer.PostAsync(claim, form));
        Assert.Equal(HttpStatusCode.Forbidden, (await courier.GetAsync(claim)).StatusCode);
        await Success(admin.GetAsync(claim));
        var decision = new { action = "Approved", reason = "Reviewed photo" };
        await Success(admin.PostAsJsonAsync(claim + "/decision", decision));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(claim + "/decision", decision)).StatusCode);
        Assert.Equal(10m, (await Success(customer.GetAsync("/api/wallet"))).GetProperty("balance").GetDecimal());
    }

    [Fact]
    public async Task Plus_restaurant_pickup_uses_a_pin_instead_of_driver_dispatch()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var buyer = f.CreateClient();
        using var shop = f.CreateClient();
        await Register(buyer, f.Password);
        await MerchantAccount(shop, f.Password);
        var (m, l) = await PublishedListing(shop);
        await Success(shop.PostAsJsonAsync("/api/plus/kitchen", new { action = "capacity", units = 1 }));
        var order = OrderFor(m.Id, (l.Id, 1)) with { Collect = true };
        var placed = await Read<MerchantOrderDto>(await buyer.PostAsJsonAsync("/api/orders", order, Json));
        var path = $"/api/merchants/orders/{placed.Id}";
        await Success(shop.PostAsJsonAsync(path + "/status", new { status = "Accepted" }));
        Assert.Equal(HttpStatusCode.Conflict, (await shop.PostAsync($"/api/driver-jobs/{placed.Id}/request", null)).StatusCode);
        await Success(shop.PostAsync(path + "/ready", null));
        Assert.Equal(HttpStatusCode.Conflict, (await shop.PostAsJsonAsync(path + "/status", new { status = "Delivered" })).StatusCode);
        await Success(shop.PostAsJsonAsync(path + "/status", new { status = "Delivered", placed.DeliveryPin }));
        var scheduled = order with { ScheduledFor = DateTimeOffset.UtcNow.AddDays(1) };
        await Success(buyer.PostAsJsonAsync("/api/orders", scheduled, Json));
        Assert.Equal(HttpStatusCode.Conflict, (await buyer.PostAsJsonAsync("/api/orders", scheduled, Json)).StatusCode);
    }
}

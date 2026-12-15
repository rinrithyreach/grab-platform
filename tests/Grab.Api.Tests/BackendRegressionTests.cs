using System.Net;
using System.Net.Http.Json;
using Grab.Api.Data;
using Grab.Api.DTOs;
using Grab.Api.Models;
using Grab.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Grab.Api.Tests;

public partial class ApiTests
{
    private sealed class PaymentQueueStub : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests++;
            // Only payment 26 has settled. Earlier payments remain unverifiable.
            if (Requests != 26)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                Content = JsonContent.Create(new { responseCode = 0, data = new {
                    hash = "verified-transfer", toAccountId = "test@bank", amount = 5, currency = "USD" } })
            });
        }
    }

    [Fact]
    public async Task Regression_pending_payment_failures_do_not_starve_later_payments()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var customer = f.CreateClient();
        var buyer = await Register(customer, f.Password);
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GrabDbContext>();
        var now = DateTimeOffset.UtcNow;
        var payments = Enumerable.Range(0, 26).Select(i => new WalletTopUp
        {
            UserId = buyer.User.Id, CreatedAt = now, ExpiresAt = now.AddMinutes(5), Demo = false,
            Amount = 5, PaidAmount = 5, Currency = PaymentCurrency.USD, Qr = $"fixture-{i}"
        }).ToList();
        db.WalletTopUps.AddRange(payments);
        await db.SaveChangesAsync();
        var last = await db.WalletTopUps.OrderByDescending(t => t.Id).Select(t => t.Id).FirstAsync();
        db.ChangeTracker.Clear();

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Bakong:Mode"] = "Live", ["Bakong:Account"] = "test@bank", ["Bakong:Token"] = "test-only"
        }).Build();
        var handler = new PaymentQueueStub();
        using var http = new HttpClient(handler);
        var wallet = new WalletService(db, new BakongClient(http, config, new TestEnvironment()));
        var checks = new PendingPaymentChecks();
        await checks.CheckBatch(db, wallet, default);
        Assert.Equal(25, handler.Requests);
        Assert.Empty(await db.WalletEntries.ToListAsync());
        await checks.CheckBatch(db, wallet, default);
        Assert.Equal(26, handler.Requests);
        Assert.Equal(last, (await db.WalletEntries.SingleAsync()).Reference);
        Assert.Equal(5m, (await db.Wallets.SingleAsync()).Balance);
        Assert.Equal(25, await db.WalletTopUps.CountAsync(t => t.Status == "pending"));
        // A full batch of unresolved items also wraps correctly.
        await checks.CheckBatch(db, wallet, default);
        await checks.CheckBatch(db, wallet, default);
        Assert.Equal(76, handler.Requests);
        Assert.Equal(1, await db.WalletEntries.CountAsync());
    }

    [Fact]
    public async Task Regression_cash_collection_follows_the_active_stop_and_cannot_repeat()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var customer = f.CreateClient();
        using var courier = f.CreateClient();
        await Register(customer, f.Password);
        await MerchantAccount(courier, f.Password, MerchantServiceKind.GrabExpress);
        var first = Assert.Single(Parcel().Stops!) with { CodAmount = 10 };
        var second = first with { Address = "Olympic Market, Phnom Penh", Latitude = 11.55, CodAmount = 15 };
        var booked = await Read<ParcelDeliveryDto>(await customer.PostAsJsonAsync("/api/deliveries", Parcel(first, second), Json));
        var path = $"/api/deliveries/{booked.Id}";
        string Stop(int index) => $"{path}/stops/{booked.Stops[index].Id}";
        Task<HttpResponseMessage> Collect(int index) => courier.PostAsync(Stop(index) + "/cod/collected", null);
        await Success(courier.PostAsync(path + "/accept", null));
        await Success(courier.PatchAsJsonAsync(path + "/status", new { status = "PickedUp" }));
        Assert.Equal(HttpStatusCode.Conflict, (await Collect(1)).StatusCode);
        (await Collect(0)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await Collect(0)).StatusCode);
        await Success(courier.PatchAsJsonAsync(Stop(0) + "/status", new { status = "Delivered" }));
        (await Collect(1)).EnsureSuccessStatusCode();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Regression_variant_titles_fit_receipts_after_every_listing_edit(bool adminEdit)
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var merchant = f.CreateClient();
        using var customer = f.CreateClient();
        using var admin = await Admin(f);
        await MerchantAccount(merchant, f.Password);
        await Register(customer, f.Password);
        var (store, item) = await PublishedListing(merchant);
        var path = $"/api/merchants/listings/{item.Id}";
        var edit = new MerchantListingRequest(item.Title, item.Description, item.Price, item.ImageId, true, false,
            Choices: [new(null, "Large", 5m, 2)]);
        var saved = await Read<MerchantListingDto>(await merchant.PatchAsJsonAsync(path, edit, Json));
        var variant = Assert.Single(saved.Choices!);
        var tooLong = new string('x', 113);
        var response = adminEdit
            ? await admin.PatchAsJsonAsync($"/api/admin/listings/{item.Id}",
                new AdminListingRequest(tooLong, item.Description, item.Price, true, false, "Change title"), Json)
            : await merchant.PatchAsJsonAsync(path, edit with { Title = tooLong, Choices = null }, Json);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var exact = new string('x', 112);
        (await merchant.PatchAsJsonAsync(path, edit with { Title = exact, Choices = null }, Json)).EnsureSuccessStatusCode();
        var request = OrderFor(store.Id, (item.Id, 1)) with { Items = [new(item.Id, 1, variant.Id)] };
        var placed = await Read<MerchantOrderDto>(await customer.PostAsJsonAsync("/api/orders", request, Json));
        Assert.Equal(exact + " · Large", Assert.Single(placed.Items).Title);
    }

    [Fact]
    public async Task Regression_restaurant_with_accepted_food_cannot_be_suspended_before_handoff()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var merchant = f.CreateClient();
        using var customer = f.CreateClient();
        using var admin = await Admin(f);
        var owner = await MerchantAccount(merchant, f.Password);
        await Register(customer, f.Password);
        var (store, item) = await PublishedListing(merchant);
        var order = await Read<MerchantOrderDto>(await customer.PostAsJsonAsync("/api/orders", OrderFor(store.Id, (item.Id, 1)), Json));
        var status = $"/api/merchants/orders/{order.Id}/status";
        await Success(merchant.PostAsJsonAsync(status, new { status = "Accepted" }));
        Task<HttpResponseMessage> Suspend() => admin.PatchAsJsonAsync($"/api/admin/users/{owner.User.Id}",
            new AdminUserRequest("Restaurant owner", Role.Merchant, false, "Temporary closure"), Json);
        Assert.Equal(HttpStatusCode.Conflict, (await Suspend()).StatusCode);
        await Success(merchant.PostAsJsonAsync(status, new { status = "Rejected" }));
        (await Suspend()).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Regression_busy_driver_has_only_the_assigned_ride_in_both_feeds()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var customer = f.CreateClient();
        using var admin = await Admin(f);
        using var driver = f.CreateClient();
        await Register(customer, f.Password);
        await Driver(f, admin, driver);
        var ride = await Read<RideDto>(await customer.PostAsJsonAsync("/api/rides", Booking()));
        await Success(customer.PostAsJsonAsync("/api/rides", Booking()));
        await Success(driver.PatchAsJsonAsync($"/api/rides/{ride.Id}/status", new { status = "Accepted" }));
        Assert.Equal(ride.Id, Assert.Single(await Read<RideDto[]>(await driver.GetAsync("/api/rides"))).Id);
        Assert.Equal(1, (await Success(driver.GetAsync("/api/driver-jobs"))).GetProperty("rides").GetArrayLength());
        await Success(driver.PatchAsJsonAsync($"/api/rides/{ride.Id}/status", new { status = "Cancelled" }));
        Assert.Equal(2, (await Read<RideDto[]>(await driver.GetAsync("/api/rides"))).Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Regression_simultaneous_checkouts_receive_only_one_first_order_discount(bool withRequestIds)
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var customer = f.CreateClient();
        using var merchant = f.CreateClient();
        using var admin = await Admin(f);
        await Register(customer, f.Password);
        await MerchantAccount(merchant, f.Password);
        var (store, item) = await PublishedListing(merchant);
        await Success(admin.PostAsJsonAsync("/api/admin/promotions", Promo(null, store.Id.ToString()) with { FirstOrderOnly = true }));
        var request = OrderFor(store.Id, (item.Id, 1));
        var orders = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, "/api/orders")
            {
                Content = JsonContent.Create(request, options: Json)
            };
            if (withRequestIds) message.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            using var response = await customer.SendAsync(message);
            return await Read<MerchantOrderDto>(response.EnsureSuccessStatusCode());
        }));
        Assert.Single(orders, o => o.Discount > 0);
    }
}

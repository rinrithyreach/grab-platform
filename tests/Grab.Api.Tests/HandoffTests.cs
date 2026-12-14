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
    public async Task Food_point_is_required_for_distance_pricing_and_rechecked_at_payment()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var seller = f.CreateClient();
        using var buyer = f.CreateClient();
        await Register(buyer, f.Password);
        await MerchantAccount(seller, f.Password);
        var (store, item) = await PublishedListing(seller);
        await Success(seller.PostAsJsonAsync("/api/merchants/availability",
            new { pickupLatitude = 11.56, pickupLongitude = 104.92, courierVehicle = "Motorcycle" }));
        var request = OrderFor(store.Id, (item.Id, 1));
        Assert.Equal(HttpStatusCode.BadRequest, (await buyer.PostAsJsonAsync("/api/orders", request, Json)).StatusCode);
        var body = new OrderQuoteRequest(store.Id, request.Items, DeliveryLatitude: 11.57, DeliveryLongitude: 104.92);
        var quote = await Read<OrderQuoteDto>(await buyer.PostAsJsonAsync("/api/orders/quote", body, Json));
        Assert.Equal(1.112, quote.DistanceKm);
        Assert.Equal(1.33m, quote.DeliveryFee);
        Assert.Equal(25, quote.EtaMinutes);
        Assert.Equal(HttpStatusCode.BadRequest, (await buyer.PostAsJsonAsync("/api/orders/quote",
            body with { DeliveryLatitude = 100 }, Json)).StatusCode);
        var checkout = request with { DeliveryLatitude = 11.57, DeliveryLongitude = 104.92, ExpectedTotal = quote.Total };
        Assert.Equal(HttpStatusCode.Conflict, (await buyer.PostAsJsonAsync("/api/orders",
            checkout with { DeliveryLatitude = 11.62 }, Json)).StatusCode);
        var placed = await Read<MerchantOrderDto>(await buyer.PostAsJsonAsync("/api/orders", checkout, Json));
        Assert.Equal(quote.Total, placed.Total);
        Assert.Equal(quote.DistanceKm, placed.DistanceKm);
        var path = $"/api/merchants/orders/{placed.Id}";
        var accepted = await Read<MerchantOrderDto>(await seller.PostAsJsonAsync(path + "/status",
            new { status = "Accepted", preparationMinutes = 35 }));
        Assert.Null(accepted.DeliveryPin);
        Assert.Null(accepted.ReadyAt);
        Assert.Equal(TimeSpan.FromMinutes(5), accepted.EstimatedDeliveryAt - accepted.EstimatedReadyAt);
        Assert.True(accepted.EstimatedReadyAt > DateTimeOffset.UtcNow.AddMinutes(34));
        await Success(seller.PostAsync(path + "/ready", null));
        Assert.NotNull(Assert.Single(await Read<List<MerchantOrderDto>>(await buyer.GetAsync("/api/orders/mine"))).ReadyAt);
    }

    [Fact]
    public async Task Unanswered_food_releases_wallet_points_and_stock_once_and_preserves_future_bookings()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var seller = f.CreateClient();
        using var buyer = f.CreateClient();
        var user = await Register(buyer, f.Password);
        await MerchantAccount(seller, f.Password);
        var (store, item) = await PublishedListing(seller);
        await Fund(buyer, 20);
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GrabDbContext>();
        var wallet = scope.ServiceProvider.GetRequiredService<WalletService>();
        db.Members.Add(new LoyaltyMember { UserId = user.User.Id, Points = 100 });
        (await db.MerchantListings.SingleAsync()).Stock = 4;
        await db.SaveChangesAsync();
        var request = OrderFor(store.Id, (item.Id, 1));
        var placed = await Read<MerchantOrderDto>(await buyer.PostAsJsonAsync("/api/orders",
            request with { PaymentMethod = OrderPaymentMethod.Wallet, UsePoints = true }, Json));
        var scheduled = await Read<MerchantOrderDto>(await buyer.PostAsJsonAsync("/api/orders",
            request with { ScheduledFor = DateTimeOffset.UtcNow.AddDays(1) }, Json));
        db.ChangeTracker.Clear();
        Assert.Equal(15m, (await db.Wallets.SingleAsync()).Balance);
        Assert.Equal(0, (await db.Members.SingleAsync()).Points);
        Assert.Equal(2, (await db.MerchantListings.SingleAsync()).Stock);
        foreach (var row in await db.MerchantOrders.ToListAsync()) row.CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-16);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.Equal(HttpStatusCode.Conflict, (await seller.PostAsJsonAsync($"/api/merchants/orders/{placed.Id}/status",
            new { status = "Accepted" })).StatusCode);
        await BookingWorker.Sweep(db, wallet, default);
        await BookingWorker.Sweep(db, wallet, default);
        db.ChangeTracker.Clear();
        var expired = await db.MerchantOrders.SingleAsync(o => o.Id == placed.Id);
        Assert.True(expired.Expired);
        Assert.Equal(MerchantOrderStatus.Cancelled, expired.Status);
        Assert.Null(expired.DeliveryPin);
        Assert.Equal(MerchantOrderStatus.Pending, (await db.MerchantOrders.SingleAsync(o => o.Id == scheduled.Id)).Status);
        Assert.Equal(20m, (await db.Wallets.SingleAsync()).Balance);
        Assert.Equal(1, await db.WalletEntries.CountAsync(x => x.Kind == "refund"));
        Assert.Equal(100, (await db.Members.SingleAsync()).Points);
        Assert.Equal(3, (await db.MerchantListings.SingleAsync()).Stock);
    }

    [Fact]
    public async Task Scheduled_ride_dispatch_opens_near_pickup_and_expiry_is_relative_to_pickup()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var customer = f.CreateClient();
        using var merchant = f.CreateClient();
        using var driver = f.CreateClient();
        using var admin = await Admin(f);
        await Register(customer, f.Password);
        await MerchantAccount(merchant, f.Password, MerchantServiceKind.GrabRide);
        await Driver(f, admin, driver);
        var now = DateTimeOffset.UtcNow;
        foreach (var when in new[] { now.AddMinutes(10), now.AddDays(8) })
            Assert.Equal(HttpStatusCode.BadRequest, (await customer.PostAsJsonAsync("/api/rides", Booking() with { ScheduledFor = when })).StatusCode);
        var request = Booking() with { ScheduledFor = now.AddHours(2) };
        var ride = await Read<RideDto>(await customer.PostAsJsonAsync("/api/rides", request));
        Assert.Equal(request.ScheduledFor, ride.ScheduledFor);
        var path = $"/api/rides/{ride.Id}/status";
        var offer = $"/api/merchants/ride-requests/{ride.Id}/response";
        async Task<int> DriverOffers() => (await Success(driver.GetAsync("/api/driver-jobs"))).GetProperty("rides").GetArrayLength();
        async Task<int> MerchantOffers() => (await Read<MerchantRideInboxDto>(await merchant.GetAsync("/api/merchants/ride-requests"))).Requests.Count;
        Assert.Equal(0, await DriverOffers());
        Assert.Equal(0, await MerchantOffers());
        Assert.Equal(HttpStatusCode.Conflict, (await merchant.PostAsJsonAsync(offer, new { accept = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await driver.PatchAsJsonAsync(path, new { status = "Accepted" })).StatusCode);
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GrabDbContext>();
        var row = await db.Rides.SingleAsync();
        row.CreatedAt = now.AddHours(-1);
        row.ScheduledFor = now.AddMinutes(10);
        await db.SaveChangesAsync();
        await BookingWorker.Sweep(db, scope.ServiceProvider.GetRequiredService<WalletService>(), default);
        Assert.Equal(1, await DriverOffers());
        Assert.Equal(1, await MerchantOffers());
        await Success(driver.PatchAsJsonAsync(path, new { status = "Accepted" }));
        Assert.Equal(HttpStatusCode.Conflict, (await driver.PatchAsJsonAsync(path, new { status = "InProgress" })).StatusCode);
        await Success(customer.PatchAsJsonAsync(path, new { status = "Cancelled" }));
        using var guest = f.CreateClient();
        var receipt = await Read<GuestRideResponse>(await guest.PostAsJsonAsync("/api/rides/guest", new GuestRideRequest(request, "Sok Dara", "012345678")));
        Assert.Equal(request.ScheduledFor, receipt.Ride.ScheduledFor);
        var late = await db.Rides.SingleAsync(r => r.Id == receipt.Ride.Id);
        late.ScheduledFor = now.AddMinutes(-16);
        await db.SaveChangesAsync();
        await BookingWorker.Sweep(db, scope.ServiceProvider.GetRequiredService<WalletService>(), default);
        Assert.True(late.Expired);
    }

    [Fact]
    public async Task Proof_photos_are_private_and_cannot_bypass_parcel_handoff_checks()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var sender = f.CreateClient();
        using var stranger = f.CreateClient();
        using var courier = f.CreateClient();
        await Register(sender, f.Password);
        await Register(stranger, f.Password);
        await MerchantAccount(courier, f.Password, MerchantServiceKind.GrabExpress);
        var parcel = await Read<ParcelDeliveryDto>(await sender.PostAsJsonAsync("/api/deliveries", Parcel() with { RequireDeliveryPin = true }, Json));
        var path = $"/api/deliveries/{parcel.Id}";
        var stop = parcel.Stops.Single();
        var finish = $"{path}/stops/{stop.Id}/proof";
        Assert.Equal(HttpStatusCode.NotFound, (await courier.PostAsync(path + "/pickup-proof", Photo())).StatusCode);
        await Success(courier.PostAsync(path + "/accept", null));
        Assert.Equal(HttpStatusCode.BadRequest, (await courier.PostAsync(path + "/pickup-proof", Photo([1, 2, 3]))).StatusCode);
        var pickup = await Read<ParcelDeliveryDto>(await courier.PostAsync(path + "/pickup-proof", Photo()));
        Assert.NotNull(pickup.PickupProofPhotoId);
        Assert.Equal(HttpStatusCode.Conflict, (await courier.PostAsync(finish, Photo())).StatusCode);
        using var proof = Photo();
        proof.Add(new StringContent(stop.DeliveryPin!), "deliveryPin");
        var done = await Read<ParcelDeliveryDto>(await courier.PostAsync(finish, proof));
        Assert.Equal(ParcelDeliveryStatus.Delivered, done.Status);
        var drop = done.Stops.Single().ProofPhotoId;
        Assert.NotNull(drop);
        foreach (var id in new[] { pickup.PickupProofPhotoId, drop })
        {
            var url = $"{path}/proof/{id}";
            Assert.StartsWith("data:image/png;base64,", (await Success(sender.GetAsync(url))).GetProperty("url").GetString());
            Assert.Equal(HttpStatusCode.OK, (await courier.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/merchant-images/{id}")).StatusCode);
        }
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GrabDbContext>();
        Assert.Equal(2, await db.MerchantImages.IgnoreQueryFilters().CountAsync(i => i.IsDeliveryProof));
    }
}

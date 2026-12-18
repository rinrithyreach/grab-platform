using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Grab.Api.Data;
using Grab.Api.DTOs;
using Grab.Api.Models;
using Grab.Api.Services;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Grab.Api.Tests;

public partial class ApiTests
{
    private const string LiveOps = "/api/admin/live-operations";

    private sealed class DispatchClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task Timed_offers_rotate_on_pass_and_timeout_and_release_after_claim()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var admin = await Admin(f);
        using var first = f.CreateClient();
        using var second = f.CreateClient();
        using var customer = f.CreateClient();
        var a = await Driver(f, admin, first);
        var b = await Driver(f, admin, second);
        await Register(customer, f.Password);
        const string path = "/api/driver-jobs";
        await Success(first.PostAsJsonAsync(path + "/nearby", new { latitude = 11.56014, longitude = 104.92 }));
        await Success(second.PostAsJsonAsync(path + "/nearby", new { latitude = 11.58, longitude = 104.92 }));
        var id = (await Success(customer.PostAsJsonAsync("/api/rides", Booking()))).GetProperty("id").GetGuid();
        async Task<JsonElement> Offer(HttpClient d) => (await Success(d.GetAsync(path))).GetProperty("offer");
        var offer = await Offer(first);
        Assert.Equal(id, offer.GetProperty("jobId").GetGuid());
        Assert.Equal(JsonValueKind.Null, (await Offer(second)).ValueKind);
        var pass = $"{path}/offers/{offer.GetProperty("id").GetGuid()}/pass";
        Assert.Equal(HttpStatusCode.Conflict, (await second.PostAsync(pass, null)).StatusCode);
        await Success(first.PostAsync(pass, null));
        Assert.Equal(HttpStatusCode.Conflict, (await first.PostAsync(pass, null)).StatusCode);
        Assert.Equal(id, (await Offer(second)).GetProperty("jobId").GetGuid());

        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GrabDbContext>();
        var clock = new DispatchClock();
        var timed = new AutomaticDispatch(f.Services.GetRequiredService<DriverMatching>(),
            f.Services.GetRequiredService<IHubContext<LiveHub>>(), clock);
        await timed.Refresh(db, default);
        Assert.Equal(id, timed.Current(a.User.Id)?.JobId);
        clock.Now = clock.Now.AddSeconds(31);
        await timed.Refresh(db, default);
        Assert.Null(timed.Current(a.User.Id));
        Assert.Equal(id, timed.Current(b.User.Id)?.JobId);
        clock.Now = clock.Now.AddSeconds(31);
        await timed.Refresh(db, default);
        Assert.False(timed.Offered(id));

        var snapshot = await Success(admin.GetAsync(LiveOps));
        Assert.DoesNotContain("11.56014", snapshot.GetRawText());
        Assert.DoesNotContain("University", snapshot.GetRawText());
        Assert.True(snapshot.GetProperty("items")[0].GetProperty("offered").GetBoolean());
        await Success(second.PatchAsJsonAsync($"/api/rides/{id}/status", new { status = "Accepted" }));
        Assert.Equal(JsonValueKind.Null, (await Offer(second)).ValueKind);
        var gps = await Success(second.PatchAsJsonAsync($"/api/rides/{id}/location", new { latitude = 11.58012, longitude = 104.921 }));
        Assert.True(gps.GetProperty("arrivalAt").GetDateTimeOffset() > DateTimeOffset.UtcNow);
        var active = await Success(admin.GetAsync(LiveOps));
        var ride = active.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == id);
        Assert.Equal("GPS", ride.GetProperty("source").GetString());
        Assert.Equal(11.58, ride.GetProperty("lat").GetDouble());
        await Success(second.DeleteAsync($"/api/rides/{id}/location"));
        Assert.Equal("Pickup", (await Success(admin.GetAsync(LiveOps))).GetProperty("items")[0].GetProperty("source").GetString());
        await Success(customer.PostAsJsonAsync($"/api/rides/{id}/sos",
            new { latitude = 11.56123, longitude = 104.92345, message = "Private incident report" }));
        var alerts = await Success(admin.GetAsync(LiveOps));
        var alert = alerts.GetProperty("items")[0];
        Assert.Equal("alerts", alert.GetProperty("layer").GetString());
        Assert.True(alert.GetProperty("issue").GetBoolean());
        Assert.DoesNotContain("Private incident report", alerts.GetRawText());
        Assert.DoesNotContain("11.56123", alerts.GetRawText());
    }

    [Fact]
    public async Task Food_forecasts_use_history_preparation_reports_and_fresh_gps_without_changing_the_promise()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var admin = await Admin(f);
        using var buyer = f.CreateClient();
        using var seller = f.CreateClient();
        using var driver = f.CreateClient();
        await Driver(f, admin, driver);
        await Register(buyer, f.Password);
        await MerchantAccount(seller, f.Password);
        var (store, item) = await PublishedListing(seller);
        await Success(seller.PostAsJsonAsync("/api/merchants/availability",
            new { pickupLatitude = 11.563, pickupLongitude = 104.921, courierVehicle = "Motorcycle" }));
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GrabDbContext>();
        var now = DateTimeOffset.UtcNow;
        for (int i = 0; i < 5; i++)
            db.MerchantOrders.Add(new MerchantOrder { MerchantId = store.Id, Subtotal = 5, Total = 5, DistanceKm = 2, Status = MerchantOrderStatus.Delivered,
                CreatedAt = now.AddHours(-3), ReadyAt = now.AddMinutes(-45), EstimatedDeliveryAt = now.AddMinutes(-38),
                UpdatedAt = now.AddMinutes(-30) });
        await db.SaveChangesAsync();
        var body = OrderFor(store.Id, (item.Id, 1)) with { DeliveryLatitude = 11.581, DeliveryLongitude = 104.921 };
        var order = await Read<MerchantOrderDto>(await buyer.PostAsJsonAsync("/api/orders", body, Json));
        async Task<MerchantOrderDto> Current() => Assert.Single(await Read<List<MerchantOrderDto>>(await buyer.GetAsync("/api/orders/mine")));
        var url = $"/api/merchants/orders/{order.Id}";
        await Success(seller.PostAsJsonAsync(url + "/status", new { status = "Accepted", preparationMinutes = 20 }));
        var initial = await Current();
        Assert.Equal(5, initial.Arrival!.Samples);
        Assert.True(initial.Arrival.At > initial.EstimatedDeliveryAt);
        await Success(admin.PostAsJsonAsync(LiveOps + "/conditions", new { traffic = "Heavy", rain = true }));
        var slower = await Current();
        Assert.True(slower.Arrival!.Conditions);
        Assert.True(slower.Arrival.At > initial.Arrival.At);
        Assert.Equal(initial.EstimatedDeliveryAt, slower.EstimatedDeliveryAt);
        Assert.True(await db.AdminAudits.AnyAsync(a => a.Action == "Updated delivery conditions"));
        await Success(driver.PostAsJsonAsync("/api/driver-jobs/nearby", new { latitude = 11.56, longitude = 104.92 }));
        var job = $"/api/driver-jobs/{order.Id}";
        await Success(seller.PostAsync(job + "/request", null));
        Assert.Equal(order.Id, (await Success(driver.GetAsync("/api/driver-jobs"))).GetProperty("offer").GetProperty("jobId").GetGuid());
        await Success(driver.PostAsync(job + "/claim", null));
        await Success(seller.PostAsync(url + "/ready", null));
        await Success(driver.PostAsync(job + "/pickup", null));
        await Success(driver.PatchAsJsonAsync(job + "/location", new { latitude = 11.581, longitude = 104.921 }));
        var live = await Current();
        Assert.True(live.Arrival!.Gps);
        Assert.True(live.Arrival.At < slower.Arrival.At);
        await db.MerchantOrders.Where(o => o.Id == order.Id).ExecuteUpdateAsync(s => s.SetProperty(o => o.DriverUpdatedAt, now.AddMinutes(-3)));
        Assert.False((await Current()).Arrival!.Gps);
        await Success(driver.PostAsJsonAsync(job + "/deliver", new { order.DeliveryPin }));
        Assert.Null((await Current()).Arrival);
    }

    [Fact]
    public async Task Live_operations_enforces_layer_permissions_and_hides_unrelated_bookings()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var admin = await Admin(f);
        using var buyer = f.CreateClient();
        await Register(buyer, f.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await buyer.GetAsync(LiveOps)).StatusCode);
        var ride = await Success(buyer.PostAsJsonAsync("/api/rides", Booking()));
        var parcel = await Success(buyer.PostAsJsonAsync("/api/deliveries", Parcel(), Json));
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GrabDbContext>();
        var overdue = DateTimeOffset.UtcNow.AddMinutes(-18);
        await db.ParcelDeliveries.ExecuteUpdateAsync(s => s.SetProperty(p => p.CreatedAt, overdue));
        var all = await Success(admin.GetAsync(LiveOps));
        var delivery = all.GetProperty("items")[0];
        Assert.Equal("deliveries", delivery.GetProperty("layer").GetString());
        Assert.True(delivery.GetProperty("delayed").GetBoolean());
        Assert.DoesNotContain("Sender Sokha", all.GetRawText());
        foreach (var role in new[] { "overview", "orders" })
        {
            var roleId = await CreateRole(admin, role + " viewer", role + ".view");
            var email = role + "@example.test";
            await Success(admin.PostAsJsonAsync("/api/admin/team", new CreateAdminRequest("Map viewer", email, "Ops",
                f.Password, "Test layer permissions", roleId), Json));
            using var viewer = await AdminByEmail(f, email, f.Password);
            Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync(LiveOps + "/conditions", new { traffic = "Busy", rain = false })).StatusCode);
            if (role == "overview") Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync(LiveOps)).StatusCode);
            else
            {
                var result = await Success(viewer.GetAsync(LiveOps));
                Assert.Equal("orders", Assert.Single(result.GetProperty("layers").EnumerateArray()).GetString());
                Assert.DoesNotContain(ride.GetProperty("id").GetGuid().ToString(), result.GetRawText());
                Assert.DoesNotContain(parcel.GetProperty("id").GetGuid().ToString(), result.GetRawText());
            }
        }
    }
}

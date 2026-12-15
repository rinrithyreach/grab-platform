using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Grab.Api.DTOs;
using Grab.Api.Models;
using Grab.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Grab.Api.Tests;

public partial class ApiTests
{
    private static async Task<JsonElement> Success(Task<HttpResponseMessage> task)
    {
        using var response = await task;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Password_backup_and_assisted_recovery_are_single_use_and_revoke_old_sessions()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var customer = f.CreateClient();
        using var anon = f.CreateClient();
        using var admin = await Admin(f);
        var phoneNumber = (await Register(customer, f.Password)).User.PhoneNumber;
        var code = (await Success(customer.PostAsJsonAsync("/api/auth/recovery-code",new { currentPassword = f.Password }))).GetProperty("code").GetString();
        var request = new { phoneNumber, code, newPassword = f.Password + "A" };
        Assert.Equal(HttpStatusCode.BadRequest,(await anon.PostAsJsonAsync("/api/auth/reset-password",request with { code = "wrong" })).StatusCode);
        await Success(anon.PostAsJsonAsync("/api/auth/reset-password",request));
        Assert.Equal(HttpStatusCode.BadRequest,(await anon.PostAsJsonAsync("/api/auth/reset-password",request)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await customer.GetAsync("/api/auth/me")).StatusCode);
        var assisted = await Success(admin.PostAsJsonAsync("/api/auth/assisted-reset",new { phoneNumber, reason = "In person verification" }));
        await Success(anon.PostAsJsonAsync("/api/auth/reset-password",new { phoneNumber,code = assisted.GetProperty("code").GetString(),newPassword=f.Password }));
        var auth = await Read<AuthResponse>(await anon.PostAsJsonAsync("/api/auth/login",new LoginRequest(phoneNumber,f.Password)));
        SignIn(anon,auth);
        await Success(anon.PostAsJsonAsync("/api/auth/password",new { currentPassword=f.Password,newPassword=f.Password+"new" }));
        Assert.Equal(HttpStatusCode.Unauthorized,(await anon.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Dispatch_wallet_refund_reviews_analytics_and_history_are_scoped_and_consistent()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var customer = f.CreateClient();
        using var merchant = f.CreateClient();
        using var stranger = f.CreateClient();
        using var driver = f.CreateClient();
        using var admin = await Admin(f);
        await Register(customer, f.Password);
        await Register(stranger, f.Password);
        await MerchantAccount(merchant, f.Password);
        await Driver(f,admin,driver);
        var (store,item) = await PublishedListing(merchant);
        Assert.Single(await Read<List<MerchantOfferDto>>(await customer.GetAsync("/api/merchants/offers?search=rice")));
        Assert.Empty(await Read<List<MerchantOfferDto>>(await customer.GetAsync("/api/merchants/offers?search=missing")));
        var order = OrderFor(store.Id, (item.Id,1)) with { PaymentMethod = OrderPaymentMethod.Wallet };
        Assert.Equal(HttpStatusCode.Conflict,(await customer.PostAsJsonAsync("/api/orders",order,Json)).StatusCode);
        var top = await Success(customer.PostAsJsonAsync("/api/wallet/topups",new { amount=20,currency="KHR" }));
        var settle = "/api/wallet/topups/" + top.GetProperty("id").GetString() + "/simulate";
        Assert.Equal(HttpStatusCode.NotFound,(await stranger.PostAsync(settle,null)).StatusCode);
        await Success(customer.PostAsync(settle,null));
        await Success(customer.PostAsync(settle,null));
        async Task<decimal> Balance() => (await Success(customer.GetAsync("/api/wallet"))).GetProperty("balance").GetDecimal();
        Assert.Equal(20m,await Balance());
        async Task<Guid> Place() => (await Success(customer.PostAsJsonAsync("/api/orders",order,Json))).GetProperty("id").GetGuid();
        var cancelled = await Place();
        await Success(customer.PostAsync($"/api/orders/{cancelled}/cancel",null));
        Assert.Equal(20m,await Balance());
        var id = await Place();
        Assert.Equal(14m,await Balance());
        var feedback = new { orderId = id, listingId = item.Id, rating=5, comment="Tasty" };
        Assert.Equal(HttpStatusCode.BadRequest,(await customer.PostAsJsonAsync("/api/feedback",feedback)).StatusCode);
        await Success(merchant.PostAsJsonAsync($"/api/merchants/orders/{id}/status",new { status="Accepted" }));
        await Success(merchant.PostAsync($"/api/driver-jobs/{id}/request",null));
        var jobs = await Success(driver.GetAsync("/api/driver-jobs"));
        Assert.Equal(JsonValueKind.Null,jobs.GetProperty("food")[0].GetProperty("address").ValueKind);
        await Success(driver.PostAsync($"/api/driver-jobs/{id}/claim",null));
        var assigned = (await Success(driver.GetAsync("/api/driver-jobs"))).GetProperty("food")[0];
        Assert.Equal(0,assigned.GetProperty("cashDue").GetDecimal());
        Assert.False(string.IsNullOrEmpty(assigned.GetProperty("phone").GetString()));
        Assert.False(assigned.TryGetProperty("deliveryPin", out _));
        Assert.Equal(HttpStatusCode.Conflict, (await driver.PostAsync($"/api/driver-jobs/{id}/pickup", null)).StatusCode);
        await Success(merchant.PostAsync($"/api/merchants/orders/{id}/ready", null));
        await Success(driver.PostAsync($"/api/driver-jobs/{id}/pickup",null));
        await Success(driver.PatchAsJsonAsync($"/api/driver-jobs/{id}/location",new { latitude=11.56,longitude=104.92 }));
        var page = await Success(customer.GetAsync("/api/order-history?search=rice&status=OnTheWay"));
        Assert.Equal(1,page.GetProperty("total").GetInt32());
        Assert.Equal(11.56,page.GetProperty("orders")[0].GetProperty("driverLocation").GetProperty("latitude").GetDouble());
        Assert.Equal(0,(await Success(stranger.GetAsync("/api/order-history"))).GetProperty("total").GetInt32());
        var pin = page.GetProperty("orders")[0].GetProperty("deliveryPin").GetString();
        Assert.Matches("^[0-9]{6}$", pin);
        Assert.Equal(HttpStatusCode.Conflict, (await driver.PostAsync($"/api/driver-jobs/{id}/deliver",null)).StatusCode);
        await Success(driver.PostAsJsonAsync($"/api/driver-jobs/{id}/deliver",new {deliveryPin=pin}));
        var delivered = (await Success(customer.GetAsync("/api/order-history?status=Delivered"))).GetProperty("orders")[0];
        Assert.Equal(JsonValueKind.Null,delivered.GetProperty("driverLocation").ValueKind);
        Assert.Equal(1.50m,(await Success(driver.GetAsync("/api/driver-jobs"))).GetProperty("foodTotal").GetDecimal());
        Assert.Equal(HttpStatusCode.BadRequest,(await stranger.PostAsJsonAsync("/api/feedback",feedback)).StatusCode);
        await Success(customer.PostAsJsonAsync("/api/feedback",feedback));
        await Success(customer.PostAsJsonAsync("/api/feedback",new { orderId=id,rating=4 }));
        Assert.Equal(HttpStatusCode.Conflict,(await customer.PostAsJsonAsync("/api/feedback",feedback)).StatusCode);
        var reviews = await Success(customer.GetAsync($"/api/feedback/{store.Id}?listingId={item.Id}"));
        Assert.Equal(5,reviews.GetProperty("rating").GetDouble());
        var request = new { reason="Incorrect delivery" };
        Assert.Equal(HttpStatusCode.NotFound,(await stranger.PostAsJsonAsync($"/api/orders/{id}/refund",request)).StatusCode);
        await Success(customer.PostAsJsonAsync($"/api/orders/{id}/refund",request));
        var decision = new { action="Approved",reason="Confirmed" };
        var url = $"/api/admin/operations/refunds/{id}";
        Assert.Equal(HttpStatusCode.Forbidden,(await customer.PostAsJsonAsync(url,decision)).StatusCode);
        await Success(admin.PostAsJsonAsync(url,decision));
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PostAsJsonAsync(url,decision)).StatusCode);
        Assert.Equal(20m,await Balance());
        var report = await Success(admin.GetAsync("/api/admin/operations/analytics/daily?days=7"));
        Assert.Equal(7,report.GetArrayLength());
        Assert.Equal(6m,report.EnumerateArray().Sum(d => d.GetProperty("refunds").GetDecimal()));
        for (var i=0; i<20; i++) await Success(customer.PostAsJsonAsync("/api/orders",order with { PaymentMethod=OrderPaymentMethod.Cash },Json));
        Assert.Equal(2,(await Success(merchant.GetAsync("/api/order-history?page=2"))).GetProperty("orders").GetArrayLength());
        Assert.Equal(2,(await Success(customer.GetAsync("/api/order-history?page=2"))).GetProperty("orders").GetArrayLength());
    }

    [Fact]
    public async Task New_partner_requires_approval_and_can_receive_a_ride_rating_and_support_reply()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var merchant = f.CreateClient();
        using var customer = f.CreateClient();
        using var admin = await Admin(f);
        await Register(customer,f.Password);
        var registration = new MerchantRegisterRequest("099887776",f.Password,Business(MerchantServiceKind.GrabRide));
        SignIn(merchant,await Read<AuthResponse>(await merchant.PostAsJsonAsync("/api/merchants/register",registration,Json)));
        Assert.Equal(HttpStatusCode.Forbidden,(await merchant.GetAsync("/api/merchants/ride-requests")).StatusCode);
        Assert.Empty(await Read<List<RideMerchantAreaDto>>(await customer.GetAsync("/api/merchants/ride-areas")));
        var row = (await Success(admin.GetAsync("/api/admin/operations/merchants")))[0];
        await Success(admin.PostAsJsonAsync("/api/admin/operations/merchants/"+row.GetProperty("id").GetString(),new { action="Approved",reason="Verified" }));
        var ride = await Read<RideDto>(await customer.PostAsJsonAsync("/api/rides",Booking(),Json));
        var car = await Read<RideDto>(await customer.PostAsJsonAsync("/api/rides",Booking() with { VehicleType=RideVehicleType.Classic },Json));
        Assert.True(ride.Fare < car.Fare);
        await Success(merchant.PostAsJsonAsync($"/api/merchants/ride-requests/{ride.Id}/response",new { accept=true }));
        foreach (var status in new[] { "InProgress","Completed" })
            await Success(merchant.PatchAsJsonAsync($"/api/rides/{ride.Id}/status",new { status }));
        await Success(customer.PostAsJsonAsync("/api/feedback",new { rideId=ride.Id, rating=4 }));
        var rides = await Read<List<RideDto>>(await customer.GetAsync("/api/rides/mine"));
        Assert.True(rides.Single(x=>x.Id==ride.Id).Reviewed);
        Assert.True((await Read<RideDto>(await customer.GetAsync($"/api/rides/{ride.Id}"))).Reviewed);
        var ticket = await Success(customer.PostAsJsonAsync("/api/support",new { subject="Trip details",message="Where is my history?" }));
        Assert.Equal(0,(await Success(merchant.GetAsync("/api/support"))).GetArrayLength());
        await Success(admin.PostAsJsonAsync("/api/admin/operations/support/"+ticket.GetProperty("id").GetString(),new { action="Resolved",reason="Open My rides." }));
        Assert.Equal("Open My rides.",(await Success(customer.GetAsync("/api/support")))[0].GetProperty("reply").GetString());
    }

    [Fact]
    public async Task Driver_sees_guest_contact_only_during_their_own_assignment()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var guest = f.CreateClient();
        using var driver = f.CreateClient();
        using var other = f.CreateClient();
        using var admin = await Admin(f);
        await Driver(f,admin,driver);
        await Driver(f,admin,other);
        var booking = new GuestRideRequest(Booking(),"Sok Dara","012345678");
        var ride = (await Read<GuestRideResponse>(await guest.PostAsJsonAsync("/api/rides/guest",booking,Json))).Ride;
        static async Task<JsonElement> Rider(HttpClient user) =>
            (await Success(user.GetAsync("/api/driver-jobs"))).GetProperty("rider");
        Assert.Equal(JsonValueKind.Null,(await Rider(driver)).ValueKind);
        var url = $"/api/rides/{ride.Id}/status";
        await Success(driver.PatchAsJsonAsync(url,new { status="Accepted" }));
        Assert.Equal("+85512345678",(await Rider(driver)).GetProperty("phone").GetString());
        Assert.Equal(JsonValueKind.Null,(await Rider(other)).ValueKind);
        await Success(driver.PatchAsJsonAsync(url,new { status="Cancelled" }));
        Assert.Equal(JsonValueKind.Null,(await Rider(driver)).ValueKind);
    }

    [Fact]
    public void Phnom_Penh_schedule_includes_overnight_tail_and_excludes_closing_time()
    {
        var monday = new DateTimeOffset(2026,12,14,23,0,0,TimeSpan.FromHours(7));
        const string hours = "Mon 18:00-02:00; Wed 09:00-17:00";
        Assert.True(BusinessHours.Open(hours,monday.ToUniversalTime()));
        Assert.True(BusinessHours.Open(hours,monday.AddHours(2)));
        Assert.False(BusinessHours.Open(hours,monday.AddHours(3)));
        Assert.False(BusinessHours.Open(hours,monday.AddHours(-6)));
    }

    [Fact]
    public void Dynamic_KHQR_matches_NBC_JavaScript_SDK_test_vector()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Bakong:Mode"]="Live", ["Bakong:Account"]="john@nbcq", ["Bakong:Name"]="John Smith", ["Bakong:Token"]="test-only"
        }).Build();
        using var http = new HttpClient();
        var client = new BakongClient(http,config,new TestEnvironment());
        var start = DateTimeOffset.FromUnixTimeMilliseconds(1797174015757);
        var qr = client.Generate(new WalletTopUp { CreatedAt=start, ExpiresAt=start.AddMinutes(5), PaidAmount=5, Currency=PaymentCurrency.USD,
            Id=Guid.ParseExact("0123456789abcdef1234000000000000","N") });
        Assert.Equal("00020101021229130009john@nbcq520459995303840540155802KH5910John Smith6010PHNOM PENH622401200123456789abcdef123499340013179717401575701131797174315757630444A7",qr);
    }
    private sealed class BakongStub(object result) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("Bearer test-only", request.Headers.Authorization?.ToString());
            Assert.Equal("/v1/check_transaction_by_md5", request.RequestUri?.AbsolutePath);
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            Assert.Equal("900150983cd24fb0d6963f7d28e17f72", body.GetProperty("md5").GetString());
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(result) };
        }
    }

    [Fact]
    public async Task Bakong_only_accepts_a_matching_transaction_and_preserves_pending_payments()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Bakong:Mode"]="Live", ["Bakong:Account"]="john@nbcq", ["Bakong:Token"]="test-only"
        }).Build();
        async Task<string?> Check(object response)
        {
            using var http = new HttpClient(new BakongStub(response));
            var client = new BakongClient(http, config, new TestEnvironment());
            Assert.False(client.Demo);
            return await client.Verify(new WalletTopUp { Qr="abc", PaidAmount=5, Currency=PaymentCurrency.USD }, default);
        }
        static object Payment(string toAccountId = "john@nbcq", int amount = 5, string currency = "USD", string hash = "hash123") =>
            new { responseCode=0, data=new { hash, toAccountId, amount, currency } };
        Assert.Null(await Check(new { responseCode=1, errorCode=1 }));
        Assert.Equal("hash123",await Check(Payment()));
        foreach (var wrong in new[] { Payment("other@nbcq"), Payment(amount:1), Payment(currency:"KHR"), Payment(hash:""), new { responseCode=1, errorCode=9 } })
            Assert.Equal(502,(await Assert.ThrowsAsync<Grab.Api.Middleware.ApiException>(() => Check(wrong))).Status);
        config["Bakong:Token"] = "";
        Assert.Equal(503, (await Assert.ThrowsAsync<Grab.Api.Middleware.ApiException>(() => Check(Payment()))).Status);
    }

    private class TestEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "Tests";
        public string ContentRootPath { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Grab.Api.Data;
using Grab.Api.DTOs;
using Grab.Api.Models;
using Grab.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Grab.Api.Tests;

public partial class ApiTests
{
    private static async Task Fund(HttpClient buyer,int amount)
    {
        var top = await Success(buyer.PostAsJsonAsync("/api/wallet/topups",new { amount,currency="USD" }));
        await Success(buyer.PostAsync("/api/wallet/topups/"+top.GetProperty("id").GetString()+"/simulate",null));
    }

    [Fact]
    public async Task Guest_tracking_token_survives_retry_and_another_attempt_receives_a_different_booking()
    {
        await using var f = new ApiFactory(); await f.InitializeDatabase();
        using var guest=f.CreateClient();
        var booking=new GuestRideRequest(Booking(),"Sok Dara","012345678");
        guest.DefaultRequestHeaders.Add("Idempotency-Key",Guid.NewGuid().ToString());
        async Task<GuestRideResponse> Place() =>
            await Read<GuestRideResponse>(await guest.PostAsJsonAsync("/api/rides/guest",booking,Json));
        var first=await Place();
        var retry=await Place();
        Assert.Equal(first.AccessToken,retry.AccessToken);
        Assert.Equal(first.Ride.Id,retry.Ride.Id);
        guest.DefaultRequestHeaders.Remove("Idempotency-Key");
        guest.DefaultRequestHeaders.Add("Idempotency-Key",Guid.NewGuid().ToString());
        Assert.NotEqual(first.Ride.Id,(await Place()).Ride.Id);
        using var scope=f.Services.CreateScope();
        var db=scope.ServiceProvider.GetRequiredService<GrabDbContext>();
        Assert.Equal(2,await db.Rides.CountAsync());
        Assert.All(await db.Submissions.ToListAsync(),row=>Assert.DoesNotContain(first.AccessToken,row.Receipt));
    }

    [Fact]
    public async Task Retried_wallet_order_reserves_each_option_once_and_cancellation_restores_stock()
    {
        await using var f = new ApiFactory(); await f.InitializeDatabase();
        using var buyer = f.CreateClient(); using var seller = f.CreateClient();
        await Register(buyer,f.Password); await MerchantAccount(seller,f.Password);
        var (profile, product) = await PublishedListing(seller);
        var photo = await Read<MerchantImageDto>(await seller.PostAsync("/api/merchants/images",Photo()));
        var edit = new MerchantListingRequest("Fried rice","Fresh fried rice with egg.",4.50m,product.ImageId,true,false,
            Stock:4,Choices:[new(null,"Large",7,3)],Gallery:[photo.Id]);
        var saved = await Read<MerchantListingDto>(await seller.PatchAsJsonAsync($"/api/merchants/listings/{product.Id}",edit,Json));
        var option = Assert.Single(saved.Choices!);
        Assert.Equal(photo.Id,Assert.Single(saved.Gallery!));
        await Fund(buyer,30);
        var order = OrderFor(profile.Id,(product.Id,1)) with { PaymentMethod=OrderPaymentMethod.Wallet };
        order.Items.Add(new(product.Id,2,option.Id));
        buyer.DefaultRequestHeaders.Add("Idempotency-Key",Guid.NewGuid().ToString());
        var parallel = await Task.WhenAll(Enumerable.Range(0,2).Select(_=>buyer.PostAsJsonAsync("/api/orders",order,Json)));
        var a = await Read<MerchantOrderDto>(parallel[0]);
        var b = await Read<MerchantOrderDto>(parallel[1]);
        Assert.Equal(a.Id,b.Id);
        Assert.Equal(20m,a.Total);
        Assert.Equal(10m,(await Success(buyer.GetAsync("/api/wallet"))).GetProperty("balance").GetDecimal());
        Assert.Equal(HttpStatusCode.Conflict,(await buyer.PostAsJsonAsync("/api/orders",order with { Note="Changed" },Json)).StatusCode);
        async Task<MerchantListingDto> Listing() => Assert.Single((await Read<MerchantDashboardDto>(await seller.GetAsync("/api/merchants/me"))).Listings);
        var reserved = await Listing();
        Assert.Equal(3,reserved.Stock);
        Assert.Equal(1,Assert.Single(reserved.Choices!).Stock);
        await Success(buyer.PostAsync($"/api/orders/{a.Id}/cancel",null));
        Assert.Equal(4,(await Listing()).Stock);
        Assert.Equal(3,Assert.Single((await Listing()).Choices!).Stock);
        Assert.Equal(30m,(await Success(buyer.GetAsync("/api/wallet"))).GetProperty("balance").GetDecimal());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dispatch_reassignment_changes_chat_and_allows_rejection_or_redelivery_after_return(bool redeliver)
    {
        await using var f = new ApiFactory(); await f.InitializeDatabase();
        using var buyer=f.CreateClient(); using var seller=f.CreateClient(); using var first=f.CreateClient();
        using var second=f.CreateClient(); using var admin=await Admin(f);
        await Register(buyer,f.Password); await MerchantAccount(seller,f.Password);
        await Driver(f,admin,first); await Driver(f,admin,second);
        var (store,item)=await PublishedListing(seller);
        await Fund(buyer,20);
        var order=await Read<MerchantOrderDto>(await buyer.PostAsJsonAsync("/api/orders",
            OrderFor(store.Id,(item.Id,1)) with { PaymentMethod=OrderPaymentMethod.Wallet },Json));
        var job=$"/api/driver-jobs/{order.Id}/";
        var chat=$"/api/chat/{order.Id}";
        var path=$"/api/merchants/orders/{order.Id}/status";
        await Success(seller.PostAsJsonAsync(path,new {status="Accepted"}));
        await Success(seller.PostAsync(job+"request",null));
        await Success(first.PostAsync(job+"claim",null));
        await Success(buyer.PostAsJsonAsync(chat,new {text="Meet outside"}));
        Assert.Equal(1,(await Success(first.GetAsync("/api/chat"))).GetArrayLength());
        Assert.Equal("Meet outside",(await Success(first.GetAsync(chat)))[0].GetProperty("text").GetString());
        Assert.Equal(HttpStatusCode.NotFound,(await second.GetAsync(chat)).StatusCode);
        await Success(first.PostAsJsonAsync(job+"issue",new {reason="Unable to pick up"}));
        Assert.Equal(HttpStatusCode.NotFound,(await first.GetAsync(chat)).StatusCode);
        await Success(second.PostAsync(job+"claim",null));
        await Success(seller.PostAsync($"/api/merchants/orders/{order.Id}/ready",null));
        await Success(second.PostAsync(job+"pickup",null));
        await Success(second.PostAsJsonAsync(job+"issue",new {reason="Customer unavailable"}));
        Assert.Equal(HttpStatusCode.Conflict,(await second.PostAsync(job+"deliver",null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await second.PostAsJsonAsync(job+"issue",new {reason="Return",returned=true})).StatusCode);
        Assert.Equal(1,(await Success(admin.GetAsync("/api/admin/dispatch"))).GetArrayLength());
        await Success(seller.PostAsJsonAsync(job+"issue",new {reason="Goods received",returned=true}));
        if (redeliver)
        {
            var resumed = await Read<MerchantOrderDto>(await seller.PostAsJsonAsync(path, new { status = "OnTheWay" }));
            Assert.Null(resumed.DeliveryIssue);
            await Success(seller.PostAsJsonAsync(path, new { status = "Delivered", order.DeliveryPin }));
        }
        else
        {
            await Success(seller.PostAsJsonAsync(path,new {status="Rejected"}));
            Assert.Equal(20m,(await Success(buyer.GetAsync("/api/wallet"))).GetProperty("balance").GetDecimal());
        }
        Assert.Equal(HttpStatusCode.NotFound,(await buyer.GetAsync(chat)).StatusCode);
        Assert.True((await Success(second.GetAsync("/api/driver-jobs"))).GetProperty("isAvailable").GetBoolean());
    }

    [Fact]
    public async Task Wallet_commission_payout_refund_referral_rewards_and_review_moderation_are_consistent()
    {
        await using var f=new ApiFactory();await f.InitializeDatabase();
        using var buyer=f.CreateClient();using var seller=f.CreateClient();using var friend=f.CreateClient();
        using var admin=await Admin(f);
        await Register(buyer,f.Password);await Register(friend,f.Password);await MerchantAccount(seller,f.Password);
        var (store,item)=await PublishedListing(seller,100);
        await Fund(buyer,250);
        var invite=await Success(friend.GetAsync("/api/rewards"));
        await Success(buyer.PostAsJsonAsync("/api/rewards/invite",new {code=invite.GetProperty("code").GetString()}));
        await Success(admin.PostAsJsonAsync("/api/admin/finance/rate",new {rate=10}));
        var body=OrderFor(store.Id,(item.Id,1)) with {PaymentMethod=OrderPaymentMethod.Wallet};
        var order=await Read<MerchantOrderDto>(await buyer.PostAsJsonAsync("/api/orders",body,Json));
        await FulfillFood(seller, order);
        async Task<int> Points(HttpClient client)=>(await Success(client.GetAsync("/api/rewards"))).GetProperty("points").GetInt32();
        Assert.Equal(125,await Points(buyer));Assert.Equal(25,await Points(friend));
        var next=await Read<MerchantOrderDto>(await buyer.PostAsJsonAsync("/api/orders",body with {UsePoints=true},Json));
        Assert.Equal(100.50m,next.Total); Assert.Equal(25,await Points(buyer));
        await Success(buyer.PostAsync($"/api/orders/{next.Id}/cancel",null));
        Assert.Equal(125,await Points(buyer));
        var feedback=await Success(buyer.PostAsJsonAsync("/api/feedback",new {orderId=order.Id,rating=5}));
        await Success(admin.PostAsJsonAsync("/api/admin/feedback/"+feedback.GetProperty("id").GetString(),new {action="Hide",reason="Review flagged"}));
        Assert.True((await Success(admin.GetAsync("/api/admin/feedback")))[0].GetProperty("isHidden").GetBoolean());
        Assert.Equal(0,(await Success(buyer.GetAsync($"/api/feedback/{store.Id}"))).GetProperty("count").GetInt32());
        async Task<decimal> Earnings()=>(await Success(seller.GetAsync("/api/earnings"))).GetProperty("balance").GetDecimal();
        Assert.Equal(91.50m,await Earnings());
        var payout=await Success(seller.PostAsync("/api/earnings/request",null));
        Assert.Equal(HttpStatusCode.Conflict,(await seller.PostAsync("/api/earnings/request",null)).StatusCode);
        Assert.Equal(10m,(await Success(admin.GetAsync("/api/admin/finance"))).GetProperty("rows")[0].GetProperty("fee").GetDecimal());
        var path="/api/admin/finance/"+payout.GetProperty("id").GetString();
        var decision=new {paid=true,note="Demo transfer 1"};
        await Success(admin.PostAsJsonAsync(path,decision));
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PostAsJsonAsync(path,decision)).StatusCode);
        Assert.Equal(0m,await Earnings());
        await Success(buyer.PostAsJsonAsync($"/api/orders/{order.Id}/refund",new {reason="Returned item"}));
        await Success(admin.PostAsJsonAsync($"/api/admin/operations/refunds/{order.Id}",new {action="Approved",reason="Verified return"}));
        Assert.Equal(-91.50m,await Earnings());
        var overview = await Success(admin.GetAsync("/api/admin/overview"));
        Assert.Equal(0m, overview.GetProperty("completedOrderValue").GetDecimal());
        Assert.Equal(0,await Points(friend));Assert.Equal(0,await Points(buyer));
    }

    [Fact]
    public async Task Failed_parcel_supports_vehicle_matching_retry_and_return_of_cash()
    {
        await using var f=new ApiFactory();await f.InitializeDatabase();
        using var sender=f.CreateClient();using var courier=f.CreateClient();
        await Register(sender,f.Password);await MerchantAccount(courier,f.Password,MerchantServiceKind.GrabExpress);
        var stop=Parcel().Stops![0] with {ParcelSize=DeliveryParcelSize.Large,WeightKg=40,CodAmount=45};
        var p=await Read<ParcelDeliveryDto>(await sender.PostAsJsonAsync("/api/deliveries",
            Parcel(stop) with {VehicleType=DeliveryVehicleType.Car,InsuranceTier=DeliveryInsuranceTier.Premium,RequireDeliveryPin=true},Json));
        var route=$"/api/deliveries/{p.Id}";
        Assert.Equal(HttpStatusCode.Forbidden,(await courier.PostAsync(route+"/accept",null)).StatusCode);
        await Success(courier.PostAsJsonAsync("/api/merchants/availability",new {courierVehicle="Car"}));
        await Success(courier.PostAsync(route+"/accept",null));
        foreach(var status in new[]{"PickedUp","InTransit"}) await Success(courier.PatchAsJsonAsync(route+"/status",new {status}));
        var endpoint=route+"/stops/"+p.Stops[0].Id;
        await Success(courier.PostAsync(endpoint+"/cod/collected",null));
        var fail=new {status="Failed",failureReason="Recipient unreachable"};
        await Success(courier.PatchAsJsonAsync(endpoint+"/status",fail));
        Assert.Equal(1,(await Success(courier.GetAsync("/api/deliveries/courier/outstanding"))).GetArrayLength());
        await Success(courier.PostAsync(endpoint+"/retry",null));
        var retry=await Read<ParcelDeliveryDto>(await sender.GetAsync(route));
        Assert.Equal(ParcelDeliveryStatus.InTransit,retry.Status);
        Assert.NotNull(retry.Stops[0].DeliveryPin);
        await Success(courier.PatchAsJsonAsync(endpoint+"/status",fail));
        await Success(courier.PostAsync(endpoint+"/return",null));
        var returned=await Read<ParcelDeliveryDto>(await sender.GetAsync(route));
        Assert.Equal(DeliveryStopStatus.Returned,returned.Stops[0].Status);
        Assert.True(returned.Stops[0].CodReturned);
        Assert.Equal(0,(await Success(courier.GetAsync("/api/deliveries/courier/outstanding"))).GetArrayLength());
    }

    [Fact]
    public async Task Temporary_closure_allows_later_booking_and_sweep_expires_unclaimed_rides_and_demo_topups()
    {
        await using var f=new ApiFactory(); await f.InitializeDatabase();
        using var buyer=f.CreateClient();using var seller=f.CreateClient();
        await Register(buyer,f.Password);await MerchantAccount(seller,f.Password);
        var (store,item)=await PublishedListing(seller);
        await Success(seller.PostAsJsonAsync("/api/merchants/availability",new {pausedUntil=DateTimeOffset.UtcNow.AddHours(1),courierVehicle="Motorcycle"}));
        var order=OrderFor(store.Id,(item.Id,1));
        Assert.Equal(HttpStatusCode.Conflict,(await buyer.PostAsJsonAsync("/api/orders",order,Json)).StatusCode);
        var scheduled=await Read<MerchantOrderDto>(await buyer.PostAsJsonAsync("/api/orders",order with {ScheduledFor=DateTimeOffset.UtcNow.AddHours(2)},Json));
        await Success(seller.PostAsJsonAsync($"/api/merchants/orders/{scheduled.Id}/status",new {status="Accepted"}));
        Assert.Equal(HttpStatusCode.Conflict,(await seller.PostAsync($"/api/driver-jobs/{scheduled.Id}/request",null)).StatusCode);
        var ride=await Read<RideDto>(await buyer.PostAsJsonAsync("/api/rides",Booking(),Json));
        await Success(buyer.PostAsJsonAsync("/api/wallet/topups",new {amount=5,currency="USD"}));
        using var scope=f.Services.CreateScope();
        var db=scope.ServiceProvider.GetRequiredService<GrabDbContext>();
        (await db.Rides.SingleAsync()).CreatedAt=DateTimeOffset.UtcNow.AddMinutes(-20);
        (await db.WalletTopUps.SingleAsync()).ExpiresAt=DateTimeOffset.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        await BookingWorker.Sweep(db,scope.ServiceProvider.GetRequiredService<WalletService>(),default);
        Assert.Equal("expired",(await db.WalletTopUps.SingleAsync()).Status);
        Assert.True((await Read<RideDto>(await buyer.GetAsync($"/api/rides/{ride.Id}"))).Expired);
        Assert.True(await db.PushNotices.AnyAsync(x=>x.Path=="/rides"));
        Assert.Equal(HttpStatusCode.BadRequest,(await buyer.PostAsJsonAsync("/api/push",new {endpoint="https://example.invalid",key="bad",auth="bad"})).StatusCode);
    }
}

using System.Net;
using System.Net.Http.Json;
using Grab.Api.DTOs;
using Grab.Api.Models;

namespace Grab.Api.Tests;

public partial class ApiTests
{
    [Fact]
    public async Task Inventory_reservations_prevent_overselling_and_restore_once()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var merchant = f.CreateClient();
        using var customer = f.CreateClient();
        using var guest = f.CreateClient();
        await MerchantAccount(merchant, f.Password, MerchantServiceKind.GrabExpress);
        await Register(customer, f.Password);
        var (store, item) = await PublishedListing(merchant);
        var path = $"/api/merchants/listings/{item.Id}";
        var edit = new MerchantListingRequest(item.Title, item.Description, item.Price, item.ImageId, true, false, Stock: 2);
        async Task<int?> Remaining() => Assert.Single((await Read<MerchantDashboardDto>(await merchant.GetAsync("/api/merchants/me"))).Listings).Stock;
        Assert.Null(await Remaining());
        Assert.Equal(HttpStatusCode.BadRequest, (await merchant.PatchAsJsonAsync(path, edit with { Stock = -1 })).StatusCode);
        (await merchant.PatchAsJsonAsync(path, edit)).EnsureSuccessStatusCode();
        var order = OrderFor(store.Id, (item.Id, 2));
        (await customer.PostAsJsonAsync("/api/orders/quote", new OrderQuoteRequest(store.Id, order.Items))).EnsureSuccessStatusCode();
        Assert.Equal(2, await Remaining());
        var race = await Task.WhenAll(customer.PostAsJsonAsync("/api/orders", order, Json),
            customer.PostAsJsonAsync("/api/orders", order, Json));
        var placed = await Read<MerchantOrderDto>(Assert.Single(race, r => r.StatusCode == HttpStatusCode.Created));
        Assert.Single(race, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(0, await Remaining());
        Assert.Equal(HttpStatusCode.Conflict, (await merchant.PatchAsJsonAsync(path, edit with { OriginalStock = 2 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await customer.PostAsJsonAsync("/api/orders/quote", new OrderQuoteRequest(store.Id, order.Items))).StatusCode);
        (await customer.PostAsync($"/api/orders/{placed.Id}/cancel", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await customer.PostAsync($"/api/orders/{placed.Id}/cancel", null)).StatusCode);
        Assert.Equal(2, await Remaining());
        var receipt = await Read<GuestOrderResponse>(await guest.PostAsJsonAsync("/api/orders/guest",
            new GuestOrderRequest(order, "Test Guest", "012345678"), Json));
        Assert.Equal(0, await Remaining());
        guest.DefaultRequestHeaders.Add("X-Guest-Order-Token", receipt.AccessToken);
        (await guest.PostAsync($"/api/orders/guest/{receipt.Order.Id}/cancel", null)).EnsureSuccessStatusCode();
        Assert.Equal(2, await Remaining());
        var next = await Read<MerchantOrderDto>(await customer.PostAsJsonAsync("/api/orders", order, Json));
        (await merchant.PostAsJsonAsync($"/api/merchants/orders/{next.Id}/status", new OrderStatusRequest(MerchantOrderStatus.Rejected), Json)).EnsureSuccessStatusCode();
        Assert.Equal(2, await Remaining());
    }

    [Fact]
    public async Task Merchant_sales_only_count_own_delivered_products_and_exclude_delivery_fees()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var merchant = f.CreateClient();
        using var other = f.CreateClient();
        using var customer = f.CreateClient();
        await MerchantAccount(merchant, f.Password);
        await MerchantAccount(other, f.Password);
        await Register(customer, f.Password);
        var (store, item) = await PublishedListing(merchant);
        using var admin = await Admin(f);
        (await admin.PostAsJsonAsync("/api/admin/promotions", Promo(null, store.Id.ToString(), item.Id.ToString()))).EnsureSuccessStatusCode();
        var order = OrderFor(store.Id, (item.Id, 3));
        var placed = await Read<MerchantOrderDto>(await customer.PostAsJsonAsync("/api/orders", order, Json));
        (await customer.PostAsJsonAsync("/api/orders", order, Json)).EnsureSuccessStatusCode();
        foreach (var status in new[] { MerchantOrderStatus.Accepted, MerchantOrderStatus.OnTheWay, MerchantOrderStatus.Delivered })
            (await merchant.PostAsJsonAsync($"/api/merchants/orders/{placed.Id}/status", new OrderStatusRequest(status), Json)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.GetAsync("/api/merchants/sales")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await merchant.GetAsync("/api/merchants/sales?days=99")).StatusCode);
        Assert.Empty((await Read<MerchantSalesDto>(await other.GetAsync("/api/merchants/sales"))).Products);
        foreach (var period in new[] { 1, 7, 30 })
        {
            var report = await Read<MerchantSalesDto>(await merchant.GetAsync($"/api/merchants/sales?days={period}"));
            Assert.Equal(period, report.Days.Count);
            Assert.Equal(1, report.Days.Sum(d => d.Orders));
            Assert.Equal(6.75m, report.Discounts);
            Assert.Equal(6.75m, report.Days.Sum(d => d.NetSales));
            Assert.Equal(placed.Total - placed.DeliveryFee, report.Days.Sum(d => d.NetSales));
            var product = Assert.Single(report.Products);
            Assert.Equal(3, product.Units);
            Assert.Equal(placed.Subtotal, product.GrossSales);
        }
    }
}

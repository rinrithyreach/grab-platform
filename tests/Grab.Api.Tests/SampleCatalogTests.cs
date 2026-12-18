using System.Net;
using System.Net.Http.Json;
using Grab.Api.Data;
using Grab.Api.DTOs;
using Grab.Api.Models;
using Grab.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Grab.Api.Tests;

public partial class ApiTests
{
    [Fact]
    public async Task Sample_restaurants_are_seeded_once_and_take_real_orders_with_their_deals()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        const string ownerPassword = "Sample-owner-password-1";
        async Task<SampleCatalog.Result> Seed(string? password)
        {
            using var scope = f.Services.CreateScope();
            return await SampleCatalog.Seed(scope.ServiceProvider.GetRequiredService<GrabDbContext>(),
                scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>(), password, SampleCatalogSeeder.ImageDirectory, default);
        }
        var first = await Seed(null);
        Assert.Equal((6, 0), (first.Created, first.Skipped));
        Assert.Empty(first.Problems);
        // Running again changes nothing, except making a newly configured owner password usable.
        var again = await Seed(ownerPassword);
        Assert.Equal((0, 6), (again.Created, again.Skipped));

        using var anonymous = f.CreateClient();
        var stores = await Read<List<MerchantStoreDto>>(await anonymous.GetAsync("/api/merchants/stores?service=GrabFood"));
        Assert.Equal(SampleCatalog.Stores.Select(s => s.Name).Order(), stores.Select(s => s.Merchant.BusinessName).Order());
        var noodles = stores.Single(s => s.Merchant.Id == SampleCatalog.Stores[0].Id);
        Assert.Equal((4, 1m, (double?)null), (noodles.Listings, noodles.FromPrice, noodles.Rating));
        Assert.Equal(("percent", 20m, true), (noodles.Promotions.Single().Kind, noodles.Promotions.Single().Value, noodles.Promotions.Single().FirstOrderOnly));
        Assert.StartsWith("/api/merchant-images/", noodles.CoverUrl);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync(noodles.CoverUrl)).StatusCode);
        Assert.Equal("freeDelivery", stores.Single(s => s.Merchant.BusinessName == "Rice & Co.").Promotions.Single().Kind);
        Assert.Empty(await Read<List<MerchantStoreDto>>(await anonymous.GetAsync("/api/merchants/stores?service=GrabExpress")));
        Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.GetAsync("/api/merchants/stores?service=GrabRide")).StatusCode);

        var menu = await Read<MerchantStorefrontDto>(await anonymous.GetAsync($"/api/merchants/{noodles.Merchant.Id}"));
        var soup = menu.Listings.Single(l => l.Title == "Beef Noodle Soup");
        Assert.Equal(["Large", "Regular"], soup.Choices!.Select(c => c.Name));
        Assert.Equal(["Mild", "Hot 🌶️"], soup.AddOns!.Where(a => a.Group == "Spice level").Select(a => a.Name));
        Assert.Equal("Beef Noodle Soup", menu.Listings[0].Title);

        // The owner can sign in to run the kitchen once a password is configured.
        using var owner = f.CreateClient();
        var login = await owner.PostAsJsonAsync("/api/merchants/login", new LoginRequest("+85510900001", ownerPassword));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        // A first order gets 20% off: Large soup with Hot spice and extra beef, plus two iced teas.
        await WithDb(f, async db => await db.Merchants.Where(m => m.Id == noodles.Merchant.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.OpeningHours, "")));
        using var customer = f.CreateClient();
        await Register(customer, f.Password);
        var tea = menu.Listings.Single(l => l.Title == "Iced Lemon Tea");
        var large = soup.Choices!.Single(c => c.Name == "Large");
        var addOns = soup.AddOns!.Where(a => a.Name is "Hot 🌶️" or "Extra beef").Select(a => a.Id).ToList();
        var placed = await customer.PostAsJsonAsync("/api/orders", new PlaceOrderRequest(noodles.Merchant.Id,
            [new(soup.Id, 1, large.Id, addOns), new(tea.Id, 2)], "House 12, Street 271", null, OrderPaymentMethod.Cash, DeliveryLatitude: 11.565, DeliveryLongitude: 104.921), Json);
        Assert.True(placed.StatusCode == HttpStatusCode.Created, await placed.Content.ReadAsStringAsync());
        var order = await Read<MerchantOrderDto>(placed);
        Assert.Equal((8m, 1.6m), (order.Subtotal, order.Discount));
        // Two spice levels at once are refused.
        var both = soup.AddOns!.Where(a => a.Group == "Spice level").Select(a => a.Id).ToList();
        Assert.Equal(HttpStatusCode.BadRequest, (await customer.PostAsJsonAsync("/api/orders", new PlaceOrderRequest(noodles.Merchant.Id,
            [new(soup.Id, 1, large.Id, both)], "House 12, Street 271", null, OrderPaymentMethod.Cash, DeliveryLatitude: 11.565, DeliveryLongitude: 104.921), Json)).StatusCode);
    }
}

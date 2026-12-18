using System.Security.Cryptography;
using System.Text;
using Grab.Api.Data;
using Grab.Api.DTOs;
using Grab.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Services;

/// <summary>
/// The six sample GrabFood restaurants that used to live only in the frontend (lib/catalog.ts), as real
/// merchants with listings, variants, add-ons, photos and promotions. Orders to them use the normal
/// kitchen, dispatch, payment and refund flows. Seeding is idempotent: a store that already exists is
/// never changed, so edits made through the merchant dashboard or the admin console are kept.
/// </summary>
public static class SampleCatalog
{
    public record Variant(string Name, decimal Price);
    public record AddOn(string Name, decimal Price, string? Group = null);
    public record Item(string Slug, string Name, string Description, decimal Price, bool Popular = false, Variant[]? Sizes = null, AddOn[]? AddOns = null);
    public record Deal(string Kind, decimal Value = 0, bool FirstOrderOnly = false, int Buy = 2, int Free = 1);
    public record Store(Guid Id, string Slug, string Name, string Cuisine, string Description, string Phone,
        double Latitude, double Longitude, string Open, string Close, Deal? Deal, Item[] Items);

    // The customer sees "Not spicy" or full sugar when nothing in these groups is chosen.
    private static readonly AddOn[] Spice = [new("Mild", 0, "Spice level"), new("Hot 🌶️", 0, "Spice level")];

    /// <summary>Merchant IDs are fixed so old /store/&lt;slug&gt; links can redirect to /partners/&lt;id&gt; (frontend next.config.ts).</summary>
    public static readonly Store[] Stores =
    [
        new(Guid.Parse("0b8f7a52-6c1d-4e5a-9a43-5c2f0d1e7a01"), "golden-noodle", "Golden Noodle House", "Noodles",
            "Beef noodle soup, stir-fried noodles and pan-fried dumplings.", "+85510900001", 11.5681, 104.9189, "06:00", "21:00",
            new("percent", 20, FirstOrderOnly: true),
            [
                new("beef-noodle", "Beef Noodle Soup", "Slow-cooked broth, rice noodles, herbs", 3.5m, true,
                    [new("Regular", 3.5m), new("Large", 4.5m)], [.. Spice, new("Extra beef", 1.5m), new("Soft-boiled egg", 0.5m)]),
                new("fried-noodle", "Stir-fried Noodles", "Egg noodles, vegetables, soy glaze", 3m, AddOns: [.. Spice, new("Fried egg", 0.5m)]),
                new("dumplings", "Pork Dumplings (8)", "Pan-fried, with chili vinegar", 2.75m, true),
                new("iced-tea", "Iced Lemon Tea", "Fresh lemon, lightly sweet", 1m),
            ]),
        new(Guid.Parse("0b8f7a52-6c1d-4e5a-9a43-5c2f0d1e7a02"), "burger-yard", "Burger Yard", "Burgers",
            "Cheeseburgers, crispy chicken burgers, loaded fries and shakes.", "+85510900002", 11.5552, 104.9248, "10:00", "23:00", null,
            [
                new("classic", "Classic Cheeseburger", "Beef patty, cheddar, pickles", 5.5m, true,
                    AddOns: [new("Extra cheese", 0.75m), new("Bacon", 1m), new("No pickles", 0)]),
                new("chicken", "Crispy Chicken Burger", "Buttermilk chicken, slaw", 5m),
                new("fries", "Loaded Fries", "Cheese sauce, spring onion", 2.5m),
                new("shake", "Vanilla Milkshake", "Thick and creamy", 2.25m),
            ]),
        new(Guid.Parse("0b8f7a52-6c1d-4e5a-9a43-5c2f0d1e7a03"), "rice-bowl", "Rice & Co.", "Rice dishes",
            "Grilled pork rice, fried rice and curries. Open for breakfast and lunch.", "+85510900003", 11.5449, 104.9165, "06:00", "14:00",
            new("freeDelivery"),
            [
                new("pork-rice", "Grilled Pork Rice", "Charcoal pork, pickles, egg", 2.5m, true, AddOns: [new("Fried egg", 0.5m), new("Extra pork", 1m)]),
                new("fried-rice", "Shrimp Fried Rice", "Wok-fried with garlic", 3.25m, AddOns: Spice),
                new("curry", "Chicken Curry Rice", "Mild coconut curry", 3.5m),
                new("coconut", "Fresh Coconut", "Served chilled", 1.25m),
            ]),
        new(Guid.Parse("0b8f7a52-6c1d-4e5a-9a43-5c2f0d1e7a04"), "pizza-lab", "Pizza Lab", "Pizza",
            "Stone-baked pizza in three sizes, and garlic bread.", "+85510900004", 11.5603, 104.9302, "11:00", "23:30", null,
            [
                new("margherita", "Margherita", "Tomato, mozzarella, basil", 7m, true, [new("10 inch", 7m), new("12 inch", 9m), new("14 inch", 11m)]),
                new("pepperoni", "Pepperoni", "Double pepperoni, oregano", 8m, Sizes: [new("10 inch", 8m), new("12 inch", 10m), new("14 inch", 12m)]),
                new("garlic-bread", "Garlic Bread", "Toasted, herb butter", 2m),
            ]),
        new(Guid.Parse("0b8f7a52-6c1d-4e5a-9a43-5c2f0d1e7a05"), "sweet-spot", "The Sweet Spot", "Desserts & Drinks",
            "Bubble tea, cupcakes and mango sticky rice.", "+85510900005", 11.5498, 104.9281, "09:00", "22:00",
            new("buyGetFree", Buy: 2, Free: 1),
            [
                new("bubble-tea", "Brown Sugar Bubble Tea", "Fresh milk, tapioca pearls. Full sugar unless you choose less.", 2.5m, true,
                    [new("Medium", 2.5m), new("Large", 3m)],
                    [new("Less sugar (50%)", 0, "Sugar"), new("No sugar", 0, "Sugar"), new("Extra pearls", 0.3m), new("Pudding", 0.5m)]),
                new("cupcake", "Chocolate Cupcake", "Ganache frosting", 1.75m),
                new("mango", "Mango Sticky Rice", "Coconut cream, ripe mango", 2.75m),
            ]),
        new(Guid.Parse("0b8f7a52-6c1d-4e5a-9a43-5c2f0d1e7a06"), "green-bowl", "Green Bowl", "Healthy",
            "Salads, poke bowls and smoothies with no added sugar.", "+85510900006", 11.5627, 104.9225, "07:30", "20:00", null,
            [
                new("salad", "Chicken Caesar Salad", "Romaine, parmesan, croutons", 4.5m, true, AddOns: [new("Extra chicken", 1.5m), new("Boiled egg", 0.5m)]),
                new("poke", "Salmon Poke Bowl", "Rice, avocado, edamame", 6.5m),
                new("smoothie", "Berry Smoothie", "No added sugar", 2.75m),
            ]),
    ];

    /// <summary>Stock for each size variant. Variants always track stock, so give them plenty.</summary>
    public const int VariantStock = 10000;

    /// <summary>A stable ID for a seeded row, so re-running the seeder finds what it created.</summary>
    internal static Guid StableId(string name)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes("grab-sample-catalog:" + name))[..16];
        bytes[7] = (byte)((bytes[7] & 0x0F) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes);
    }

    public static string Hours(Store s) =>
        string.Join("; ", new[] { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" }.Select(day => $"{day} {s.Open}-{s.Close}"));

    public record Result(int Created, int Skipped, List<string> Problems);

    /// <summary>
    /// Creates every missing store. Owner accounts get <paramref name="ownerPassword"/> when it is set (12-128 characters),
    /// otherwise a random password nobody knows. Photos are read from <paramref name="imageDirectory"/>.
    /// </summary>
    public static async Task<Result> Seed(GrabDbContext db, IPasswordHasher<User> hasher, string? ownerPassword, string imageDirectory, CancellationToken ct)
    {
        if (ownerPassword is not null && ownerPassword.Length is < 12 or > 128) ownerPassword = null;
        int created = 0, skipped = 0;
        var problems = new List<string>();
        foreach (var store in Stores)
        {
            var ownerId = StableId("owner:" + store.Slug);
            if (await db.Merchants.AnyAsync(m => m.Id == store.Id, ct))
            {
                // The store exists: only make a newly configured owner password usable.
                if (ownerPassword is not null && await db.Users.SingleOrDefaultAsync(u => u.Id == ownerId, ct) is { } existing
                    && hasher.VerifyHashedPassword(existing, existing.PasswordHash, ownerPassword) == PasswordVerificationResult.Failed)
                {
                    existing.PasswordHash = hasher.HashPassword(existing, ownerPassword);
                    await db.SaveChangesAsync(ct);
                }
                skipped++;
                continue;
            }
            if (await db.Users.AnyAsync(u => u.PhoneNumber == store.Phone && u.Id != ownerId, ct))
            {
                problems.Add($"{store.Name}: phone {store.Phone} already belongs to another account.");
                skipped++;
                continue;
            }
            try
            {
                Add(db, hasher, store, ownerId, await db.Users.AnyAsync(u => u.Id == ownerId, ct), ownerPassword, imageDirectory, problems);
                await db.SaveChangesAsync(ct);
                created++;
            }
            catch (DbUpdateException e)
            {
                // Another API instance seeded the same store at the same moment.
                problems.Add($"{store.Name}: {e.GetBaseException().Message}");
                db.ChangeTracker.Clear();
                skipped++;
            }
        }
        return new(created, skipped, problems);
    }

    private static void Add(GrabDbContext db, IPasswordHasher<User> hasher, Store store, Guid ownerId, bool ownerExists, string? ownerPassword, string imageDirectory, List<string> problems)
    {
        if (!ownerExists)
        {
            var owner = new User { Id = ownerId, FullName = store.Name, PhoneNumber = store.Phone, Role = Role.Merchant };
            owner.PasswordHash = hasher.HashPassword(owner, ownerPassword ?? Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
            db.Users.Add(owner);
        }
        var merchant = new Merchant
        {
            Id = store.Id, UserId = ownerId, Service = MerchantServiceKind.GrabFood, Approval = "Approved",
            ApprovalNote = "Sample restaurant", BusinessName = store.Name, OwnerName = store.Name, ContactPhone = store.Phone,
            Address = "Central Phnom Penh", City = "Phnom Penh", Category = store.Cuisine, Description = store.Description,
            PickupLatitude = store.Latitude, PickupLongitude = store.Longitude, OpeningHours = Hours(store),
        };
        db.Merchants.Add(merchant);
        // Popular dishes are newest, so they lead the storefront and become the store's cover photo.
        var clock = DateTimeOffset.UtcNow.AddMinutes(-store.Items.Length);
        foreach (var item in store.Items.OrderBy(i => i.Popular).ThenByDescending(i => Array.IndexOf(store.Items, i)))
        {
            clock = clock.AddMinutes(1);
            var path = Path.Combine(imageDirectory, $"{store.Slug}-{item.Slug}.jpg");
            if (!File.Exists(path) || new FileInfo(path).Length > MerchantService.MaxImageBytes)
            {
                problems.Add($"{store.Name}: photo {Path.GetFileName(path)} is missing, so {item.Name} was not added.");
                continue;
            }
            var key = $"{store.Slug}/{item.Slug}";
            var image = new MerchantImage { Id = StableId("image:" + key), MerchantId = store.Id, ContentType = "image/jpeg", Data = File.ReadAllBytes(path) };
            db.MerchantImages.Add(image);
            var addOns = item.AddOns?.Select(a => new ProductAddOn(StableId($"addon:{key}/{a.Name}"), a.Name, a.Price, a.Group)).ToList() ?? [];
            var listing = new MerchantListing
            {
                Id = StableId("listing:" + key), MerchantId = store.Id, Title = item.Name, Description = item.Description,
                Price = item.Sizes?.Min(v => v.Price) ?? item.Price, ImageId = image.Id, IsPublished = true,
                ShowInSlideshow = item.Popular, AddOnsJson = ProductOptions.Snapshot(addOns), UpdatedAt = clock,
            };
            foreach (var size in item.Sizes ?? [])
                listing.Choices.Add(new ProductChoice { Id = StableId($"choice:{key}/{size.Name}"), ListingId = listing.Id, Name = size.Name, Price = size.Price, Stock = VariantStock });
            db.MerchantListings.Add(listing);
        }
        if (store.Deal is { } deal)
            db.Promotions.Add(new Promotion
            {
                Id = StableId("promotion:" + store.Slug), StoreId = store.Id.ToString(), Kind = deal.Kind, Value = deal.Value,
                FirstOrderOnly = deal.FirstOrderOnly, BuyQuantity = deal.Buy, FreeQuantity = deal.Free,
                Name = deal.Kind switch
                {
                    "percent" => $"{store.Name} · {deal.Value:0}% off{(deal.FirstOrderOnly ? " first order" : "")}",
                    "freeDelivery" => $"{store.Name} · Free delivery",
                    _ => $"{store.Name} · Buy {deal.Buy} get {deal.Free}",
                },
            });
    }
}

/// <summary>Seeds the sample restaurants once at startup when SampleCatalog:SeedOnStartup is true (default: Development only).</summary>
public sealed class SampleCatalogSeeder(IServiceScopeFactory scopes, IConfiguration config, IHostEnvironment env, ILogger<SampleCatalogSeeder> logger) : BackgroundService
{
    public static string ImageDirectory => Path.Combine(AppContext.BaseDirectory, "SeedData", "images");

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!config.GetValue("SampleCatalog:SeedOnStartup", env.IsDevelopment())) return;
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<GrabDbContext>();
            if ((await db.Database.GetPendingMigrationsAsync(ct)).Any())
            {
                logger.LogWarning("Sample restaurants were not seeded: apply the database migrations first (dotnet ef database update).");
                return;
            }
            var result = await SampleCatalog.Seed(db, scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>(),
                config["SampleCatalog:OwnerPassword"], ImageDirectory, ct);
            if (result.Created > 0) logger.LogInformation("Seeded {Count} sample restaurants.", result.Created);
            foreach (var problem in result.Problems) logger.LogWarning("Sample catalog: {Problem}", problem);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception e)
        {
            logger.LogWarning(e, "Sample restaurants were not seeded. The API keeps running without them.");
        }
    }
}

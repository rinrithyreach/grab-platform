using Grab.Api.Data;
using Grab.Api.DTOs;
using Grab.Api.Middleware;
using Grab.Api.Models;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;

namespace Grab.Api.Services;

public partial class MerchantService(GrabDbContext db)
{
    public const int MaxImageBytes = 2 * 1024 * 1024;
    public static string ImageUrl(Guid id) => $"/api/merchant-images/{id}";

    private static string Text(string? value, int min, int max, string field)
    {
        var text = value?.Trim() ?? "";
        if (text.Length < min || text.Length > max || text.Any(c => char.IsControl(c) && c is not '\n' and not '\r'))
            throw new ApiException(400, $"{field} must contain {min}–{max} characters.");
        return text;
    }

    private static string RideWorkingHours(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        if (value.Length > 200) throw new ApiException(400, "Working hours must contain at most 200 characters.");
        string[] days = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];
        var shifts = new Dictionary<string, string>();
        foreach (var part in value.Split(';'))
        {
            var match = Regex.Match(part.Trim(), @"^(?<day>Mon|Tue|Wed|Thu|Fri|Sat|Sun) (?<start>(?:[01]\d|2[0-3]):[0-5]\d)-(?<end>(?:[01]\d|2[0-3]):[0-5]\d)$");
            if (!match.Success || match.Groups["start"].Value == match.Groups["end"].Value
                || !shifts.TryAdd(match.Groups["day"].Value, match.Value))
                throw new ApiException(400, "Choose each working day once and enter different start and end times in HH:mm format.");
        }
        return string.Join("; ", days.Where(shifts.ContainsKey).Select(day => shifts[day]));
    }

    public static void ApplyProfile(Merchant merchant, MerchantProfileRequest r)
    {
        if (!Enum.IsDefined(r.Service)) throw new ApiException(400, "Choose GrabRide, GrabFood or GrabExpress.");
        merchant.Service = r.Service;
        merchant.OwnerName = Text(r.OwnerName, 2, 120, "Owner name");
        merchant.ContactPhone = PhoneNumbers.Normalize(r.ContactPhone) ?? throw new ApiException(400, "Enter a valid public contact phone number.");
        if (r.Service == MerchantServiceKind.GrabRide)
        {
            if (r.VehicleType.HasValue && !Enum.IsDefined(r.VehicleType.Value))
                throw new ApiException(400, "Choose Motorcycle, Rickshaw or Classic.");
            var vehicleType = r.VehicleType ?? (Enum.TryParse<RideVehicleType>(merchant.Category, out var current)
                && Enum.IsDefined(current) ? current : RideVehicleType.Motorcycle);
            var plate = Text(r.MotorcycleLicensePlate, 2, 30, "Vehicle license plate");
            if (plate.Any(char.IsControl)) throw new ApiException(400, "Enter a vehicle license plate without control characters.");
            merchant.MotorcycleLicensePlate = plate.ToUpperInvariant();
            merchant.BusinessName = merchant.OwnerName;
            merchant.Address = Text(r.Address, 2, 300, "Location");
            merchant.Email = null;
            merchant.City = "";
            merchant.Category = vehicleType.ToString();
            merchant.Description = "";
            merchant.OpeningHours = RideWorkingHours(r.OpeningHours);
            return;
        }
        if (r.VehicleType.HasValue) throw new ApiException(400, "Vehicle type applies only to GrabRide partners.");
        merchant.MotorcycleLicensePlate = null;
        merchant.BusinessName = Text(r.BusinessName, 2, 120, "Business name");
        merchant.Email = string.IsNullOrWhiteSpace(r.Email) ? null : r.Email.Trim();
        var address = Text(r.Address, 5, 300, "Business address");
        if (merchant.Address != address)
        {
            merchant.PickupLatitude = null;
            merchant.PickupLongitude = null;
        }
        merchant.Address = address;
        merchant.City = Text(r.City, 2, 100, "City");
        merchant.Category = r.Service == MerchantServiceKind.GrabFood && string.IsNullOrWhiteSpace(r.Category)
            ? string.IsNullOrWhiteSpace(merchant.Category) ? "Food" : merchant.Category
            : Text(r.Category, 2, 100, "Category");
        merchant.Description = Text(r.Description, 10, 1500, "Business description");
        merchant.OpeningHours = string.IsNullOrWhiteSpace(r.OpeningHours)
            ? "" : Text(r.OpeningHours, 3, 200, "Opening hours");
    }

    private async Task<Merchant> Mine(Guid userId, CancellationToken ct) =>
        await db.Merchants.SingleOrDefaultAsync(x => x.UserId == userId, ct)
        ?? throw new ApiException(404, "Merchant profile was not found.");

    public static MerchantPublicDto PublicProfile(Merchant m)
    {
        var pickup = FoodDelivery.Pickup(m);
        return new(m.Id, m.Service, m.BusinessName,
            m.ContactPhone, m.Email, m.Address, m.City, m.Category, m.Description, m.OpeningHours,
            !(m.PausedUntil > DateTimeOffset.UtcNow) && BusinessHours.Open(m.OpeningHours, DateTimeOffset.UtcNow), m.PausedUntil > DateTimeOffset.UtcNow ? m.PausedUntil : null,
            pickup.Latitude, pickup.Longitude);
    }
    private static MerchantProfileDto Profile(Merchant m)
    {
        var pickup = FoodDelivery.Pickup(m);
        return new(m.Id, m.Service, m.BusinessName,
            m.OwnerName, m.ContactPhone, m.Email, m.Address, m.City, m.Category, m.Description, m.OpeningHours, m.MotorcycleLicensePlate,
            m.Service == MerchantServiceKind.GrabRide && Enum.TryParse<RideVehicleType>(m.Category, out var type) ? type : null, m.Approval, m.ApprovalNote, m.CourierVehicle, m.PausedUntil,
            pickup.Latitude, pickup.Longitude);
    }
    private static List<ChoiceView> Options(MerchantListing l) => l.Choices.OrderBy(v => v.Name)
        .Select(v => new ChoiceView(v.Id, v.Name, v.Price, v.Stock)).ToList();
    private static List<Guid> Gallery(MerchantListing l) => l.Gallery?.Split(',').Select(Guid.Parse).ToList() ?? [];
    private static MerchantListingDto Listing(MerchantListing l) => new(l.Id, l.Title, l.Description,
        l.Price, l.ImageId, ImageUrl(l.ImageId), l.IsPublished, l.ShowInSlideshow, l.UpdatedAt, l.CategoryId, l.Stock, Options(l), Gallery(l), ProductOptions.Read(l.AddOnsJson), l.LowStockThreshold);
    private static MerchantOfferDto Offer(MerchantListing l) => new(l.Id, l.Title, l.Description,
        l.Price, ImageUrl(l.ImageId), PublicProfile(l.Merchant), l.CategoryId, l.Stock, Options(l), Gallery(l), ProductOptions.Read(l.AddOnsJson));

    public async Task<MerchantDashboardDto> Dashboard(Guid userId, CancellationToken ct)
    {
        var merchant = await Mine(userId, ct);
        if (merchant.Service == MerchantServiceKind.GrabRide) return new(Profile(merchant), []);
        var listings = await db.MerchantListings.AsNoTracking().Include(l => l.Choices).Where(x => x.MerchantId == merchant.Id)
            .OrderByDescending(x => x.UpdatedAt).ToListAsync(ct);
        return new(Profile(merchant), listings.Select(Listing).ToList());
    }

    public async Task<MerchantSalesDto> Sales(Guid userId, int days, CancellationToken ct)
    {
        if (days is not (1 or 7 or 30)) throw new ApiException(400, "Choose 1, 7 or 30 days.");
        var merchant = await Mine(userId, ct);
        if (merchant.Service == MerchantServiceKind.GrabRide)
            throw new ApiException(403, "Sales reports are available to product merchants.");

        // Delivered is terminal, so UpdatedAt is the delivery time. Calendar days use Phnom Penh time.
        var offset = TimeSpan.FromHours(7);
        var tomorrow = new DateTimeOffset(DateTimeOffset.UtcNow.ToOffset(offset).Date.AddDays(1), offset);
        var start = tomorrow.AddDays(-days);
        var orders = await db.MerchantOrders.AsNoTracking()
            .Where(o => o.MerchantId == merchant.Id && o.Status == MerchantOrderStatus.Delivered && (o.Refund == null || o.Refund.Status != "Approved" || o.Refund.Amount != null)
                && o.UpdatedAt >= start && o.UpdatedAt < tomorrow)
            .Select(o => new { o.UpdatedAt, Net = o.Total - o.DeliveryFee - (o.Refund != null && o.Refund.Status=="Approved" ? o.Refund.Amount ?? 0 : 0), Discounts = o.Discount + o.CodeDiscount,
                Items = o.Items.Where(i=>o.Refund==null || o.Refund.Status!="Approved" || o.Refund.LineId!=i.Id).Select(i => new { i.ListingId, i.Title, i.Quantity, i.UnitPrice }).ToList() })
            .ToListAsync(ct);
        var byDate = orders.ToLookup(o => DateOnly.FromDateTime(o.UpdatedAt.ToOffset(offset).Date));
        var daily = Enumerable.Range(0, days).Select(i => DateOnly.FromDateTime(start.Date.AddDays(i)))
            .Select(date => new SalesDay(date, byDate[date].Count(), byDate[date].Sum(o => o.Net))).ToList();
        var products = orders.OrderByDescending(o => o.UpdatedAt).SelectMany(o => o.Items)
            .GroupBy(i => i.ListingId)
            .Select(g => new ProductSales(g.Key, g.First().Title, g.Sum(i => i.Quantity), g.Sum(i => i.UnitPrice * i.Quantity)))
            .OrderByDescending(p => p.Units).ThenByDescending(p => p.GrossSales).ThenBy(p => p.Title).ToList();
        return new(daily, products, orders.Sum(o => o.Discounts));
    }

    public async Task<MerchantProfileDto> UpdateProfile(Guid userId, MerchantProfileRequest r, CancellationToken ct)
    {
        var merchant = await Mine(userId, ct);
        if (r.Service != merchant.Service)
            throw new ApiException(400, "Your merchant account can only use the service chosen at registration.");
        ApplyProfile(merchant, r);
        await db.SaveChangesAsync(ct);
        return Profile(merchant);
    }

    public async Task<MerchantImageDto> Upload(Guid userId, IFormFile file, CancellationToken ct)
    {
        var merchant = await Mine(userId, ct);
        if (merchant.Service == MerchantServiceKind.GrabRide)
            throw new ApiException(400, "GrabRide partners manage working days and hours instead of listings.");
        if (await db.MerchantImages.CountAsync(x => x.MerchantId == merchant.Id, ct) >= 200)
            throw new ApiException(409, "The limit of 200 uploaded images has been reached.");
        var image = await ReadImage(merchant.Id, file, ct);
        db.MerchantImages.Add(image);
        await db.SaveChangesAsync(ct);
        return new(image.Id, ImageUrl(image.Id));
    }

    internal static async Task<MerchantImage> ReadImage(Guid merchantId, IFormFile file, CancellationToken ct)
    {
        if (file.Length is < 12 or > MaxImageBytes) throw new ApiException(400, "Choose a JPG, PNG or WebP image up to 2 MB.");
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();
        // Derive the served MIME type from the file bytes, never its extension or supplied MIME type.
        var mime = bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ? "image/png"
            : bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255 ? "image/jpeg"
            : bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) && bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8) ? "image/webp" : null;
        if (mime is null) throw new ApiException(400, "Only JPG, PNG and WebP image files are supported.");
        return new MerchantImage { MerchantId = merchantId, Data = bytes, ContentType = mime };
    }

    // A receipt stores the product and variant together, including the separator.
    internal static void ValidateReceiptTitles(MerchantListing listing)
    {
        if (listing.Choices.Any(c => ReceiptTitle(listing.Title, c.Name).Length > OrderLimits.MaxReceiptTitle))
            throw new ApiException(400, "Shorten the product or variant name so the combined order title fits 120 characters.");
    }

    internal static string ReceiptTitle(string title, string variant) => $"{title} · {variant}";

    public async Task<MerchantListingDto> SaveListing(Guid userId, Guid? id, MerchantListingRequest r, CancellationToken ct)
    {
        var merchant = await Mine(userId, ct);
        if (merchant.Service == MerchantServiceKind.GrabRide)
            throw new ApiException(400, "GrabRide partners manage working days and hours instead of listings.");
        if (r.IsPublished && merchant.Approval != "Approved")
            throw new ApiException(409, "Wait for approval before publishing listings.");
        var listing = id.HasValue
            ? await db.MerchantListings.Include(l => l.Choices).SingleOrDefaultAsync(x => x.Id == id && x.MerchantId == merchant.Id, ct)
                ?? throw new ApiException(404, "Listing was not found.")
            : new MerchantListing { MerchantId = merchant.Id };
        if (!id.HasValue && await db.MerchantListings.CountAsync(x => x.MerchantId == merchant.Id, ct) >= 100)
            throw new ApiException(409, "The limit of 100 listings has been reached. Edit an existing listing.");
        if (!await db.MerchantImages.AnyAsync(x => x.Id == r.ImageId && x.MerchantId == merchant.Id, ct))
            throw new ApiException(400, "Upload an image for this merchant before saving the listing.");
        listing.Title = Text(r.Title, 2, 120, "Listing title");
        listing.Description = Text(r.Description, 10, 1500, "Listing description");
        if (r.Price is < 0.01m or > 999999.99m || decimal.Round(r.Price, 2) != r.Price)
            throw new ApiException(400, "Enter a USD price between 0.01 and 999999.99 with at most two decimal places.");
        if (r.AddOns != null) listing.AddOnsJson = ProductOptions.Save(r.AddOns, listing.AddOnsJson);
        if (r.LowStockThreshold.HasValue) listing.LowStockThreshold = r.LowStockThreshold.Value;
        if (r.Gallery is { } photos)
        {
            if (photos.Count > 5 || photos.Contains(r.ImageId) ||
                await db.MerchantImages.CountAsync(i => i.MerchantId == merchant.Id && photos.Contains(i.Id), ct) != photos.Count)
                throw new ApiException(400,"Choose up to five distinct extra photos from this store.");
            listing.Gallery = photos.Count == 0 ? null : string.Join(",",photos);
        }
        if (r.Choices is { } choices)
        {
            if (choices.Count > 12 || choices.Any(c => c == null || c.Name == null) ||
                choices.Select(c => c.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != choices.Count)
                throw new ApiException(400,"Choose up to twelve distinct variants.");
            var previous = listing.Choices.ToDictionary(c => c.Id);
            foreach (var c in choices)
            {
                var name = Text(c.Name,1,45,"Variant name");
                if (c.Stock is < 0 or > 1000000 ||
                    c.Price is < 0.01m or > 999999.99m || decimal.Round(c.Price,2) != c.Price)
                    throw new ApiException(400,"Review the variant name, stock and price.");
                ProductChoice variant;
                if (c.Id is Guid variantId)
                {
                    if (!previous.Remove(variantId, out var found) || c.OriginalStock != found.Stock)
                        throw new ApiException(409,"Variant stock changed. Reopen this product.");
                    variant = found;
                }
                else
                {
                    variant = new ProductChoice { ListingId = listing.Id };
                    listing.Choices.Add(variant);
                    db.Choices.Add(variant);
                }
                variant.Name = name;
                variant.Price = c.Price;
                variant.Stock = c.Stock;
            }
            var removed = previous.Keys.ToList();
            if (removed.Count > 0 && await db.MerchantOrders.AnyAsync(o => o.MerchantId == merchant.Id &&
                (o.Status == MerchantOrderStatus.Pending || o.Status == MerchantOrderStatus.Accepted || o.Status == MerchantOrderStatus.OnTheWay)
                && o.Items.Any(i => i.ChoiceId.HasValue && removed.Contains(i.ChoiceId.Value)),ct))
                throw new ApiException(409,"Complete open orders before removing their variants.");
            foreach (var v in previous.Values) { listing.Choices.Remove(v); db.Choices.Remove(v); }
        }
        ValidateReceiptTitles(listing);
        listing.Price = r.Price;
        if (r.Stock.HasValue || r.OriginalStock.HasValue)
        {
            if (listing.Stock != r.OriginalStock)
                throw new ApiException(409, "Stock changed. Close the editor and reopen the listing to review availability.");
            if (r.Stock is null && await db.MerchantOrders.AnyAsync(o => o.MerchantId == merchant.Id
                && (o.Status == MerchantOrderStatus.Pending || o.Status == MerchantOrderStatus.Accepted || o.Status == MerchantOrderStatus.OnTheWay)
                && o.Items.Any(i => i.ListingId == listing.Id && i.StockReserved), ct))
                throw new ApiException(409, "Finish open orders for this product before disabling stock tracking.");
            listing.Stock = r.Stock;
        }
        await CategoryService.ValidateAssignment(db, r.CategoryId, merchant.Service, ct);
        listing.CategoryId = r.CategoryId;
        listing.ImageId = r.ImageId;
        listing.IsPublished = r.IsPublished;
        listing.ShowInSlideshow = r.ShowInSlideshow;
        listing.UpdatedAt = DateTimeOffset.UtcNow;
        if (!id.HasValue) db.MerchantListings.Add(listing);
        await db.SaveChangesAsync(ct);
        return Listing(listing);
    }

    public async Task<List<MerchantOfferDto>> Offers(MerchantServiceKind? service, int page, CancellationToken ct, Guid? categoryId = null, string? search = null)
    {
        if (page < 1 || page > 10000 || (service.HasValue && !Enum.IsDefined(service.Value)))
            throw new ApiException(400, "Invalid service or page.");
        var query = db.MerchantListings.AsNoTracking().Include(l => l.Choices).Include(x => x.Merchant).Where(x => x.IsPublished && x.Merchant.Approval == "Approved" && x.Merchant.Service != MerchantServiceKind.GrabRide
            && db.Users.Any(u => u.Id == x.Merchant.UserId && u.IsActive));
        if (search?.Length > 120) throw new ApiException(400, "Search up to 120 characters.");
        foreach (var term in (search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var word = term;
            query = query.Where(l => l.Title.Contains(word) || l.Description.Contains(word)
                || l.Merchant.BusinessName.Contains(word) || (l.Category != null &&
                    (l.Category.Name.Contains(word) || (l.Category.KhmerName != null && l.Category.KhmerName.Contains(word)))));
        }
        if (service.HasValue) query = query.Where(x => x.Merchant.Service == service);
        if (categoryId.HasValue)
        {
            if (!await db.ProductCategories.AnyAsync(x => x.Id == categoryId && (service == null || x.Service == service), ct))
                throw new ApiException(400, "Choose a category belonging to the selected service.");
            query = query.Where(x => x.CategoryId == categoryId || (x.Category != null && x.Category.ParentId == categoryId));
        }
        var rows = await query.OrderByDescending(x => x.UpdatedAt).ThenBy(x => x.Id).Skip((page - 1) * 24).Take(24).ToListAsync(ct);
        return rows.Select(Offer).ToList();
    }

    public async Task<List<RideMerchantAreaDto>> RideAreas(int page, CancellationToken ct)
    {
        if (page < 1 || page > 10000) throw new ApiException(400, "Invalid page.");
        return await db.Merchants.AsNoTracking()
            .Where(m => m.Approval == "Approved" && m.Service == MerchantServiceKind.GrabRide && db.Users.Any(u => u.Id == m.UserId && u.Role == Role.Merchant && u.IsActive))
            .OrderBy(m => m.CreatedAt).ThenBy(m => m.Id).Skip((page - 1) * 100).Take(100)
            .Select(m => new RideMerchantAreaDto(m.Id, m.BusinessName, m.Address, m.OpeningHours,
                m.Category == "Rickshaw" ? RideVehicleType.Rickshaw : m.Category == "Classic" ? RideVehicleType.Classic : RideVehicleType.Motorcycle)).ToListAsync(ct);
    }

    /// <summary>Published products at approved stores, in the order asked for; unknown or hidden IDs are left out.</summary>
    public async Task<List<MerchantOfferDto>> OffersById(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        var rows = await db.MerchantListings.AsNoTracking().Include(l => l.Choices).Include(x => x.Merchant)
            .Where(x => ids.Contains(x.Id) && x.IsPublished && x.Merchant.Approval == "Approved" && x.Merchant.Service != MerchantServiceKind.GrabRide
                && db.Users.Any(u => u.Id == x.Merchant.UserId && u.IsActive)).ToDictionaryAsync(x => x.Id, ct);
        return ids.Distinct().Where(rows.ContainsKey).Select(id => Offer(rows[id])).ToList();
    }

    /// <summary>Approved stores with at least one published listing, for browsing by store rather than by product.</summary>
    public async Task<List<MerchantStoreDto>> Stores(MerchantServiceKind? service, CancellationToken ct)
    {
        if (service is MerchantServiceKind.GrabRide || (service.HasValue && !Enum.IsDefined(service.Value)))
            throw new ApiException(400, "Choose GrabFood or GrabExpress.");
        var merchants = await db.Merchants.AsNoTracking()
            .Where(m => m.Approval == "Approved" && m.Service != MerchantServiceKind.GrabRide && (service == null || m.Service == service)
                && db.Users.Any(u => u.Id == m.UserId && u.IsActive) && db.MerchantListings.Any(l => l.MerchantId == m.Id && l.IsPublished))
            .OrderBy(m => m.CreatedAt).ThenBy(m => m.Id).Take(200).ToListAsync(ct);
        var ids = merchants.Select(m => m.Id).ToList();
        var listings = (await db.MerchantListings.AsNoTracking().Where(l => ids.Contains(l.MerchantId) && l.IsPublished)
            .Select(l => new { l.MerchantId, l.ImageId, l.Price, l.ShowInSlideshow, l.UpdatedAt }).ToListAsync(ct))
            .ToLookup(l => l.MerchantId);
        var ratings = await db.MerchantFeedback.AsNoTracking().Where(f => ids.Contains(f.MerchantId) && !f.IsHidden)
            .GroupBy(f => f.MerchantId).Select(g => new { g.Key, Average = g.Average(f => (double)f.Rating), Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, ct);
        var now = DateTimeOffset.UtcNow;
        var keys = ids.Select(id => id.ToString()).ToList();
        var promotions = (await db.Promotions.AsNoTracking().Where(p => p.IsActive && p.Code == null && p.ProductId == null && p.StoreId != null
                && keys.Contains(p.StoreId) && (p.StartsAt == null || p.StartsAt <= now) && (p.EndsAt == null || p.EndsAt > now)).ToListAsync(ct))
            .ToLookup(p => p.StoreId!);
        return merchants.Select(m =>
        {
            var rows = listings[m.Id].OrderByDescending(l => l.ShowInSlideshow).ThenByDescending(l => l.UpdatedAt).ToList();
            var rating = ratings.GetValueOrDefault(m.Id);
            return new MerchantStoreDto(PublicProfile(m), ImageUrl(rows[0].ImageId), rows.Count, rows.Min(l => l.Price),
                rating is null ? null : Math.Round(rating.Average, 1), rating?.Count ?? 0,
                promotions[m.Id.ToString()].Select(p => new StorePromotionDto(p.Kind, p.Value, p.BuyQuantity, p.FreeQuantity, p.FirstOrderOnly, p.MinSubtotal)).ToList());
        }).ToList();
    }

    public async Task<MerchantStorefrontDto> Storefront(Guid id, CancellationToken ct)
    {
        var merchant = await db.Merchants.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.Approval == "Approved" && db.Users.Any(u => u.Id == x.UserId && u.IsActive), ct)
            ?? throw new ApiException(404, "This merchant is not available.");
        if (merchant.Service == MerchantServiceKind.GrabRide) throw new ApiException(404, "GrabRide partners do not have listings.");
        var rows = await db.MerchantListings.AsNoTracking().Include(l => l.Choices).Include(x => x.Merchant)
            .Where(x => x.MerchantId == id && x.IsPublished).OrderByDescending(x => x.UpdatedAt).ToListAsync(ct);
        if (rows.Count == 0) throw new ApiException(404, "This merchant has no published listings yet.");
        return new(PublicProfile(merchant), rows.Select(Offer).ToList());
    }

    public async Task<List<BannerDto>> Banners(CancellationToken ct)
    {
        var rows = await db.MerchantListings.AsNoTracking().Include(x => x.Merchant)
            .Where(x => x.Merchant.Approval == "Approved" && x.IsPublished && x.ShowInSlideshow && x.Merchant.Service != MerchantServiceKind.GrabRide
                && db.Users.Any(u => u.Id == x.Merchant.UserId && u.IsActive)).OrderByDescending(x => x.UpdatedAt).ThenBy(x => x.Id).Take(12).ToListAsync(ct);
        return rows.Select(x => new BannerDto(x.Id, ImageUrl(x.ImageId), x.Title,
            $"{x.Merchant.BusinessName} · {x.Merchant.Service} · {(x.Merchant.Service == MerchantServiceKind.GrabRide ? x.Merchant.Address : x.Merchant.City)} · ${x.Price:0.00}", $"/partners/{x.MerchantId}")).ToList();
    }
}

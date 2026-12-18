using System.Security.Cryptography;
using System.Text;
using Grab.Api.Data;
using Grab.Api.DTOs;
using Grab.Api.Middleware;
using Grab.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Services;

/// <summary>
/// Customer orders for merchant listings. Prices always come from the database at
/// checkout, never from the browser, and are copied onto the order lines.
/// </summary>
public class OrderService(GrabDbContext db, PlatformSettingsService platform, PromotionService promotions, WalletService wallet, ArrivalForecast forecast)
{
    private const int PageSize = 20;

    // Which status each side may move an order to, from which current status.
    private static readonly Dictionary<MerchantOrderStatus, MerchantOrderStatus[]> MerchantMoves = new()
    {
        [MerchantOrderStatus.Pending] = [MerchantOrderStatus.Accepted, MerchantOrderStatus.Rejected],
        // Rejected after acceptance means the store cancelled the order (e.g. sold out, no rider).
        [MerchantOrderStatus.Accepted] = [MerchantOrderStatus.OnTheWay, MerchantOrderStatus.Rejected],
        [MerchantOrderStatus.OnTheWay] = [MerchantOrderStatus.Delivered, MerchantOrderStatus.Rejected],
    };

    internal static string Address(string? value)
    {
        var text = value?.Trim() ?? "";
        // Same rule as the checkout form: a real address has letters and numbers (Khmer included).
        if (text.Length is < 5 or > 300 || !text.Any(char.IsLetter) || !text.Any(char.IsDigit) || text.Any(char.IsControl))
            throw new ApiException(400, "Enter a full delivery address with both letters and numbers (e.g. House 12, St. 271).");
        return text;
    }

    private static string Note(string? value)
    {
        var text = value?.Trim() ?? "";
        if (text.Length > 500 || text.Any(c => char.IsControl(c) && c is not '\n' and not '\r'))
            throw new ApiException(400, "The note must contain at most 500 characters.");
        return text;
    }

    private static MerchantOrderDto Dto(MerchantOrder o, User? customer = null, bool owner = false) => new(
        o.Id, o.MerchantId, o.Merchant.BusinessName, o.Merchant.Service, o.Status, o.PaymentMethod,
        o.Items.Select(i=>ProductOptions.Receipt(i) with { LineId=i.Id }).ToList(),
        o.Subtotal, o.DeliveryFee, o.Total, o.DeliveryAddress, o.Note, o.CreatedAt, o.UpdatedAt,
        customer is null ? o.GuestName : string.IsNullOrWhiteSpace(customer.FullName) ? "Customer" : customer.FullName,
        customer?.PhoneNumber ?? o.GuestPhone, o.Discount, o.CodeDiscount, o.PromoCode,
        o.Currency, o.ExchangeRate, Currencies.ToKhr(o.Total, o.ExchangeRate), o.DriverRequested, o.DriverId,
        o.Status == MerchantOrderStatus.OnTheWay && o.DriverUpdatedAt is DateTimeOffset at
            && o.DriverLatitude is double lat && o.DriverLongitude is double lng ? new(lat, lng, null, at) : null,
        o.Refund?.Status, o.Refund?.Response, o.ScheduledFor, customer != null || o.CustomerId == null ? o.DeliveryIssue : null, o.PointsSpent,
        o.DistanceKm, o.EstimatedReadyAt, o.ReadyAt, o.EstimatedDeliveryAt,
        owner ? o.DeliveryPin : null, o.DeliveryPin != null, o.Expired, o.DeliveryLatitude, o.DeliveryLongitude, owner ? o.CheckoutId : null, o.Collect, o.PlanId, o.Refund?.Amount);

    private static void CheckPage(int page)
    {
        if (page is < 1 or > 10000) throw new ApiException(400, "Invalid page.");
    }

    public async Task<MerchantOrderDto> Place(Guid customerId, PlaceOrderRequest r, CancellationToken ct, Guid? planId = null)
    {
        // Different request IDs can arrive simultaneously. Hold the buyer row until
        // the order is committed so only one checkout can see an empty history.
        // BookingFilter already owns the transaction for retriable bookings.
        await using var transaction = db.Database.CurrentTransaction == null
            ? await db.Database.BeginTransactionAsync(ct) : null;
        await RequireCustomer(customerId, ct);
        var order = await Prepare(customerId, r, ct, planId: planId);
        if (order.PaymentMethod == OrderPaymentMethod.Wallet) await wallet.Debit(order, ct);
        db.PushNotices.Add(new PushNotice {UserId=order.Merchant.UserId,Title="New order",Path="/merchant"});
        db.MerchantOrders.Add(order);
        await db.SaveChangesAsync(ct);
        if (transaction != null) await transaction.CommitAsync(ct);
        return Dto(order, owner: true);
    }

    private async Task<List<MerchantOrder>> Baskets(Guid customerId, MultiCheckoutRequest request, bool reserve, CancellationToken ct)
    {
        if (request.Stores.Count is < 2 or > 4 || request.Stores.Any(s => s == null || s.MerchantId == Guid.Empty ||
                s.Items == null || (reserve && !s.ExpectedTotal.HasValue)) ||
            request.Stores.Select(s => s.MerchantId).Distinct().Count() != request.Stores.Count ||
            request.Stores.Sum(s => s.Items.Count) > OrderLimits.MaxLines)
            throw new ApiException(400, "Choose 2–4 distinct stores with up to 30 items and confirm each store total.");
        var address = reserve ? Address(request.DeliveryAddress) : "";
        var orders = new List<MerchantOrder>();
        foreach (var basket in request.Stores)
        {
            // Only the first basket can qualify for a first-purchase promotion, including during quoting.
            var order = await Build(customerId, basket.MerchantId, basket.Items, ct, null, reserve);
            FoodDelivery.Price(order, request.DeliveryLatitude, request.DeliveryLongitude);
            var price = await Price(orders.Count == 0 ? customerId : null, order, null, false, reserve, ct);
            if (reserve && price.Total != basket.ExpectedTotal)
                throw new ApiException(409, "A store total changed. Refresh prices before paying.");
            order.PaymentMethod = OrderPaymentMethod.Wallet;
            order.DeliveryAddress = address;
            order.Note = Note(request.Note);
            order.Discount = price.Discount;
            order.DeliveryFee = price.DeliveryFee;
            order.Total = price.Total;
            if (reserve && order.Merchant.Service == MerchantServiceKind.GrabFood)
            {
                order.DeliveryPin = FoodDelivery.NewPin();
                FoodDelivery.Plan(order, 20, order.CreatedAt);
            }
            orders.Add(order);
        }
        return orders;
    }

    public async Task<List<StoreQuote>> MultiQuote(Guid customerId, MultiCheckoutRequest request, CancellationToken ct) =>
        (await Baskets(customerId, request, false, ct)).Select(o => new StoreQuote(o.MerchantId, o.Merchant.BusinessName,
            o.Items.Select(ProductOptions.Receipt).ToList(), o.Subtotal, o.Discount, o.DeliveryFee, o.Total, o.DistanceKm)).ToList();

    public async Task<List<MerchantOrderDto>> PlaceMulti(Guid customerId, MultiCheckoutRequest request, CancellationToken ct)
    {
        await using var tx = db.Database.CurrentTransaction == null ? await db.Database.BeginTransactionAsync(ct) : null;
        await RequireCustomer(customerId, ct);
        var orders = await Baskets(customerId, request, true, ct);
        await wallet.DebitCheckout(customerId, orders, ct);
        foreach (var order in orders)
            db.PushNotices.Add(new PushNotice { UserId = order.Merchant.UserId, Title = "New order", Path = "/merchant" });
        db.MerchantOrders.AddRange(orders);
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
        return orders.Select(o => Dto(o, owner: true)).ToList();
    }

    public async Task<GuestOrderResponse> PlaceGuest(GuestOrderRequest r, CancellationToken ct)
    {
        if (r.Order.PaymentMethod == OrderPaymentMethod.Wallet) throw new ApiException(400, "Sign in to pay from a wallet.");
        var name = r.ContactName?.Trim() ?? "";
        if (name.Length is < 2 or > 120 || !name.Any(char.IsLetter) || name.Any(char.IsControl))
            throw new ApiException(400, "Enter the recipient's full name (2 to 120 characters).");
        var phone = PhoneNumbers.Normalize(r.ContactPhone)
            ?? throw new ApiException(400, "Enter a valid contact phone number.");
        var order = await Prepare(null, r.Order, ct);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        order.GuestName = name; order.GuestPhone = phone; order.GuestTokenHash = TokenHash(token);
        db.PushNotices.Add(new PushNotice {UserId=order.Merchant.UserId,Title="New order",Path="/merchant"});
        db.MerchantOrders.Add(order);
        await db.SaveChangesAsync(ct);
        return new(Dto(order), token);
    }

    private static string TokenHash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public async Task<MerchantOrderDto> GuestOrder(Guid id, string? token, bool cancel, CancellationToken ct)
    {
        // A receipt ID alone never grants access to guest contact details.
        if (token is null || token.Length != 64) throw new ApiException(404, "Order not found.");
        var hash = TokenHash(token);
        var order = await db.MerchantOrders.Include(x => x.Merchant).Include(x => x.Items)
            .SingleOrDefaultAsync(x => x.Id == id && x.CustomerId == null && x.GuestTokenHash == hash, ct)
            ?? throw new ApiException(404, "Order not found.");
        if (cancel)
        {
            if (order.Status != MerchantOrderStatus.Pending)
                throw new ApiException(409, "The store has already responded to this order, so it can no longer be cancelled.");
            order.Status = MerchantOrderStatus.Cancelled;
            await RestoreStock(order, ct);
            order.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        var arrivals = await forecast.Food([order], ct);
        return Dto(order) with { Arrival = arrivals.GetValueOrDefault(order.Id) };
    }

    internal async Task RequireCustomer(Guid customerId, CancellationToken ct)
    {
        var active = await db.Users.FromSqlInterpolated(
                $"SELECT * FROM [Users] WITH (UPDLOCK) WHERE [Id] = {customerId}")
            .AnyAsync(u => u.IsActive && u.Role == Role.Customer, ct);
        if (!active) throw new ApiException(409, "An active customer account is required for checkout.");
    }

    internal async Task<MerchantOrder> Prepare(Guid? customerId, PlaceOrderRequest r, CancellationToken ct, bool reserve = true, Guid? planId = null)
    {
        if (!Enum.IsDefined(r.PaymentMethod)) throw new ApiException(400, "Choose Cash, Card or Wallet.");
        if (r.Currency is { } currency && !Enum.IsDefined(currency)) throw new ApiException(400, "Choose USD or KHR.");
        var address = r.Collect ? "Collect in store" : Address(r.DeliveryAddress); var note = Note(r.Note);
        var order = await Build(customerId, r.MerchantId, r.Items, ct, r.ScheduledFor, reserve, planId);
        await Fulfilment(order, r.Collect, r.BranchId, r.DeliveryLatitude, r.DeliveryLongitude, ct);
        if (order.Merchant.Service == MerchantServiceKind.GrabFood)
        {
            order.DeliveryPin = FoodDelivery.NewPin();
            FoodDelivery.Plan(order, 20, order.CreatedAt);
        }
        order.PaymentMethod = r.PaymentMethod; if (!order.Collect) order.DeliveryAddress = address; order.Note = note;
        order.Currency = r.Currency ?? PaymentCurrency.USD; order.ExchangeRate = Currencies.KhrPerUsd;
        var quote = await Price(customerId, order, r.PromoCode, r.UsePoints, reserve, ct, r.BestCode);
        if (r.ExpectedTotal.HasValue && r.ExpectedTotal.Value != quote.Total)
            throw new ApiException(409, "Prices or promotions changed. Review the updated total and place the order again.");
        order.Discount = quote.Discount; order.CodeDiscount = quote.CodeDiscount; order.PromoCode = quote.PromoCode;
        order.DeliveryFee = quote.DeliveryFee; order.Total = quote.Total;
        return order;
    }

    public async Task<OrderQuoteDto> Quote(Guid? customerId, OrderQuoteRequest r, CancellationToken ct)
    {
        var order = await Build(customerId, r.MerchantId, r.Items, ct, r.ScheduledFor);
        await Fulfilment(order, r.Collect, r.BranchId, r.DeliveryLatitude, r.DeliveryLongitude, ct);
        return await Price(customerId, order, r.PromoCode, r.UsePoints, false, ct, r.BestCode);
    }

    private async Task Fulfilment(MerchantOrder order, bool collect, Guid? branchId, double? lat, double? lng, CancellationToken ct)
    {
        if (!collect) { FoodDelivery.Price(order,lat,lng); return; }
        if (order.Merchant.Service != MerchantServiceKind.GrabFood) throw new ApiException(400,"Select a restaurant for pickup.");
        var label = order.Merchant.Address;
        if (branchId != null)
        {
            var branch = await db.Branches.SingleOrDefaultAsync(b=>b.Id==branchId && b.MerchantId==order.MerchantId && b.Open,ct)
                ?? throw new ApiException(409,"Pickup branch unavailable.");
            label = branch.Name + " · " + branch.Address;
        }
        order.Collect = true;
        order.BranchId = branchId;
        order.DeliveryAddress = "Pickup · " + label[..Math.Min(285,label.Length)];
        order.DeliveryFee = 0;
    }

    private async Task<OrderQuoteDto> Price(Guid? customerId, MerchantOrder order, string? code, bool usePoints, bool reserve, CancellationToken ct, bool bestCode = false)
    {
        var unlimited = wallet.Demo && customerId != null &&
            await db.Wallets.AnyAsync(w=>w.Demo && w.UserId==customerId && w.UnlimitedUntil>DateTimeOffset.UtcNow,ct);
        var quote = await promotions.Calculate(customerId, order.MerchantId.ToString(),
            order.Items.Select(x => new PromotionService.Line(x.ListingId.ToString(), x.UnitPrice, x.Quantity)).ToList(), code, ct, unlimited ? 0 : order.DeliveryFee, bestCode);
        if (unlimited)
        {
            var bonus = decimal.Round((quote.Total-quote.DeliveryFee)*0.05m,2);
            quote = quote with { Total = quote.Total - bonus - quote.DeliveryFee, DeliveryFee = 0, Discount=quote.Discount+bonus,
                PromotionNames=[..quote.PromotionNames,"Unlimited · free delivery + 5%"] };
        }
        quote = quote with { DistanceKm = order.DistanceKm, EtaMinutes = order.Merchant.Service == MerchantServiceKind.GrabFood
            ? 20 + order.PrepDelay + FoodDelivery.TravelMinutes(order) : null };
        if (!usePoints) return quote;
        var member = await db.Members.SingleOrDefaultAsync(x => x.UserId == customerId, ct);
        if (member == null || member.Points < 100 || quote.Total - quote.DeliveryFee < 1)
            throw new ApiException(409,"Redeem 100 points with at least $1 of products after promotions.");
        if (reserve) { member.Points -= 100; order.PointsSpent = 100; }
        return quote with { Discount = quote.Discount + 1, Total = quote.Total - 1, PromotionNames = [..quote.PromotionNames,"100 points"] };
    }

    internal async Task<MerchantOrder> Build(Guid? customerId, Guid merchantId, List<OrderItemRequest>? items, CancellationToken ct, DateTimeOffset? scheduledFor, bool reserve = false, Guid? planId = null)
    {
        if (items is null || items.Count is < 1 or > OrderLimits.MaxLines)
            throw new ApiException(400, $"An order must contain 1–{OrderLimits.MaxLines} products.");
        // The same product sent twice becomes one line with the combined quantity.
        var quantities = new Dictionary<(Guid Listing, Guid? Choice, string Extras), int>();
        var totals = new Dictionary<(Guid, Guid?), int>();
        foreach (var item in items)
        {
            if (item is null || item.ListingId == Guid.Empty)
                throw new ApiException(400, "Each order item must identify a product.");
            if (item.Quantity is < 1 or > OrderLimits.MaxQuantity)
                throw new ApiException(400, $"Each quantity must be between 1 and {OrderLimits.MaxQuantity}.");
            var extras = item.AddOnIds ?? [];
            if (extras.Count > 12 || extras.Contains(Guid.Empty) || extras.Distinct().Count() != extras.Count)
                throw new ApiException(400, "Choose up to 12 distinct add-ons.");
            var product = (item.ListingId, item.ChoiceId);
            totals[product] = totals.GetValueOrDefault(product) + item.Quantity;
            var key = (item.ListingId, item.ChoiceId, string.Join(",", extras.Order()));
            quantities[key] = quantities.GetValueOrDefault(key) + item.Quantity;
            if (totals[product] > OrderLimits.MaxQuantity)
                throw new ApiException(400, $"Each quantity must be between 1 and {OrderLimits.MaxQuantity}.");
        }
        var merchant = await db.Merchants.SingleOrDefaultAsync(x => x.Id == merchantId && x.Approval == "Approved" && db.Users.Any(u => u.Id == x.UserId && u.IsActive), ct)
            ?? throw new ApiException(404, "This store is not available.");
        if (merchant.Service == MerchantServiceKind.GrabRide) throw new ApiException(400, "GrabRide partners do not sell products.");
        if (!customerId.HasValue && merchant.Service != MerchantServiceKind.GrabExpress)
            throw new ApiException(403, "Guest checkout is available for GrabExpress only. Sign in to order GrabFood.");
        await platform.RequireService(merchant.Service, ct);
        var now = DateTimeOffset.UtcNow;
        if (scheduledFor.HasValue && (merchant.Service != MerchantServiceKind.GrabFood || scheduledFor < now.AddMinutes(15) || scheduledFor > now.AddDays(planId == null ? 7 : 49)))
            throw new ApiException(400,"Schedule GrabFood orders between 15 minutes and seven days ahead.");
        var when = scheduledFor ?? now;
        if (merchant.PausedUntil > when || !BusinessHours.Open(merchant.OpeningHours, when))
            throw new ApiException(409, "This store is closed. Check the merchant’s Phnom Penh opening hours.");
        if (merchant.UserId == customerId) throw new ApiException(400, "You cannot order from your own store.");

        var ids = quantities.Keys.Select(k => k.Listing).Distinct().ToList();
        var listings = await db.MerchantListings.Include(l => l.Choices)
            .Where(x => ids.Contains(x.Id) && x.MerchantId == merchant.Id && x.IsPublished).ToListAsync(ct);
        // 409 tells the browser to reload the storefront: a product was unpublished or removed.
        if (listings.Count != ids.Count)
            throw new ApiException(409, "Some products in your cart are no longer available. Your cart has been refreshed — please review it and try again.");

        var order = new MerchantOrder { CustomerId = customerId, MerchantId = merchant.Id, Merchant = merchant, ScheduledFor = scheduledFor, PlanId = planId };
        foreach (var line in quantities)
        {
            var listing = listings.Single(l => l.Id == line.Key.Listing);
            var option = listing.Choices.SingleOrDefault(v => v.Id == line.Key.Choice);
            if (line.Key.Choice.HasValue && option == null) throw new ApiException(409,"One of the selected variants is unavailable.");
            var title = option == null ? listing.Title : MerchantService.ReceiptTitle(listing.Title, option.Name);
            if (title.Length > OrderLimits.MaxReceiptTitle)
                throw new ApiException(409, "The store must shorten this variant's title before checkout.");
            var extras = ProductOptions.Select(listing.AddOnsJson, line.Key.Extras);
            int? stock = option == null ? listing.Stock : option.Stock;
            if (stock.HasValue && (reserve ? line.Value : totals[(listing.Id, option?.Id)]) > stock)
                throw new ApiException(409, $"{listing.Title} has only {stock} available. Please update your cart.");
            if (reserve)
            {
                if (option != null) option.Stock -= line.Value;
                else if (stock.HasValue) listing.Stock -= line.Value;
            }
            order.Items.Add(new MerchantOrderItem {
                ListingId = listing.Id, ChoiceId = option?.Id,
                Title = title,
                AddOnsJson = ProductOptions.Snapshot(extras),
                UnitPrice = (option?.Price ?? listing.Price) + extras.Sum(a => a.Price), Quantity = line.Value, StockReserved = reserve && stock.HasValue
            });
        }
        order.Subtotal = order.Items.Sum(i => i.UnitPrice * i.Quantity);
        await Kitchen.Reserve(db,order,reserve,ct);
        return order;
    }

    private Task RestoreStock(MerchantOrder order, CancellationToken ct) => RestoreStock(db, wallet, order, ct);

    private static async Task RestoreStock(GrabDbContext db, WalletService wallet, MerchantOrder order, CancellationToken ct)
    {
        order.DeliveryPin = null;
        await Kitchen.Restore(db,order,ct);
        await wallet.Refund(order, ct);
        await Accounting.Reverse(db, order, ct);
        var variants = order.Items.Where(i => i.StockReserved && i.ChoiceId.HasValue).GroupBy(i => i.ChoiceId!.Value).ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));
        if (variants.Count > 0)
        {
            var choices = variants.Keys.ToList();
            foreach (var item in await db.Choices.Where(v => choices.Contains(v.Id)).ToListAsync(ct))
                item.Stock += variants[item.Id];
        }
        var quantities = order.Items.Where(i => i.StockReserved && !i.ChoiceId.HasValue).GroupBy(i => i.ListingId).ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));
        if (quantities.Count == 0) return;
        var ids = quantities.Keys.ToList();
        var listings = await db.MerchantListings.Where(l => l.MerchantId == order.MerchantId && ids.Contains(l.Id)).ToListAsync(ct);
        foreach (var listing in listings) listing.Stock += quantities[listing.Id];
    }

    // Leave pending orders created before preparation tracking untouched.
    // Scheduled orders keep their reservation until the restaurant has had
    // fifteen minutes in the half-hour dispatch window to respond.
    internal static async Task ExpireUnanswered(GrabDbContext db, WalletService wallet, DateTimeOffset now, CancellationToken ct)
    {
        var pending = await db.MerchantOrders.Include(o => o.Items).Include(o => o.Merchant)
            .Where(o => o.Merchant.Service == MerchantServiceKind.GrabFood && o.Status == MerchantOrderStatus.Pending
                && o.EstimatedReadyAt != null && o.CreatedAt <= now.AddMinutes(-15) && (o.ScheduledFor == null || o.ScheduledFor <= now.AddMinutes(15)))
            .OrderBy(o => o.CreatedAt).Take(100).ToListAsync(ct);
        foreach (var order in pending)
        {
            order.Status = MerchantOrderStatus.Cancelled;
            order.Expired = true;
            order.UpdatedAt = now;
            await RestoreStock(db, wallet, order, ct);
        }
        // A single transaction and the order rowversions protect refunds against
        // concurrent cancellation or acceptance. The worker retries on conflict.
        if (pending.Count > 0) await db.SaveChangesAsync(ct);
    }

    public async Task<object> History(Guid userId, bool isMerchant, int page, string? search, MerchantOrderStatus? status,
        DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        CheckPage(page);
        var query = db.MerchantOrders.AsNoTracking();
        if (isMerchant)
        {
            var merchant = await MyStore(userId, ct);
            query = query.Where(x => x.MerchantId == merchant.Id);
        }
        else query = query.Where(x => x.CustomerId == userId);
        var pending = await query.CountAsync(x => x.Status == MerchantOrderStatus.Pending, ct);
        var term = search?.Trim() ?? "";
        if (term.Length > 100 || from > to || from?.Year < 2 || to?.Year > 9998)
            throw new ApiException(400, "Review the search text and date range.");
        if (term.Length > 0)
            query = query.Where(o => o.Id.ToString().Contains(term) || o.Merchant.BusinessName.Contains(term)
                || o.Items.Any(item => item.Title.Contains(term)) || o.DeliveryAddress.Contains(term));
        if (status.HasValue) query = query.Where(o => o.Status == status);
        var offset = TimeSpan.FromHours(7);
        if (from is DateOnly first)
        {
            var start = new DateTimeOffset(first.ToDateTime(TimeOnly.MinValue), offset);
            query = query.Where(o => o.CreatedAt >= start);
        }
        if (to is DateOnly last)
        {
            var end = new DateTimeOffset(last.AddDays(1).ToDateTime(TimeOnly.MinValue), offset);
            query = query.Where(o => o.CreatedAt < end);
        }
        var total = await query.CountAsync(ct);
        page = Math.Min(page, Math.Max(1, (total + PageSize - 1) / PageSize));
        var rows = await query.Include(x => x.Items).Include(x => x.Merchant).Include(x => x.Refund)
            .OrderBy(o => isMerchant && o.Status == MerchantOrderStatus.Pending ? 0 : isMerchant &&
                (o.Status == MerchantOrderStatus.Accepted || o.Status == MerchantOrderStatus.OnTheWay) ? 1 : 2)
            .ThenByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
            .Skip((page - 1) * PageSize).Take(PageSize).AsSplitQuery().ToListAsync(ct);
        var customers = new Dictionary<Guid, User>();
        if (isMerchant)
        {
            var ids = rows.Select(o => o.CustomerId).OfType<Guid>().ToList();
            customers = await db.Users.AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        }
        var orders = await WithArrivals(rows, customers, !isMerchant, ct);
        return new { page, pageSize = PageSize, total, pending, orders };
    }

    private async Task<List<MerchantOrderDto>> WithArrivals(List<MerchantOrder> rows, Dictionary<Guid, User> customers,
        bool owner, CancellationToken ct)
    {
        var arrivals = await forecast.Food(rows.Where(o => o.Merchant.Service == MerchantServiceKind.GrabFood), ct);
        return rows.Select(o => Dto(o, customers.GetValueOrDefault(o.CustomerId ?? Guid.Empty), owner)
            with { Arrival = arrivals.GetValueOrDefault(o.Id) }).ToList();
    }

    public async Task<List<MerchantOrderDto>> Mine(Guid customerId, int page, CancellationToken ct)
    {
        CheckPage(page);
        var rows = await db.MerchantOrders.AsNoTracking().Include(x => x.Merchant).Include(x => x.Items).Include(x => x.Refund)
            .Where(x => x.CustomerId == customerId).OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
            .Skip((page - 1) * PageSize).Take(PageSize).AsSplitQuery().ToListAsync(ct);
        return await WithArrivals(rows, [], true, ct);
    }

    public async Task<MerchantOrderDto> Cancel(Guid customerId, Guid id, CancellationToken ct)
    {
        var order = await db.MerchantOrders.Include(x => x.Merchant).Include(x => x.Items)
            .SingleOrDefaultAsync(x => x.Id == id && x.CustomerId == customerId, ct)
            ?? throw new ApiException(404, "Order not found.");
        if (order.Status != MerchantOrderStatus.Pending)
            throw new ApiException(409, "The store has already responded to this order, so it can no longer be cancelled.");
        order.Status = MerchantOrderStatus.Cancelled;
        await RestoreStock(order, ct);
        order.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return Dto(order, owner: true);
    }

    private async Task<Merchant> MyStore(Guid userId, CancellationToken ct) =>
        await db.Merchants.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == userId, ct)
        ?? throw new ApiException(404, "Merchant profile was not found.");

    public async Task<List<MerchantOrderDto>> MerchantOrders(Guid userId, int page, CancellationToken ct)
    {
        CheckPage(page);
        var merchant = await MyStore(userId, ct);
        var rows = await db.MerchantOrders.AsNoTracking().Include(x => x.Merchant).Include(x => x.Items).Include(x => x.Refund)
            .Where(x => x.MerchantId == merchant.Id)
            // Orders that still need action come first, then the newest.
            .OrderBy(x => x.Status == MerchantOrderStatus.Pending ? 0
                : x.Status == MerchantOrderStatus.Accepted || x.Status == MerchantOrderStatus.OnTheWay ? 1 : 2)
            .ThenByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
            .Skip((page - 1) * PageSize).Take(PageSize).AsSplitQuery().ToListAsync(ct);
        var customerIds = rows.Where(x => x.CustomerId.HasValue).Select(x => x.CustomerId!.Value).Distinct().ToList();
        var customers = await db.Users.AsNoTracking().Where(u => customerIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
        return await WithArrivals(rows, customers, false, ct);
    }

    public async Task<MerchantOrderDto> MarkReady(Guid userId, Guid id, CancellationToken ct)
    {
        var order = await db.MerchantOrders.Include(o => o.Merchant).Include(o => o.Items)
            .SingleOrDefaultAsync(o => o.Id == id && o.Merchant.UserId == userId && o.Merchant.Service == MerchantServiceKind.GrabFood, ct)
            ?? throw new ApiException(404, "Food order not found.");
        var now = DateTimeOffset.UtcNow;
        if (order.Status != MerchantOrderStatus.Accepted || order.ReadyAt != null || order.ScheduledFor > now.AddMinutes(30))
            throw new ApiException(409, "Only an accepted order in its pickup window can be marked ready.");
        order.ReadyAt = order.UpdatedAt = now;
        FoodDelivery.RefreshArrival(order, now);
        if (order.CustomerId is Guid buyer)
            db.PushNotices.Add(new PushNotice { UserId = buyer, Title = "Food ready for pickup", Path = "/orders" });
        await db.SaveChangesAsync(ct);
        return Dto(order, await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == order.CustomerId, ct));
    }

    public async Task<MerchantOrderDto> MerchantUpdate(Guid userId, Guid id, MerchantOrderStatus status, CancellationToken ct,
        int preparationMinutes = 20, string? deliveryPin = null)
    {
        var merchant = await MyStore(userId, ct);
        var order = await db.MerchantOrders.Include(x => x.Merchant).Include(x => x.Items)
            .SingleOrDefaultAsync(x => x.Id == id && x.MerchantId == merchant.Id, ct)
            ?? throw new ApiException(404, "Order not found.");
        if (order.DriverId != null) throw new ApiException(409, "The assigned driver manages delivery for this order.");
        if (order.Collect && status == MerchantOrderStatus.OnTheWay)
            throw new ApiException(409,"This is a collection order.");
        var pickup = order.Collect && order.Status == MerchantOrderStatus.Accepted && order.ReadyAt != null && status == MerchantOrderStatus.Delivered;
        if (!pickup && (!MerchantMoves.TryGetValue(order.Status, out var allowed) || !allowed.Contains(status)))
            throw new ApiException(409, order.Status == MerchantOrderStatus.Cancelled
                ? "The customer cancelled this order."
                : $"An order that is {order.Status} cannot be changed to {status}.");
        if (status is MerchantOrderStatus.OnTheWay or MerchantOrderStatus.Delivered && order.ScheduledFor > DateTimeOffset.UtcNow.AddMinutes(30))
            throw new ApiException(409,"Start delivery within 30 minutes of the scheduled time.");
        var now = DateTimeOffset.UtcNow;
        if (merchant.Service == MerchantServiceKind.GrabFood)
        {
            if (order.Status == MerchantOrderStatus.Pending && order.EstimatedReadyAt != null && order.CreatedAt <= now.AddMinutes(-15)
                && !(order.ScheduledFor > now.AddMinutes(15)))
                throw new ApiException(409, "The restaurant response time has expired.");
            if (status == MerchantOrderStatus.Accepted)
            {
                order.DeliveryPin ??= FoodDelivery.NewPin();
                FoodDelivery.Plan(order, preparationMinutes, now);
            }
            if (status == MerchantOrderStatus.OnTheWay) FoodDelivery.PickUp(order);
            if (status == MerchantOrderStatus.Delivered) FoodDelivery.Confirm(order, deliveryPin);
        }
        order.DriverRequested = false;
        order.Status = status;
        if (status == MerchantOrderStatus.Delivered) await Accounting.Complete(db, order, ct);
        if (status == MerchantOrderStatus.Rejected) await RestoreStock(order, ct);
        order.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        var customer = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == order.CustomerId, ct);
        return Dto(order, customer);
    }
}

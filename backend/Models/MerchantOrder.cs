namespace Grab.Api.Models;

/// <summary>
/// Order lifecycle for products published by GrabFood/GrabExpress merchants.
/// Pending → Accepted → OnTheWay → Delivered. A merchant may reject (cancel) the
/// order any time before delivery; a customer may cancel only while it is still Pending.
/// </summary>
public enum MerchantOrderStatus { Pending, Accepted, OnTheWay, Delivered, Rejected, Cancelled }

/// <summary>Payments are simulated; no money is taken.</summary>
public enum OrderPaymentMethod { Cash, Card, Wallet }

/// <summary>The currency the customer pays in. Prices are always stored in USD.</summary>
public enum PaymentCurrency { USD, KHR }

/// <summary>Fixed demo exchange rate, mirrored by the frontend (lib/currency.ts KHR_PER_USD).</summary>
public static class Currencies
{
    public const decimal KhrPerUsd = 4100m;

    /// <summary>USD → riel, rounded to the nearest 100 ៛ (the smallest note in everyday use).</summary>
    public static long ToKhr(decimal usd, decimal khrPerUsd = KhrPerUsd) =>
        (long)(Math.Round(usd * khrPerUsd / 100m, MidpointRounding.AwayFromZero) * 100m);
}

public class MerchantOrder
{
    public bool Collect { get; set; }
    public Guid? BranchId { get; set; }
    public int PrepDelay { get; set; }
    public string? Ingredients { get; set; }
    public long IngredientCostCents { get; set; }
    public Guid? PlanId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? CustomerId { get; set; }
    public string? GuestName { get; set; }
    public string? GuestPhone { get; set; }
    public string? GuestTokenHash { get; set; }
    public Guid MerchantId { get; set; }
    public Merchant Merchant { get; set; } = null!;
    public MerchantOrderStatus Status { get; set; } = MerchantOrderStatus.Pending;
    public OrderPaymentMethod PaymentMethod { get; set; }
    public PaymentCurrency Currency { get; set; } = PaymentCurrency.USD;
    /// <summary>Riel per US dollar when the order was placed, so later rate changes never alter a receipt.</summary>
    public decimal ExchangeRate { get; set; } = Currencies.KhrPerUsd;
    public Guid? WalletId { get; set; }
    // Shared payment reference for the independently fulfilled parts of a multi-store checkout.
    public Guid? CheckoutId { get; set; }
    public RefundRequest? Refund { get; set; }
    public DateTimeOffset? ScheduledFor { get; set; }
    public double? DeliveryLatitude { get; set; }
    public double? DeliveryLongitude { get; set; }
    public double? DistanceKm { get; set; }
    public DateTimeOffset? EstimatedReadyAt { get; set; }
    public DateTimeOffset? ReadyAt { get; set; }
    public DateTimeOffset? EstimatedDeliveryAt { get; set; }
    public string? DeliveryPin { get; set; }
    public bool Expired { get; set; }
    public string? DeliveryIssue { get; set; }
    public int PointsSpent { get; set; }
    public int PointsEarned { get; set; }
    public bool DriverRequested { get; set; }
    public Guid? DriverId { get; set; }
    public double? DriverLatitude { get; set; }
    public double? DriverLongitude { get; set; }
    public DateTimeOffset? DriverUpdatedAt { get; set; }
    public string DeliveryAddress { get; set; } = "";
    public string Note { get; set; } = "";
    public decimal Subtotal { get; set; }
    public decimal Discount { get; set; }
    public decimal CodeDiscount { get; set; }
    public string? PromoCode { get; set; }
    public decimal DeliveryFee { get; set; }
    public decimal Total { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<MerchantOrderItem> Items { get; set; } = [];
    public byte[] Version { get; set; } = [];
}

/// <summary>Title and price are copied at checkout so later listing edits never change past orders.</summary>
public class MerchantOrderItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public string? AddOnsJson { get; set; }
    public Guid? ChoiceId { get; set; }
    public Guid ListingId { get; set; }
    public string Title { get; set; } = "";
    public decimal UnitPrice { get; set; }
    public int Quantity { get; set; }
    public bool StockReserved { get; set; }
}

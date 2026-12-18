using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Grab.Api.Models;

namespace Grab.Api.DTOs;

public record OrderItemRequest(
    [property: JsonRequired] Guid ListingId,
    [property: JsonRequired] [Range(1, OrderLimits.MaxQuantity)] int Quantity, Guid? ChoiceId = null, [MaxLength(12)] List<Guid>? AddOnIds = null);

public record PlaceOrderRequest(
    [property: JsonRequired] Guid MerchantId,
    [Required, MinLength(1), MaxLength(OrderLimits.MaxLines)] List<OrderItemRequest> Items,
    [Required, StringLength(300, MinimumLength = 5)] string DeliveryAddress,
    [StringLength(500)] string? Note,
    [property: JsonRequired] [EnumDataType(typeof(OrderPaymentMethod))] OrderPaymentMethod PaymentMethod,
    [StringLength(32)] string? PromoCode = null, [Range(0, 100000000)] decimal? ExpectedTotal = null,
    [EnumDataType(typeof(PaymentCurrency))] PaymentCurrency? Currency = null, DateTimeOffset? ScheduledFor = null, bool UsePoints = false,
    double? DeliveryLatitude = null, double? DeliveryLongitude = null, bool Collect = false, Guid? BranchId = null, bool BestCode = false);

public record OrderStatusRequest([property: JsonRequired] [EnumDataType(typeof(MerchantOrderStatus))] MerchantOrderStatus Status,
    [Range(5, 120)] int PreparationMinutes = 20, [StringLength(6)] string? DeliveryPin = null);

public record DeliveryConfirmation([StringLength(6)] string? DeliveryPin);

public record StoreBasket([property: JsonRequired] Guid MerchantId,
    [Required, MinLength(1), MaxLength(OrderLimits.MaxLines)] List<OrderItemRequest> Items,
    [Range(0, 100000000)] decimal? ExpectedTotal = null);

public record MultiCheckoutRequest([Required, MinLength(2), MaxLength(4)] List<StoreBasket> Stores,
    [StringLength(300)] string? DeliveryAddress = null, [StringLength(500)] string? Note = null,
    [Range(-90, 90)] double? DeliveryLatitude = null, [Range(-180, 180)] double? DeliveryLongitude = null);

public record StoreQuote(Guid MerchantId, string MerchantName, List<MerchantOrderItemDto> Items,
    decimal Subtotal, decimal Discount, decimal DeliveryFee, decimal Total, double? DistanceKm);

public record GuestOrderRequest([Required] PlaceOrderRequest Order,
    [Required, StringLength(120, MinimumLength = 2)] string ContactName,
    [Required, StringLength(30)] string ContactPhone);

public record GuestOrderResponse(MerchantOrderDto Order, string AccessToken);

public record MerchantOrderItemDto(Guid ListingId, string Title, decimal UnitPrice, int Quantity, decimal LineTotal, Guid? ChoiceId = null, List<ProductAddOn>? AddOns = null, Guid? LineId = null);

/// <summary>Contact details are available to the owner of the receipt and the fulfilling merchant.</summary>
public record ArrivalDto(DateTimeOffset At, bool Gps, int Samples, bool Conditions);

public record MerchantOrderDto(Guid Id, Guid MerchantId, string MerchantName, MerchantServiceKind Service,
    MerchantOrderStatus Status, OrderPaymentMethod PaymentMethod, List<MerchantOrderItemDto> Items,
    decimal Subtotal, decimal DeliveryFee, decimal Total, string DeliveryAddress, string Note,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string? CustomerName, string? CustomerPhone,
    decimal Discount = 0, decimal CodeDiscount = 0, string? PromoCode = null,
    PaymentCurrency Currency = PaymentCurrency.USD, decimal ExchangeRate = Currencies.KhrPerUsd, long TotalKhr = 0,
    bool DriverRequested = false, Guid? DriverId = null, RideDriverLocationDto? DriverLocation = null,
    string? RefundStatus = null, string? RefundResponse = null, DateTimeOffset? ScheduledFor = null, string? DeliveryIssue = null, int PointsSpent = 0,
    double? DistanceKm = null, DateTimeOffset? EstimatedReadyAt = null, DateTimeOffset? ReadyAt = null,
    DateTimeOffset? EstimatedDeliveryAt = null, string? DeliveryPin = null, bool RequiresPin = false, bool Expired = false,
    double? DeliveryLatitude = null, double? DeliveryLongitude = null, Guid? CheckoutId = null, bool Collect = false, Guid? PlanId = null, decimal? RefundAmount = null,
    ArrivalDto? Arrival = null);

public static class OrderLimits
{
    public const int MaxLines = 30;
    public const int MaxQuantity = 50;
    public const int MaxReceiptTitle = 120;
    /// <summary>Default for partner stores without a configured pickup point.</summary>
    public const decimal DeliveryFee = 1.50m;
}

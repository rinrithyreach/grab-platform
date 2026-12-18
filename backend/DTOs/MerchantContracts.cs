using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Grab.Api.Models;

namespace Grab.Api.DTOs;

public record MerchantProfileRequest(
    [property: JsonRequired] [EnumDataType(typeof(MerchantServiceKind))] MerchantServiceKind Service,
    [StringLength(120)] string? BusinessName,
    [Required, StringLength(120, MinimumLength = 2)] string OwnerName,
    [StringLength(30)] string? ContactPhone,
    [EmailAddress, StringLength(254)] string? Email,
    [Required, StringLength(300, MinimumLength = 2)] string Address,
    [StringLength(100)] string? City,
    [StringLength(100)] string? Category,
    [StringLength(1500)] string? Description,
    [StringLength(200)] string? OpeningHours,
    [StringLength(30)] string? MotorcycleLicensePlate = null,
    [EnumDataType(typeof(RideVehicleType))] RideVehicleType? VehicleType = null);

public record MerchantRegisterRequest(
    [Required, StringLength(30)] string PhoneNumber,
    [Required, StringLength(128, MinimumLength = 12)] string Password,
    [Required] MerchantProfileRequest Profile);

public record ProductAddOn(Guid Id, [Required, StringLength(36)] string Name, decimal Price, [StringLength(24)] string? Group = null);
public record ChoiceInput(Guid? Id, [Required, StringLength(45)] string Name, decimal Price, int Stock, int? OriginalStock = null);
public record ChoiceView(Guid Id, string Name, decimal Price, int Stock);
public record MerchantListingRequest(
    [Required, StringLength(120, MinimumLength = 2)] string Title,
    [Required, StringLength(1500, MinimumLength = 10)] string Description,
    [property: JsonRequired] [Range(typeof(decimal), "0.01", "999999.99")] decimal Price,
    [property: JsonRequired] Guid ImageId,
    bool IsPublished, bool ShowInSlideshow, Guid? CategoryId = null,
    [Range(0, 1000000000)] int? Stock = null, int? OriginalStock = null, List<ChoiceInput>? Choices = null, List<Guid>? Gallery = null,
    [MaxLength(12)] List<ProductAddOn>? AddOns = null, [Range(0, 1000000)] int? LowStockThreshold = null);

// Public names use BusinessName (the rider's name for GrabRide). License plates stay private.
public record MerchantPublicDto(Guid Id, MerchantServiceKind Service, string BusinessName,
    string ContactPhone, string? Email, string Address, string City, string Category,
    string Description, string OpeningHours, bool IsOpen = true, DateTimeOffset? PausedUntil = null,
    double? PickupLatitude = null, double? PickupLongitude = null);
public record MerchantProfileDto(Guid Id, MerchantServiceKind Service, string BusinessName,
    string OwnerName, string ContactPhone, string? Email, string Address, string City,
    string Category, string Description, string OpeningHours, string? MotorcycleLicensePlate, RideVehicleType? VehicleType,
    string Approval = "Pending", string? ApprovalNote = null, DeliveryVehicleType CourierVehicle = DeliveryVehicleType.Motorcycle, DateTimeOffset? PausedUntil = null,
    double? PickupLatitude = null, double? PickupLongitude = null);
public record MerchantListingDto(Guid Id, string Title, string Description, decimal Price,
    Guid ImageId, string ImageUrl, bool IsPublished, bool ShowInSlideshow, DateTimeOffset UpdatedAt, Guid? CategoryId = null, int? Stock = null, List<ChoiceView>? Choices = null, List<Guid>? Gallery = null,
    List<ProductAddOn>? AddOns = null, int LowStockThreshold = 5);
public record MerchantOfferDto(Guid Id, string Title, string Description, decimal Price,
    string ImageUrl, MerchantPublicDto Merchant, Guid? CategoryId = null, int? Stock = null, List<ChoiceView>? Choices = null, List<Guid>? Gallery = null, List<ProductAddOn>? AddOns = null);
public record SalesDay(DateOnly Date, int Orders, decimal NetSales);
public record ProductSales(Guid ListingId, string Title, int Units, decimal GrossSales);
public record MerchantSalesDto(List<SalesDay> Days, List<ProductSales> Products, decimal Discounts);
public record MerchantStorefrontDto(MerchantPublicDto Merchant, List<MerchantOfferDto> Listings);
/// <summary>An automatic store promotion, for a badge on the store card. Kind is amount, percent, freeDelivery or buyGetFree.</summary>
public record StorePromotionDto(string Kind, decimal Value, int BuyQuantity, int FreeQuantity, bool FirstOrderOnly, decimal MinSubtotal);
/// <summary>A store card. Rating is the average of visible customer reviews, null until the first one.</summary>
public record MerchantStoreDto(MerchantPublicDto Merchant, string CoverUrl, int Listings, decimal FromPrice, double? Rating, int Reviews,
    List<StorePromotionDto> Promotions);
public record MerchantDashboardDto(MerchantProfileDto Profile, List<MerchantListingDto> Listings);
public record RideMerchantAreaDto(Guid Id, string Name, string Address, string OpeningHours, RideVehicleType VehicleType);
/// <summary>The rider phone is only filled in for the merchant’s accepted (active) ride, never for open requests.</summary>
public record MerchantRideRequestDto(RideDto Ride, string CustomerName, string? CustomerPhone = null);
public record MerchantRideInboxDto(List<MerchantRideRequestDto> Requests, MerchantRideRequestDto? ActiveRide);
public record MerchantRideResponseRequest([property: JsonRequired] bool Accept);
public record MerchantImageDto(Guid Id, string ImageUrl);
public record BannerDto(Guid Id, string ImageUrl, string Title, string Subtitle, string LinkUrl);

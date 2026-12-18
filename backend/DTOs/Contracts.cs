using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Grab.Api.Models;

namespace Grab.Api.DTOs;

public record RegisterRequest(
    [Required, StringLength(30)] string PhoneNumber,
    [Required, StringLength(128, MinimumLength = 12)] string Password);
public record LoginRequest([Required, StringLength(30)] string PhoneNumber, [Required, StringLength(128)] string Password);
public record UpdateProfileRequest([Required, StringLength(120, MinimumLength = 2)] string FullName);
public record UserDto(Guid Id, string FullName, string PhoneNumber, Role Role, string? AvatarUrl = null);
/// <summary>RefreshExpiresAt is set when the response also issued a renewable sign-in cookie.</summary>
public record AuthResponse(string AccessToken, DateTimeOffset ExpiresAt, UserDto User, DateTimeOffset? RefreshExpiresAt = null);
public record SessionRequest([property: JsonRequired] Guid UserId);
public record RideWaypoint(string Name, double Lat, double Lng, bool Visited = false);
public record BookRideRequest(
    [Required, StringLength(300, MinimumLength = 2)] string PickupLocation,
    [Required, StringLength(300, MinimumLength = 2)] string Destination,
    [property: JsonRequired] [Range(-90, 90)] double PickupLatitude,
    [property: JsonRequired] [Range(-180, 180)] double PickupLongitude,
    [property: JsonRequired] [Range(-90, 90)] double DestinationLatitude,
    [property: JsonRequired] [Range(-180, 180)] double DestinationLongitude,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    [EnumDataType(typeof(RideVehicleType))] RideVehicleType VehicleType = RideVehicleType.Motorcycle, DateTimeOffset? ScheduledFor = null, bool VerifyPickup = false);
/// <summary>Book without an account: the driver needs a name and a phone number to reach the rider.</summary>
public record GuestRideRequest([Required] BookRideRequest Ride,
    [Required, StringLength(120, MinimumLength = 2)] string ContactName,
    [Required, StringLength(30)] string ContactPhone);
/// <summary>The access token is shown once; it is needed to track or cancel the guest ride.</summary>
public record GuestRideResponse(RideDto Ride, string AccessToken);
/// <summary>Reason is optional free text, or "no-show" from the assigned driver. AcceptFee must match a quoted passenger cancellation fee.</summary>
public record StatusRequest([EnumDataType(typeof(RideStatus))] RideStatus Status, [StringLength(6)] string? Pin = null,
    [StringLength(120)] string? Reason = null, [Range(0, 1000)] decimal? AcceptFee = null);
public record RideCancellationDto(decimal Fee, string Code, string Message, DateTimeOffset? FreeUntil,
    DateTimeOffset? ArriveBy, DateTimeOffset? NoShowFrom, decimal NoShowFee);
public record RideLocationRequest(
    [property: JsonRequired] [Range(-90, 90)] double Latitude,
    [property: JsonRequired] [Range(-180, 180)] double Longitude,
    [Range(0, double.MaxValue)] double? Accuracy);
public record RideDriverLocationDto(double Latitude, double Longitude, double? Accuracy, DateTimeOffset UpdatedAt);
public record DriverRequest(Guid UserId,
    [Required, StringLength(50)] string VehicleType,
    [Required, StringLength(30)] string VehiclePlate);
public record PaymentRequest(Guid RideId);
public record ReviewRequest(Guid RideId, [Range(1, 5)] int Rating, [StringLength(1000)] string? Comment);
public record RideDto(Guid Id, Guid? CustomerId, Guid? DriverId, string PickupLocation, string Destination,
    double PickupLatitude, double PickupLongitude, double DestinationLatitude, double DestinationLongitude,
    decimal Fare, string PricingMode, RideStatus Status, DateTimeOffset CreatedAt, DateTimeOffset? CompletedAt,
    Guid? MerchantId, string? MerchantName, RideDriverLocationDto? DriverLocation, RideVehicleType VehicleType, bool Reviewed = false, bool Expired = false, DateTimeOffset? ScheduledFor = null, bool NeedsPin = false, string? Waypoints = null, bool Shared = false, RideWaypoint? NextStop = null, string? PickupPin = null,
    DateTimeOffset? AcceptedAt = null, DateTimeOffset? ArrivedAt = null, string? CancelledBy = null, string? CancelReason = null,
    decimal? CancellationFee = null, string? FeeStatus = null, decimal? CarriedFee = null, DateTimeOffset? CancelledAt = null,
    DateTimeOffset? ArrivalAt = null);
public record DriverDto(Guid Id, string FullName, string VehicleType, string? VehiclePlate, bool IsAvailable,
    double? CurrentLatitude, double? CurrentLongitude);
public record PaymentDto(Guid Id, Guid RideId, decimal Amount, string PaymentMethod, string Status, DateTimeOffset CreatedAt);
public record ReviewDto(Guid Id, Guid RideId, Guid DriverId, int Rating, string? Comment);

public static class Mapping
{
    public static UserDto Dto(this User u) => new(u.Id, u.FullName, u.PhoneNumber, u.Role,
        u.ProfilePhoto is { } photo ? $"data:{photo.ContentType};base64,{Convert.ToBase64String(photo.Data)}" : null);
    internal static List<RideWaypoint> Stops(this Ride r) =>
        r.Waypoints == null ? [] : System.Text.Json.JsonSerializer.Deserialize<List<RideWaypoint>>(r.Waypoints)!;
    public static RideDto Dto(this Ride r)
    {
        var stops = r.Stops();
        return new(r.Id, r.CustomerId, r.DriverId, r.PickupLocation, r.Destination,
        r.PickupLatitude, r.PickupLongitude, r.DestinationLatitude, r.DestinationLongitude,
        r.Fare, r.DistancePriced ? "VehicleDistanceUSD" : "DevelopmentMockFlatFareUSD", r.Status, r.CreatedAt, r.CompletedAt, r.MerchantId, r.Merchant?.BusinessName,
        r.Status is RideStatus.Accepted or RideStatus.InProgress && r.DriverLatitude is double lat
            && r.DriverLongitude is double lng && r.DriverLocationUpdatedAt is DateTimeOffset updated
            ? new(lat, lng, r.DriverLocationAccuracy, updated) : null, r.VehicleType, Expired: r.Expired, ScheduledFor: r.ScheduledFor, NeedsPin: r.StartPin != null, Waypoints: stops.Count==0 ? null : string.Join(" → ",stops.Select(s=>s.Name)),
        Shared: r.CoRiderId!=null, NextStop: stops.FirstOrDefault(s=>!s.Visited),
        AcceptedAt: r.AcceptedAt, ArrivedAt: r.ArrivedAt, CancelledBy: r.CancelledBy, CancelReason: r.CancelReason,
        CancellationFee: r.CancellationFee, FeeStatus: r.FeeStatus, CarriedFee: r.CarriedFee, CancelledAt: r.CancelledAt,
        ArrivalAt: Grab.Api.Services.ArrivalForecast.RideArrival(r, DateTimeOffset.UtcNow));
    }
    public static PaymentDto Dto(this Payment p) => new(p.Id, p.RideId, p.Amount, p.PaymentMethod, p.Status, p.CreatedAt);
    public static ReviewDto Dto(this Review r) => new(r.Id, r.RideId, r.DriverId, r.Rating, r.Comment);
}

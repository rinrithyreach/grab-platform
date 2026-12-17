using System.Security.Cryptography;
using System.Globalization;
using Grab.Api.DTOs;
using Grab.Api.Middleware;
using Grab.Api.Models;

namespace Grab.Api.Services;

internal static class FoodDelivery
{
    // Existing profiles may already use the GPS address generated at registration.
    internal static (double? Latitude, double? Longitude) Pickup(Merchant store)
    {
        if (store.Service != MerchantServiceKind.GrabFood) return default;
        if (store.PickupLatitude.HasValue && store.PickupLongitude.HasValue)
            return (store.PickupLatitude, store.PickupLongitude);
        if (!store.Address.StartsWith("GPS: ", StringComparison.Ordinal)) return default;
        var parts = store.Address[5..].Split(',');
        if (parts.Length == 2 &&
            double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) && lat is >= -90 and <= 90 &&
            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lng) && lng is >= -180 and <= 180)
            return (lat, lng);
        return default;
    }

    internal static void Price(MerchantOrder order, double? latitude, double? longitude)
    {
        order.DeliveryFee = OrderLimits.DeliveryFee;
        var store = order.Merchant;
        if (store.Service != MerchantServiceKind.GrabFood) return;
        if (latitude.HasValue != longitude.HasValue ||
            latitude is double lat && (!double.IsFinite(lat) || lat is < -90 or > 90) ||
            longitude is double lng && (!double.IsFinite(lng) || lng is < -180 or > 180))
            throw new ApiException(400, "Choose a valid delivery location.");
        if (Pickup(store) is not (double fromLat, double fromLng)) return;
        if (latitude == null || longitude == null)
            throw new ApiException(400, "Select the delivery point to calculate the fee.");
        order.DeliveryLatitude = latitude;
        order.DeliveryLongitude = longitude;
        var km = DeliveryPricing.Kilometres(fromLat, fromLng, latitude.Value, longitude.Value);
        order.DistanceKm = Math.Round(km, 3);
        order.DeliveryFee = decimal.Round(1m + 0.30m * (decimal)order.DistanceKm.Value, 2, MidpointRounding.AwayFromZero);
    }

    // Demo travel estimate at 20 km/h with at least five minutes for handoff.
    internal static int TravelMinutes(MerchantOrder order) => order.Collect ? 0 : order.DistanceKm is double km
        ? Math.Max(5, (int)Math.Ceiling(km * 3)) : 15;

    internal static void Plan(MerchantOrder order, int minutes, DateTimeOffset now)
    {
        var travel = TravelMinutes(order);
        var estimate = now.AddMinutes(minutes + order.PrepDelay + travel);
        order.EstimatedDeliveryAt = order.ScheduledFor > estimate ? order.ScheduledFor : estimate;
        order.EstimatedReadyAt = order.EstimatedDeliveryAt?.AddMinutes(-travel);
    }

    internal static void RefreshArrival(MerchantOrder order, DateTimeOffset now)
    {
        var estimate = now.AddMinutes(TravelMinutes(order));
        order.EstimatedDeliveryAt = order.ScheduledFor > estimate ? order.ScheduledFor : estimate;
    }

    internal static void PickUp(MerchantOrder order)
    {
        if (order.EstimatedReadyAt != null && order.ReadyAt == null)
            throw new ApiException(409, "Wait for the restaurant to mark the food ready for pickup.");
        if (order.EstimatedReadyAt != null) RefreshArrival(order, DateTimeOffset.UtcNow);
        // A store may take over delivery after a driver returns the food.
        order.DeliveryIssue = null;
        order.Status = MerchantOrderStatus.OnTheWay;
    }

    internal static string NewPin() => RandomNumberGenerator.GetInt32(1_000_000).ToString("D6");

    internal static void Confirm(MerchantOrder order, string? pin)
    {
        if (order.DeliveryPin != null && order.DeliveryPin != pin)
            throw new ApiException(409, "Ask the customer for the correct six-digit delivery PIN.");
        order.DeliveryPin = null;
    }
}

using Grab.Api.Models;

namespace Grab.Api.Services;

/// <summary>
/// When cancelling a ride costs the passenger a fee, and when a driver may report a no-show.
/// Cancelling is free while nobody has accepted, during a short grace period after acceptance, well
/// before a scheduled pickup, and whenever the driver is late. A passenger who keeps a driver waiting
/// at the pickup point can be charged the same fee.
/// </summary>
public static class RideCancellation
{
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(2);
    /// <summary>The driver should reach the pickup this long after accepting an immediate ride.</summary>
    public static readonly TimeSpan ArrivalAllowance = TimeSpan.FromMinutes(10);
    /// <summary>Scheduled rides can be cancelled free until this long before pickup.</summary>
    public static readonly TimeSpan ScheduledNotice = TimeSpan.FromMinutes(5);
    /// <summary>How long the driver waits at the pickup point before reporting a no-show.</summary>
    public static readonly TimeSpan NoShowWait = TimeSpan.FromMinutes(5);
    public const string NoShowReason = "no-show";

    public static decimal Fee(RideVehicleType vehicle) => vehicle switch
    {
        RideVehicleType.Motorcycle => 0.50m,
        RideVehicleType.Rickshaw => 0.75m,
        _ => 1.50m
    };

    /// <summary>The quote shown before a passenger cancels. Code is stable for translations.</summary>
    public record Quote(decimal Fee, string Code, string Message, DateTimeOffset? FreeUntil);

    /// <summary>The latest time the driver may reach the pickup before cancelling becomes free again.</summary>
    public static DateTimeOffset? ArriveBy(Ride ride)
    {
        if (ride.AcceptedAt is not DateTimeOffset accepted) return null;
        var by = accepted + ArrivalAllowance;
        if (ride.ScheduledFor is DateTimeOffset pickup && pickup + ScheduledNotice > by) by = pickup + ScheduledNotice;
        return by;
    }

    public static Quote ForPassenger(Ride ride, DateTimeOffset now)
    {
        if (ride.CustomerId is null) return new(0, "guest", "Guest rides can be cancelled free.", null);
        if (ride.Status == RideStatus.Pending) return new(0, "pending", "No driver has accepted yet, so cancelling is free.", null);
        if (ride.Status != RideStatus.Accepted) return new(0, "closed", "This ride can no longer be cancelled.", null);
        // Rides accepted before this policy existed have no acceptance time and stay free.
        if (ride.AcceptedAt is not DateTimeOffset accepted) return new(0, "grace", "Cancelling is free.", null);
        if (now <= accepted + Grace)
            return new(0, "grace", "You can cancel free within two minutes of a driver accepting.", accepted + Grace);
        if (ride.ScheduledFor is DateTimeOffset pickup && now < pickup - ScheduledNotice)
            return new(0, "scheduled", "Scheduled rides can be cancelled free until five minutes before pickup.", pickup - ScheduledNotice);
        var arriveBy = ArriveBy(ride)!.Value;
        if ((ride.ArrivedAt ?? now) > arriveBy)
            return new(0, "late", "Your driver is late, so cancelling is free.", null);
        var fee = Math.Min(Fee(ride.VehicleType), ride.Fare);
        return new(fee, "fee", ride.ArrivedAt is null
            ? "Your driver is on the way. Cancelling now has a fee that goes to the driver."
            : "Your driver is waiting at the pickup point. Cancelling now has a fee that goes to the driver.", null);
    }

    /// <summary>When the assigned driver may report that the passenger did not come.</summary>
    public static DateTimeOffset? NoShowFrom(Ride ride)
    {
        if (ride.Status != RideStatus.Accepted || ride.ArrivedAt is not DateTimeOffset arrived) return null;
        var start = ride.ScheduledFor is DateTimeOffset pickup && pickup > arrived ? pickup : arrived;
        return start + NoShowWait;
    }

    /// <summary>The fee for a no-show. Guests have no wallet, so they are never charged.</summary>
    public static decimal NoShowFee(Ride ride) => ride.CustomerId is null ? 0 : Math.Min(Fee(ride.VehicleType), ride.Fare);
}

using System.ComponentModel.DataAnnotations;
using Grab.Api.Data;
using Grab.Api.DTOs;
using Grab.Api.Middleware;
using Grab.Api.Models;
using Grab.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Controllers;

/// <summary>
/// SOS during a ride, the account's emergency contact, and the operations queue that handles alerts.
/// The other party on the ride is never told that an alert was raised.
/// </summary>
[ApiController, Authorize]
public sealed class SafetyController(GrabDbContext db, AdminAccessService access) : ApiControllerBase
{
    public const string Open = "Open", Acknowledged = "Acknowledged", Resolved = "Resolved";
    /// <summary>Cambodian national emergency lines.</summary>
    public static readonly IReadOnlyList<EmergencyNumber> Numbers =
        [new("Police", "117"), new("Ambulance", "119"), new("Fire", "118")];
    /// <summary>SOS stays available this long after a ride ends, for incidents at or after drop-off.</summary>
    public static readonly TimeSpan AfterRide = TimeSpan.FromMinutes(30);

    public record EmergencyNumber(string Name, string Number);
    public record EmergencyContact(string Name, string Phone);
    /// <summary>Always an object, so clients can tell "no contact saved" from an error.</summary>
    public record ContactSettings(EmergencyContact? Contact);
    public record EmergencyContactRequest([StringLength(120)] string? Name, [StringLength(30)] string? Phone);
    public record SosRequest([Range(-90, 90)] double? Latitude, [Range(-180, 180)] double? Longitude,
        [Range(0, 100000)] double? Accuracy, [StringLength(300)] string? Message);
    public record AlertSummary(Guid Id, string Status, DateTimeOffset CreatedAt, DateTimeOffset? HandledAt);
    public record SafetyStatus(AlertSummary? Alert, Guid? ShareKey, DateTimeOffset? ShareUntil, EmergencyContact? Contact,
        IReadOnlyList<EmergencyNumber> Numbers);
    public record Person(string Name, string? Phone);
    public record AdminAlert(Guid Id, Guid RideId, string ReporterRole, Person Reporter, EmergencyContact? ReporterContact,
        string Status, string? Message, double? Latitude, double? Longitude, double? Accuracy,
        DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string? HandledByName, DateTimeOffset? HandledAt, string? Note,
        RideDto Ride, Person? Passenger, Person? Driver);
    public record AlertAction([Required, RegularExpression("^(acknowledge|resolve)$")] string Action, [StringLength(300)] string? Note);

    private static string? Text(string? value, int max)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (text.Length > max || text.Any(c => char.IsControl(c) && c != '\n'))
            throw new ApiException(400, $"Keep the text to at most {max} characters.");
        return text;
    }

    private async Task<EmergencyContact?> ContactOf(Guid userId, CancellationToken ct) =>
        await db.Users.AsNoTracking().Where(u => u.Id == userId && u.EmergencyContactName != null && u.EmergencyContactPhone != null)
            .Select(u => new EmergencyContact(u.EmergencyContactName!, u.EmergencyContactPhone!)).SingleOrDefaultAsync(ct);

    /// <summary>The ride if the caller is its passenger, co-rider, assigned driver or assigned ride merchant.</summary>
    private async Task<Ride> ReporterRide(Guid id, CancellationToken ct)
    {
        var ride = await db.Rides.Include(r => r.Merchant).SingleOrDefaultAsync(r => r.Id == id, ct)
            ?? throw new ApiException(404, "Ride not found.");
        var allowed = UserRole switch
        {
            Role.Customer => ride.CustomerId == UserId || ride.CoRiderId == UserId,
            Role.Driver => await db.Drivers.AnyAsync(d => d.Id == ride.DriverId && d.UserId == UserId, ct),
            Role.Merchant => ride.Merchant?.UserId == UserId,
            _ => false
        };
        if (!allowed) throw new ApiException(404, "Ride not found.");
        return ride;
    }

    private static bool Active(Ride ride) => ride.Status is RideStatus.Pending or RideStatus.Accepted or RideStatus.InProgress;

    private bool Passenger => UserRole == Role.Customer;

    private async Task<SafetyStatus> Status(Ride ride, SafetyAlert? alert, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        // Only passengers get the live trip link: it is theirs to send to someone they trust.
        var share = Passenger && Active(ride) && ride.ShareKey is Guid key && ride.ShareUntil > now ? key : (Guid?)null;
        return new(alert is null ? null : new(alert.Id, alert.Status, alert.CreatedAt, alert.HandledAt),
            share, share is null ? null : ride.ShareUntil, await ContactOf(UserId, ct), Numbers);
    }

    [HttpGet("api/rides/{id:guid}/sos")]
    public async Task<SafetyStatus> Current(Guid id, CancellationToken ct)
    {
        var ride = await ReporterRide(id, ct);
        var alert = await db.SafetyAlerts.AsNoTracking().Where(a => a.RideId == id && a.ReporterId == UserId)
            .OrderByDescending(a => a.CreatedAt).FirstOrDefaultAsync(ct);
        return await Status(ride, alert, ct);
    }

    /// <summary>Raises an SOS, or adds a newer location and message to the caller's unresolved one.</summary>
    [HttpPost("api/rides/{id:guid}/sos"), Authorize(Roles = "Customer,Driver,Merchant"), EnableRateLimiting("sos")]
    public async Task<SafetyStatus> Raise(Guid id, SosRequest r, CancellationToken ct)
    {
        if (r.Latitude.HasValue != r.Longitude.HasValue
            || r.Latitude is double lat && !double.IsFinite(lat) || r.Longitude is double lng && !double.IsFinite(lng)
            || r.Accuracy is double accuracy && (!double.IsFinite(accuracy) || r.Latitude is null))
            throw new ApiException(400, "Send both latitude and longitude, or neither.");
        var message = Text(r.Message, 300);
        var ride = await ReporterRide(id, ct);
        var now = DateTimeOffset.UtcNow;
        if (!Active(ride) && !((ride.CompletedAt ?? ride.CancelledAt) > now - AfterRide))
            throw new ApiException(409, "SOS is available during a ride and for 30 minutes after it ends. In an emergency, call 117.");
        var alert = await db.SafetyAlerts.SingleOrDefaultAsync(a => a.RideId == id && a.ReporterId == UserId && a.Status != Resolved, ct);
        if (alert is null)
        {
            alert = new SafetyAlert { RideId = id, ReporterId = UserId, ReporterRole = UserRole.ToString() };
            db.SafetyAlerts.Add(alert);
        }
        if (r.Latitude.HasValue)
        {
            alert.Latitude = r.Latitude;
            alert.Longitude = r.Longitude;
            alert.Accuracy = r.Accuracy;
        }
        if (message is not null) alert.Message = message;
        // Pressing again after staff acknowledged it asks for help again, so it returns to the top of the queue.
        if (alert.Status == Acknowledged) alert.Status = Open;
        alert.UpdatedAt = now;
        if (Passenger && Active(ride))
        {
            // Keep any link already shared working, and make sure it lasts at least six more hours.
            ride.ShareKey ??= Guid.NewGuid();
            if (!(ride.ShareUntil > now.AddHours(6))) ride.ShareUntil = now.AddHours(6);
        }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException e) when (e is not DbUpdateConcurrencyException && db.Entry(alert).State == EntityState.Added)
        {
            // A second press raced the first one; the filtered unique index kept a single alert.
            db.ChangeTracker.Clear();
            ride = await ReporterRide(id, ct);
            alert = await db.SafetyAlerts.SingleAsync(a => a.RideId == id && a.ReporterId == UserId && a.Status != Resolved, ct);
        }
        return await Status(ride, alert, ct);
    }

    [HttpGet("api/safety/contact")]
    public async Task<ContactSettings> Contact(CancellationToken ct) => new(await ContactOf(UserId, ct));

    [HttpPut("api/safety/contact")]
    public async Task<ContactSettings> SaveContact(EmergencyContactRequest r, CancellationToken ct)
    {
        var user = await db.Users.SingleAsync(u => u.Id == UserId, ct);
        var name = r.Name?.Trim();
        if (string.IsNullOrEmpty(name) && string.IsNullOrWhiteSpace(r.Phone))
        {
            user.EmergencyContactName = null;
            user.EmergencyContactPhone = null;
            await db.SaveChangesAsync(ct);
            return new(null);
        }
        if (name is null || name.Length is < 2 or > 120 || !name.Any(char.IsLetter) || name.Any(char.IsControl))
            throw new ApiException(400, "Enter your contact's name (2 to 120 characters).");
        var phone = PhoneNumbers.Normalize(r.Phone) ?? throw new ApiException(400, "Enter a valid phone number for your contact.");
        if (phone == user.PhoneNumber) throw new ApiException(400, "Choose someone other than yourself.");
        user.EmergencyContactName = name;
        user.EmergencyContactPhone = phone;
        await db.SaveChangesAsync(ct);
        return new(new(name, phone));
    }

    [HttpGet("api/admin/safety"), Authorize(Roles = "Admin")]
    public async Task<List<AdminAlert>> Queue([FromQuery] bool all = false, CancellationToken ct = default)
    {
        await access.Require(UserId, "rides.view", ct);
        var alerts = await db.SafetyAlerts.AsNoTracking().Where(a => all || a.Status != Resolved)
            .OrderBy(a => a.Status == Open ? 0 : a.Status == Acknowledged ? 1 : 2).ThenByDescending(a => a.UpdatedAt).Take(100).ToListAsync(ct);
        var rideIds = alerts.Select(a => a.RideId).Distinct().ToList();
        var rides = await db.Rides.AsNoTracking().Include(r => r.Merchant).Where(r => rideIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
        var driverIds = rides.Values.Where(r => r.DriverId.HasValue).Select(r => r.DriverId!.Value).Distinct().ToList();
        var drivers = await db.Drivers.AsNoTracking().Where(d => driverIds.Contains(d.Id))
            .Join(db.Users, d => d.UserId, u => u.Id, (d, u) => new { d.Id, u.FullName, u.PhoneNumber }).ToDictionaryAsync(d => d.Id, ct);
        var userIds = alerts.Select(a => a.ReporterId).Concat(rides.Values.Where(r => r.CustomerId.HasValue).Select(r => r.CustomerId!.Value))
            .Concat(rides.Values.Where(r => r.Merchant != null).Select(r => r.Merchant!.UserId)).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName, u.PhoneNumber, u.EmergencyContactName, u.EmergencyContactPhone }).ToDictionaryAsync(u => u.Id, ct);
        return alerts.Select(a =>
        {
            var ride = rides[a.RideId];
            var reporter = users.GetValueOrDefault(a.ReporterId);
            var passenger = ride.CustomerId is Guid c && users.TryGetValue(c, out var p) ? new Person(p.FullName, p.PhoneNumber)
                : ride.GuestName is null ? null : new Person(ride.GuestName, ride.GuestPhone);
            var driver = ride.DriverId is Guid d && drivers.TryGetValue(d, out var dr) ? new Person(dr.FullName, dr.PhoneNumber)
                : ride.Merchant is { } m && users.TryGetValue(m.UserId, out var mu) ? new Person($"{m.BusinessName} · {mu.FullName}", mu.PhoneNumber) : null;
            return new AdminAlert(a.Id, a.RideId, a.ReporterRole, new(reporter?.FullName ?? "Unknown", reporter?.PhoneNumber),
                reporter?.EmergencyContactName is string n && reporter.EmergencyContactPhone is string ph ? new(n, ph) : null,
                a.Status, a.Message, a.Latitude, a.Longitude, a.Accuracy, a.CreatedAt, a.UpdatedAt, a.HandledByName, a.HandledAt, a.Note,
                ride.Dto(), passenger, driver);
        }).ToList();
    }

    [HttpPost("api/admin/safety/{id:guid}"), Authorize(Roles = "Admin")]
    public async Task<AlertSummary> Handle(Guid id, AlertAction r, CancellationToken ct)
    {
        var actor = await access.Require(UserId, "rides.manage", ct);
        var note = Text(r.Note, 300);
        var alert = await db.SafetyAlerts.SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw new ApiException(404, "Alert not found.");
        if (alert.Status == Resolved) throw new ApiException(409, "This alert is already resolved.");
        if (r.Action == "resolve" && note is null) throw new ApiException(400, "Add a note describing how the alert was resolved.");
        var next = r.Action == "resolve" ? Resolved : Acknowledged;
        if (alert.Status == next) return new(alert.Id, alert.Status, alert.CreatedAt, alert.HandledAt);
        alert.Status = next;
        alert.HandledById = actor.UserId;
        alert.HandledByName = actor.FullName;
        alert.HandledAt = DateTimeOffset.UtcNow;
        if (note is not null) alert.Note = note;
        db.AdminAudits.Add(new AdminAudit { ActorId = actor.UserId, ActorName = actor.FullName, Resource = "safety", TargetId = alert.Id,
            Action = next == Resolved ? "Resolved SOS alert" : "Acknowledged SOS alert", Reason = note ?? "" });
        await db.SaveChangesAsync(ct);
        return new(alert.Id, alert.Status, alert.CreatedAt, alert.HandledAt);
    }
}

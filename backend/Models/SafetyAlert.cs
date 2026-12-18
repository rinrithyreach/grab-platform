namespace Grab.Api.Models;

/// <summary>
/// An SOS raised from a ride by its passenger, driver or ride merchant. Operations staff acknowledge and
/// resolve it. One unresolved alert exists per ride and reporter; pressing SOS again updates it.
/// </summary>
public class SafetyAlert
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RideId { get; set; }
    public Guid ReporterId { get; set; }
    /// <summary>Customer, Driver or Merchant.</summary>
    public string ReporterRole { get; set; } = "";
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public double? Accuracy { get; set; }
    public string? Message { get; set; }
    /// <summary>Open, Acknowledged or Resolved.</summary>
    public string Status { get; set; } = "Open";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? HandledById { get; set; }
    public string? HandledByName { get; set; }
    public DateTimeOffset? HandledAt { get; set; }
    public string? Note { get; set; }
    public byte[] Version { get; set; } = [];
}

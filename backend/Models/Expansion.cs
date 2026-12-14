using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Models;

public class ProductChoice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ListingId { get; set; }
    [MaxLength(45)] public string Name { get; set; } = "";
    [Precision(12,2)] public decimal Price { get; set; }
    public int Stock { get; set; }
    [Timestamp] public byte[] Version { get; set; } = [];
}

public class Submission
{
    [Key, MaxLength(64)] public string Key { get; set; } = "";
    [MaxLength(64)] public string Fingerprint { get; set; } = "";
    public string Receipt { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class LoyaltyMember
{
    [Key] public Guid UserId { get; set; }
    [MaxLength(12)] public string Code { get; set; } = Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
    public Guid? InvitedBy { get; set; }
    public Guid? BonusOrderId { get; set; }
    public int Points { get; set; }
    [Timestamp] public byte[] Version { get; set; } = [];
}

public class CommissionRule
{
    [Key, MaxLength(20)] public string Id { get; set; } = "orders";
    [Precision(5,2)] public decimal Rate { get; set; }
    [Timestamp] public byte[] Version { get; set; } = [];
}

public class Earning
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public Guid UserId { get; set; }
    public bool Demo { get; set; }
    public bool Refund { get; set; }
    [MaxLength(16)] public string Source { get; set; } = "";
    [Precision(16,2)] public decimal Gross { get; set; }
    [Precision(16,2)] public decimal Fee { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class Payout
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public bool Demo { get; set; }
    [Precision(16,2)] public decimal Amount { get; set; }
    [MaxLength(16)] public string Status { get; set; } = "Pending";
    [MaxLength(120)] public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DecidedAt { get; set; }
    [Timestamp] public byte[] Version { get; set; } = [];
}

public class ConversationPost
{
    public long Id { get; set; }
    public Guid BookingId { get; set; }
    public Guid AuthorId { get; set; }
    [MaxLength(12)] public string Role { get; set; } = "";
    [MaxLength(600)] public string Text { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class PushDevice
{
    [Key, MaxLength(64)] public string Id { get; set; } = "";
    public Guid UserId { get; set; }
    public int SecurityVersion { get; set; }
    [MaxLength(2048)] public string Endpoint { get; set; } = "";
    [MaxLength(128)] public string Key { get; set; } = "";
    [MaxLength(64)] public string Auth { get; set; } = "";
}

public class PushNotice
{
    public long Id { get; set; }
    public Guid UserId { get; set; }
    [MaxLength(64)] public string Title { get; set; } = "";
    [MaxLength(32)] public string Path { get; set; } = "";
    public int Attempts { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

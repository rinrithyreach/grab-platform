using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Models;

public class RecoveryCode
{
    [Key] public Guid UserId { get; set; }
    [MaxLength(64)] public string Digest { get; set; } = "";
    public int SecurityVersion { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    [Timestamp] public byte[] Version { get; set; } = [];
}

public class MerchantFeedback
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid MerchantId { get; set; }
    public Guid CustomerId { get; set; }
    public Guid? OrderId { get; set; }
    public Guid? RideId { get; set; }
    public Guid? ListingId { get; set; }
    public bool IsHidden { get; set; }
    public int Rating { get; set; }
    [MaxLength(1000)] public string Comment { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class SupportTicket
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    [MaxLength(120)] public string Subject { get; set; } = "";
    [MaxLength(2000)] public string Message { get; set; } = "";
    [MaxLength(2000)] public string? Reply { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ResolvedAt { get; set; }
    [Timestamp] public byte[] Version { get; set; } = [];
}

public class Wallet
{
    public DateTimeOffset? UnlimitedUntil { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public bool Demo { get; set; }
    [Precision(16, 2)] public decimal Balance { get; set; }
    [Timestamp] public byte[] Version { get; set; } = [];
}

public class WalletEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WalletId { get; set; }
    public Guid Reference { get; set; }
    [MaxLength(16)] public string Kind { get; set; } = "";
    [MaxLength(180)] public string Description { get; set; } = "";
    [Precision(16, 2)] public decimal Amount { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class WalletTopUp
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public bool Demo { get; set; }
    [MaxLength(12)] public string Status { get; set; } = "pending";
    [MaxLength(600)] public string Qr { get; set; } = "";
    [MaxLength(128)] public string? PaymentHash { get; set; }
    [Precision(12, 2)] public decimal Amount { get; set; }
    [Precision(12, 2)] public decimal PaidAmount { get; set; }
    public PaymentCurrency Currency { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? PaidAt { get; set; }
    [Timestamp] public byte[] Version { get; set; } = [];
}

public class RefundRequest
{
    public Guid? LineId { get; set; }
    public decimal? Amount { get; set; }
    [Key] public Guid OrderId { get; set; }
    [MaxLength(500)] public string Reason { get; set; } = "";
    [MaxLength(300)] public string? Response { get; set; }
    [MaxLength(12)] public string Status { get; set; } = "Pending";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DecidedAt { get; set; }
    [Timestamp] public byte[] Version { get; set; } = [];
}

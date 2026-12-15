using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Models;

public class FoodGroup
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid HostId { get; set; }
    public Guid MerchantId { get; set; }
    public Guid? OrderId { get; set; }
    [MaxLength(300)] public string Address { get; set; } = "";
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; } = DateTimeOffset.UtcNow.AddHours(2);
    public bool Cancelled { get; set; }
    public bool Locked { get; set; }
    public bool Demo { get; set; }
    public int Revision { get; set; }
    public List<FoodGroupMember> People { get; set; } = [];
}

public class FoodGroupMember
{
    // Also the unique reference for this member's payment and its reversal.
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GroupId { get; set; }
    public Guid UserId { get; set; }
    public int Seat { get; set; }
    [MaxLength(32)] public string Name { get; set; } = "";
    public string ItemsJson { get; set; } = "[]";
    [Precision(16, 2)] public decimal Fee { get; set; }
    [Precision(16, 2)] public decimal Discount { get; set; }
    [Precision(16, 2)] public decimal Amount { get; set; }
    public bool Approved { get; set; }
    public Guid? WalletId { get; set; }
}

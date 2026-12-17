using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Models;

public class Gift
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid Sender { get; set; }
    public Guid Recipient { get; set; }
    [Precision(12, 2)] public decimal Amount { get; set; }
    [MaxLength(140)] public string Message { get; set; } = "";
    public DateTimeOffset? Redeemed { get; set; }
    [Timestamp] public byte[] Version { get; set; } = [];
}

public class Branch
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid MerchantId { get; set; }
    [MaxLength(80)] public string Name { get; set; } = "";
    [MaxLength(180)] public string Address { get; set; } = "";
    public bool Open { get; set; } = true;
}

public class Ingredient
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid MerchantId { get; set; }
    [MaxLength(80)] public string Name { get; set; } = "";
    [MaxLength(120)] public string Supplier { get; set; } = "";
    public int Stock { get; set; }
    public int Threshold { get; set; }
    public int Batch { get; set; }
    [Precision(12, 4)] public decimal UnitCost { get; set; }
    [Timestamp] public byte[] Version { get; set; } = [];
}

[PrimaryKey(nameof(ListingId), nameof(IngredientId))]
public class Recipe
{
    public Guid ListingId { get; set; }
    public Guid IngredientId { get; set; }
    public int Units { get; set; }
}

public class SupplyOrder
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid IngredientId { get; set; }
    public int Units { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? Received { get; set; }
    [Timestamp] public byte[] Version { get; set; } = [];
}

public class Expense
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid MerchantId { get; set; }
    [MaxLength(120)] public string Name { get; set; } = "";
    [Precision(12, 2)] public decimal Amount { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class DamageClaim
{
    [Key] public Guid StopId { get; set; }
    public Guid CustomerId { get; set; }
    [MaxLength(500)] public string Reason { get; set; } = "";
    public byte[] Photo { get; set; } = [];
    [Precision(12, 2)] public decimal Amount { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "Pending";
    [MaxLength(300)] public string? Reply { get; set; }
    [Timestamp] public byte[] Version { get; set; } = [];
}

public class ShoppingEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CustomerId { get; set; }
    public Guid ListingId { get; set; }
    public bool Added { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

namespace Grab.Api.Models;

public enum MerchantServiceKind { GrabRide, GrabFood, GrabExpress }

public class Merchant
{
    public int KitchenLimit { get; set; }
    public Guid? KitchenRevision { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public MerchantServiceKind Service { get; set; }
    public string Approval { get; set; } = "Pending";
    public string? ApprovalNote { get; set; }
    public string BusinessName { get; set; } = "";
    public string OwnerName { get; set; } = "";
    public string ContactPhone { get; set; } = "";
    public string? Email { get; set; }
    public string Address { get; set; } = "";
    public double? PickupLatitude { get; set; }
    public double? PickupLongitude { get; set; }
    public string City { get; set; } = "";
    public string Category { get; set; } = "";
    public string Description { get; set; } = "";
    public DeliveryVehicleType CourierVehicle { get; set; }
    public DateTimeOffset? PausedUntil { get; set; }
    public string OpeningHours { get; set; } = "";
    public string? MotorcycleLicensePlate { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class MerchantListing
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid MerchantId { get; set; }
    public Merchant Merchant { get; set; } = null!;
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal Price { get; set; }
    public List<ProductChoice> Choices { get; set; } = [];
    public string? AddOnsJson { get; set; }
    public int LowStockThreshold { get; set; } = 5;
    public string? Gallery { get; set; }
    public Guid ImageId { get; set; }
    public Guid? CategoryId { get; set; }
    public ProductCategory? Category { get; set; }
    public bool IsPublished { get; set; }
    // Null keeps existing listings available without quantity tracking.
    public int? Stock { get; set; }
    public bool ShowInSlideshow { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class MerchantImage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid MerchantId { get; set; }
    public string ContentType { get; set; } = "";
    public bool IsDeliveryProof { get; set; }
    public byte[] Data { get; set; } = [];
}

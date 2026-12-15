using System.ComponentModel.DataAnnotations;

namespace Grab.Api.Models;

public class StockMovement
{
    public long Id { get; set; }
    public Guid ListingId { get; set; }
    public Guid? ChoiceId { get; set; }
    [MaxLength(45)] public string? Variant { get; set; }
    public int? Before { get; set; }
    public int? After { get; set; }
    [MaxLength(16)] public string Reason { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

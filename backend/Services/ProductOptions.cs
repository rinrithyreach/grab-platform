using System.Text.Json;
using Grab.Api.DTOs;
using Grab.Api.Middleware;

namespace Grab.Api.Services;

internal static class ProductOptions
{
    public static List<ProductAddOn> Read(string? data) =>
        data == null ? [] : JsonSerializer.Deserialize<List<ProductAddOn>>(data) ?? [];

    public static string? Save(List<ProductAddOn> inputs, string? previous)
    {
        var known = Read(previous).Select(o => o.Id).ToHashSet();
        var options = new List<ProductAddOn>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var input in inputs)
        {
            if (input == null || string.IsNullOrWhiteSpace(input.Name) || input.Price is < 0 or > 1000 ||
                decimal.Round(input.Price, 2) != input.Price || !names.Add(input.Name.Trim()))
                throw new ApiException(400, "Use unique add-on names and prices between $0 and $1,000 with up to two decimals.");
            if (input.Id != Guid.Empty && !known.Remove(input.Id))
                throw new ApiException(409, "Add-ons changed. Reopen the listing before saving.");
            options.Add(input with {
                Id = input.Id == Guid.Empty ? Guid.NewGuid() : input.Id,
                Name = input.Name.Trim(), Group = string.IsNullOrWhiteSpace(input.Group) ? null : input.Group.Trim()
            });
        }
        return Snapshot(options);
    }

    public static List<ProductAddOn> Select(string? data, string key)
    {
        if (key.Length == 0) return [];
        var ids = key.Split(',').Select(Guid.Parse).ToHashSet();
        var selected = Read(data).Where(a => ids.Contains(a.Id)).ToList();
        if (selected.Count != ids.Count)
            throw new ApiException(409, "A selected add-on is unavailable. Review your cart.");
        if (selected.Where(a => a.Group != null).GroupBy(a => a.Group, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
            throw new ApiException(400, "Choose only one add-on per group.");
        return selected;
    }

    public static string? Snapshot(List<ProductAddOn> options) =>
        options.Count == 0 ? null : JsonSerializer.Serialize(options);

    public static MerchantOrderItemDto Receipt(Models.MerchantOrderItem item)
    {
        var options = Read(item.AddOnsJson);
        var title = options.Count == 0 ? item.Title : item.Title + " · " + string.Join(", ", options.Select(a => a.Name));
        return new(item.ListingId, title, item.UnitPrice, item.Quantity, item.UnitPrice * item.Quantity, item.ChoiceId, options);
    }
}

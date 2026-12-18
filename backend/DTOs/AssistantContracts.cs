using System.ComponentModel.DataAnnotations;

namespace Grab.Api.DTOs;

/// <summary>One earlier message. The app sends the visible conversation back each time; nothing is stored on the server.</summary>
public record AssistantMessage(
    [Required, RegularExpression("^(user|assistant)$")] string Role,
    [Required, StringLength(2000, MinimumLength = 1)] string Text);

public record AssistantChatRequest(
    [Required, MinLength(1), MaxLength(12)] List<AssistantMessage> Messages,
    [RegularExpression("^(en|km)$")] string? Lang = "en");

/// <summary>Products are the ones the assistant chose to show, as current store data (price, stock, open state).</summary>
public record AssistantChatResponse(string Message, List<MerchantOfferDto> Products, bool Refused = false);

public record AssistantStatusDto(bool Available, string Model);

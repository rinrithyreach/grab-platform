using Grab.Api.DTOs;
using Grab.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Grab.Api.Controllers;

/// <summary>The AI shopping assistant. Guests may use it; nothing is stored, and the app answers on the device on a 503.</summary>
[ApiController, Route("api/assistant")]
public class AssistantController(ShoppingAssistant assistant) : ApiControllerBase
{
    [HttpGet]
    public AssistantStatusDto Status() => assistant.Status();

    [HttpPost("chat"), EnableRateLimiting("assistant")]
    public Task<AssistantChatResponse> Chat(AssistantChatRequest request, CancellationToken ct) => assistant.Chat(request, ct);
}

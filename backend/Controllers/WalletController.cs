using Grab.Api.Services;
using Grab.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Grab.Api.Controllers;

[ApiController, Route("api/wallet"), Authorize(Roles="Customer")]
public class WalletController(WalletService wallet) : ApiControllerBase
{
    public record TopUp(decimal Amount, PaymentCurrency Currency);
    [HttpGet]
    public Task<object> Balance(CancellationToken ct) => wallet.Read(UserId, ct);

    [HttpPost("topups"), EnableRateLimiting("delivery-booking")]
    public async Task<IActionResult> Create(TopUp request, CancellationToken ct) => StatusCode(201, await wallet.Create(UserId, request.Amount, request.Currency, ct));

    [HttpGet("topups/{id:guid}"), EnableRateLimiting("delivery-quote")]
    public Task<object> Check(Guid id, CancellationToken ct) => wallet.Check(UserId, id, false, false, ct);

    [HttpPost("topups/{id:guid}/simulate"), EnableRateLimiting("delivery-booking")]
    public Task<object> Simulate(Guid id, CancellationToken ct) => wallet.Check(UserId, id, true, false, ct);

    [HttpPost("topups/{id:guid}/cancel"), EnableRateLimiting("delivery-quote")]
    public Task<object> Cancel(Guid id, CancellationToken ct) => wallet.Check(UserId, id, false, true, ct);
}

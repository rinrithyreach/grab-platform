using Grab.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Grab.Api.Controllers;

[ApiController, Authorize(Roles = "Customer"), Route("api/food-groups")]
public sealed class FoodGroupsController(FoodGroupService groups) : ApiControllerBase
{
    [HttpGet]
    public Task<object> Mine(CancellationToken ct) => groups.Mine(UserId, ct);

    [HttpGet("{id:guid}")]
    public Task<object> Get(Guid id, CancellationToken ct) => groups.Read(UserId, id, ct);

    [HttpPost, EnableRateLimiting("delivery-booking")]
    public Task<object> Create(StartGroup input, CancellationToken ct) => groups.Create(UserId, input, ct);

    [HttpPost("{id:guid}")]
    public Task<object> Change(Guid id, GroupChange input, CancellationToken ct) => groups.Change(UserId, id, input, ct);
}

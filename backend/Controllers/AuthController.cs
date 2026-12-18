using Grab.Api.DTOs;
using Grab.Api.Interfaces;
using Grab.Api.Middleware;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
namespace Grab.Api.Controllers;
[ApiController, Route("api/auth")]
public class AuthController(IAuthService auth) : ApiControllerBase
{
    [HttpPost("register"), EnableRateLimiting("auth"), ProducesResponseType<AuthResponse>(201)]
    public async Task<ActionResult<AuthResponse>> Register(RegisterRequest r, CancellationToken ct) => StatusCode(201, await auth.Register(r, ct));
    [HttpPost("login"), EnableRateLimiting("auth")]
    public Task<AuthResponse> Login(LoginRequest r, CancellationToken ct) => auth.Login(r, ct);
    [HttpPost("admin/login"), EnableRateLimiting("auth")]
    public Task<AuthResponse> AdminLogin(AdminLoginRequest r, CancellationToken ct) => auth.AdminLogin(r, ct);
    [Authorize, HttpGet("me")]
    public Task<UserDto> Me(CancellationToken ct) => auth.Me(UserId, ct);
    [Authorize, HttpPatch("me")]
    public Task<UserDto> UpdateProfile(UpdateProfileRequest r, CancellationToken ct) => auth.UpdateProfile(UserId, r, ct);

    // The refresh cookie is SameSite=Strict. Requiring a custom header as well means a
    // cross-origin page cannot call these without a CORS preflight, which it fails.
    private void RequireScriptRequest()
    {
        if (!Request.Headers.ContainsKey("X-Requested-With"))
            throw new ApiException(400, "Send session requests from the Grab web app.");
    }

    /// <summary>Exchange this browser's renewable sign-in cookie for a new access token.</summary>
    [HttpPost("session/refresh"), AllowAnonymous, EnableRateLimiting("session")]
    public Task<AuthResponse> Refresh(SessionRequest r, CancellationToken ct)
    {
        RequireScriptRequest();
        return auth.Refresh(r.UserId, ct);
    }

    /// <summary>A new tab continues the browser's most recent renewable sign-in.</summary>
    [HttpPost("session/resume"), AllowAnonymous, EnableRateLimiting("session")]
    public Task<AuthResponse> Resume(CancellationToken ct)
    {
        RequireScriptRequest();
        return auth.Resume(ct);
    }

    /// <summary>Ends the renewable sign-in. Works after the access token has expired.</summary>
    [HttpPost("session/logout"), AllowAnonymous, EnableRateLimiting("session")]
    public async Task<IActionResult> SignOut(SessionRequest r, CancellationToken ct)
    {
        RequireScriptRequest();
        await auth.SignOut(r.UserId, ct);
        return NoContent();
    }
}

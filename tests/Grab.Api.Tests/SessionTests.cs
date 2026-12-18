using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Grab.Api.Data;
using Grab.Api.DTOs;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Grab.Api.Tests;

public partial class ApiTests
{
    private static HttpClient CookielessClient(ApiFactory f) => f.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

    private static string CookieName(Guid userId) => "grab_rt_" + userId.ToString("N");

    /// <summary>The full Set-Cookie header for this account's refresh cookie, or null.</summary>
    private static string? SetCookie(HttpResponseMessage response, Guid userId) =>
        response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.FirstOrDefault(v => v.StartsWith(CookieName(userId) + "=", StringComparison.Ordinal)) : null;

    /// <summary>"name=value", as a browser would send it back.</summary>
    private static string CookiePair(string setCookie) => setCookie.Split(';')[0];

    private static async Task<HttpResponseMessage> Session(HttpClient c, string action, Guid userId, string? cookie, bool scripted = true)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/auth/session/{action}") { Content = JsonContent.Create(new { userId }) };
        if (cookie is not null) request.Headers.Add("Cookie", cookie);
        if (scripted) request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return await c.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> PostLogin(HttpClient c, string path, object body, string? cookiePath = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        if (cookiePath is not null) request.Headers.Add("X-Auth-Cookie-Path", cookiePath);
        return await c.SendAsync(request);
    }

    private static async Task<HttpStatusCode> MeStatus(HttpClient c, string accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return (await c.SendAsync(request)).StatusCode;
    }

    [Fact]
    public async Task Sign_in_cookie_renews_rotates_and_ends_the_family_when_an_old_token_returns()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var c = CookielessClient(f);
        var phone = $"+855{System.Security.Cryptography.RandomNumberGenerator.GetInt32(20000000, 99999999)}";
        var registered = await PostLogin(c, "/api/auth/register", new RegisterRequest(phone, f.Password), "/backend/api/auth/session");
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        var auth = await Read<AuthResponse>(registered);
        Assert.NotNull(auth.RefreshExpiresAt);
        var first = SetCookie(registered, auth.User.Id)!;
        var lower = first.ToLowerInvariant();
        Assert.Contains("httponly", lower);
        Assert.Contains("samesite=strict", lower);
        Assert.Contains("path=/backend/api/auth/session", lower);

        // Script requests only: a form post or link from another site has no custom header.
        Assert.Equal(HttpStatusCode.BadRequest, (await Session(c, "refresh", auth.User.Id, CookiePair(first), scripted: false)).StatusCode);

        var renewed = await Session(c, "refresh", auth.User.Id, CookiePair(first));
        Assert.Equal(HttpStatusCode.OK, renewed.StatusCode);
        var renewal = await Read<AuthResponse>(renewed);
        Assert.Equal(auth.User.Id, renewal.User.Id);
        Assert.Equal(HttpStatusCode.OK, await MeStatus(c, renewal.AccessToken));
        var second = SetCookie(renewed, auth.User.Id)!;
        Assert.NotEqual(CookiePair(first), CookiePair(second));

        // Another tab presenting the token that was just replaced gets an access token, not a new cookie.
        var parallel = await Session(c, "refresh", auth.User.Id, CookiePair(first));
        Assert.Equal(HttpStatusCode.OK, parallel.StatusCode);
        Assert.Null(SetCookie(parallel, auth.User.Id));

        // Later, the replaced token is treated as stolen: the whole sign-in ends.
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GrabDbContext>();
            await db.RefreshSessions.Where(x => x.UserId == auth.User.Id && x.ReplacedAt != null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.ReplacedAt, DateTimeOffset.UtcNow.AddMinutes(-5)));
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await Session(c, "refresh", auth.User.Id, CookiePair(first))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Session(c, "refresh", auth.User.Id, CookiePair(second))).StatusCode);

        // A cookie for one account cannot renew another account.
        using var otherClient = CookielessClient(f);
        var other = await Register(otherClient, f.Password);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Session(c, "refresh", other.User.Id, CookiePair(second).Replace(CookieName(auth.User.Id), CookieName(other.User.Id)))).StatusCode);

        // An unexpected cookie path falls back to the API's own session path.
        var login = await PostLogin(c, "/api/auth/login", new LoginRequest(phone, f.Password), "/elsewhere");
        Assert.Contains("path=/api/auth/session", SetCookie(login, auth.User.Id)!.ToLowerInvariant());
    }

    [Fact]
    public async Task Password_change_logout_and_wrong_role_sign_in_end_or_withhold_renewal()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var c = CookielessClient(f);
        var account = await Register(c, f.Password);
        var phone = account.User.PhoneNumber;

        // A customer using the merchant sign-in is refused before any cookie is issued.
        var merchantLogin = await PostLogin(c, "/api/merchants/login", new LoginRequest(phone, f.Password));
        Assert.Equal(HttpStatusCode.Forbidden, merchantLogin.StatusCode);
        Assert.Null(SetCookie(merchantLogin, account.User.Id));

        var login = await PostLogin(c, "/api/auth/login", new LoginRequest(phone, f.Password));
        var cookie = CookiePair(SetCookie(login, account.User.Id)!);
        var session = await Read<AuthResponse>(login);
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/api/auth/password", new { currentPassword = f.Password, newPassword = f.Password + "new" })).StatusCode);
        c.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await Session(c, "refresh", account.User.Id, cookie)).StatusCode);

        var again = await PostLogin(c, "/api/auth/login", new LoginRequest(phone, f.Password + "new"));
        var fresh = CookiePair(SetCookie(again, account.User.Id)!);
        Assert.Equal(HttpStatusCode.OK, (await Session(c, "refresh", account.User.Id, fresh)).StatusCode);
        var signedOut = await Session(c, "logout", account.User.Id, fresh);
        Assert.Equal(HttpStatusCode.NoContent, signedOut.StatusCode);
        Assert.Contains("expires=thu, 01 jan 1970", SetCookie(signedOut, account.User.Id)!.ToLowerInvariant());
        Assert.Equal(HttpStatusCode.Unauthorized, (await Session(c, "refresh", account.User.Id, fresh)).StatusCode);
    }

    [Fact]
    public async Task A_new_tab_resumes_the_most_recent_valid_sign_in()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var c = CookielessClient(f);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Session(c, "resume", Guid.Empty, null)).StatusCode);

        var first = await PostLogin(c, "/api/auth/register", new RegisterRequest($"+855{System.Security.Cryptography.RandomNumberGenerator.GetInt32(20000000, 99999999)}", f.Password));
        var a = await Read<AuthResponse>(first);
        await Task.Delay(20);
        var second = await PostLogin(c, "/api/auth/register", new RegisterRequest($"+855{System.Security.Cryptography.RandomNumberGenerator.GetInt32(20000000, 99999999)}", f.Password));
        var b = await Read<AuthResponse>(second);
        var cookieA = CookiePair(SetCookie(first, a.User.Id)!);
        var cookieB = CookiePair(SetCookie(second, b.User.Id)!);
        var jar = $"{cookieA}; {cookieB}; unrelated=1";

        var resumed = await Session(c, "resume", Guid.Empty, jar);
        Assert.Equal(HttpStatusCode.OK, resumed.StatusCode);
        Assert.Equal(b.User.Id, (await Read<AuthResponse>(resumed)).User.Id);
        cookieB = CookiePair(SetCookie(resumed, b.User.Id)!);

        Assert.Equal(HttpStatusCode.NoContent, (await Session(c, "logout", b.User.Id, cookieB)).StatusCode);
        var fallback = await Session(c, "resume", Guid.Empty, $"{cookieA}; {cookieB}");
        Assert.Equal(HttpStatusCode.OK, fallback.StatusCode);
        Assert.Equal(a.User.Id, (await Read<AuthResponse>(fallback)).User.Id);
    }
}

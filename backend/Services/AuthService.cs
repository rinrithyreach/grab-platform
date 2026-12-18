using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Grab.Api.Configuration;
using Grab.Api.Data;
using Grab.Api.DTOs;
using Grab.Api.Interfaces;
using Grab.Api.Middleware;
using Grab.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Grab.Api.Services;
public partial class AuthService(GrabDbContext db, IPasswordHasher<User> hasher, LoginPasswordVerifier passwords,
    IOptions<JwtSettings> settings, PlatformSettingsService platform, IHttpContextAccessor http) : IAuthService
{
    public const string CookiePrefix = "grab_rt_";
    public const string CookiePathHeader = "X-Auth-Cookie-Path";
    /// <summary>Parallel tabs may present the token that was replaced a moment ago.</summary>
    private static readonly TimeSpan ReuseGrace = TimeSpan.FromSeconds(30);

    public async Task<AuthResponse> Register(RegisterRequest r, CancellationToken ct)
    {
        await platform.RequireRegistration(false, ct);
        var phone = PhoneNumbers.Normalize(r.PhoneNumber)
            ?? throw new ApiException(400, "Enter a valid phone number, for example 012345678 or +85512345678.");
        if (await db.Users.AnyAsync(x => x.PhoneNumber == phone, ct)) throw new ApiException(409, "Phone number is already registered. Sign in instead.");
        var user = new User { FullName = "Customer", PhoneNumber = phone };
        user.PasswordHash = hasher.HashPassword(user, r.Password);
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        return await SignIn(user, ct);
    }
    public async Task<AuthResponse> Login(LoginRequest r, CancellationToken ct, Role? requiredRole = null)
    {
        var phone = PhoneNumbers.Normalize(r.PhoneNumber)
            ?? throw new ApiException(400, "Enter a valid phone number, for example 012345678 or +85512345678.");
        var user = await db.Users.SingleOrDefaultAsync(x => x.PhoneNumber == phone, ct);
        var result = passwords.Verify(user, r.Password);
        if (user is null || result == PasswordVerificationResult.Failed) throw new ApiException(401, "Invalid phone number or password.");
        if (requiredRole is Role role && user.Role != role)
            throw new ApiException(403, $"Use a {role.ToString().ToLowerInvariant()} account to sign in here.");
        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = hasher.HashPassword(user, r.Password);
            await db.SaveChangesAsync(ct);
        }
        await db.Entry(user).Reference(x => x.ProfilePhoto).LoadAsync(ct);
        return await SignIn(user, ct);
    }
    public async Task<AuthResponse> AdminLogin(AdminLoginRequest r, CancellationToken ct)
    {
        var email = r.Email.Trim().ToLowerInvariant();
        var user = await db.Users.SingleOrDefaultAsync(x => x.Email == email && x.Role == Role.Admin, ct);
        var result = passwords.Verify(user, r.Password);
        if (user is null || result == PasswordVerificationResult.Failed)
            throw new ApiException(401, "Invalid administrator email or password.");
        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = hasher.HashPassword(user, r.Password);
        }
        user.LastLoginAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        await db.Entry(user).Reference(x => x.ProfilePhoto).LoadAsync(ct);
        return await SignIn(user, ct);
    }
    public async Task<AuthResponse> RegisterMerchant(MerchantRegisterRequest r, CancellationToken ct)
    {
        await platform.RequireRegistration(true, ct);
        var phone = PhoneNumbers.Normalize(r.PhoneNumber)
            ?? throw new ApiException(400, "Enter a valid sign-in phone number.");
        if (await db.Users.AnyAsync(x => x.PhoneNumber == phone, ct))
            throw new ApiException(409, "Phone number is already registered. Use a separate phone number for your merchant account.");
        var merchant = new Merchant();
        var profile = r.Profile.Service == MerchantServiceKind.GrabRide ? r.Profile with { ContactPhone = phone } : r.Profile;
        MerchantService.ApplyProfile(merchant, profile);
        var user = new User { FullName = merchant.OwnerName, PhoneNumber = phone, Role = Role.Merchant };
        user.PasswordHash = hasher.HashPassword(user, r.Password);
        merchant.UserId = user.Id;
        db.Users.Add(user);
        db.Merchants.Add(merchant);
        await db.SaveChangesAsync(ct);
        return await SignIn(user, ct);
    }
    public async Task<UserDto> Me(Guid id, CancellationToken ct) =>
        (await db.Users.AsNoTracking().Include(x => x.ProfilePhoto).SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new ApiException(401, "User no longer exists.")).Dto();
    public async Task<UserDto> UpdateProfile(Guid id, UpdateProfileRequest r, CancellationToken ct)
    {
        var name = r.FullName.Trim();
        if (name.Length is < 2 or > 120 || name.Any(char.IsControl))
            throw new ApiException(400, "Enter a name between 2 and 120 characters without control characters.");
        var user = await db.Users.Include(x => x.ProfilePhoto).SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new ApiException(401, "User no longer exists.");
        user.FullName = name;
        await db.SaveChangesAsync(ct);
        return user.Dto();
    }
    internal AuthResponse Token(User u)
    {
        var s = settings.Value;
        var expires = DateTimeOffset.UtcNow.AddMinutes(s.ExpiryMinutes);
        var token = new JwtSecurityToken(s.Issuer, s.Audience,
            [new Claim("sub", u.Id.ToString()), new Claim("role", u.Role.ToString()), new Claim("ver", u.SecurityVersion.ToString()), new Claim("jti", Guid.NewGuid().ToString())],
            expires: expires.UtcDateTime,
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(s.SigningKey)), SecurityAlgorithms.HmacSha256));
        return new(new JwtSecurityTokenHandler().WriteToken(token), expires, u.Dto());
    }

    // ---------- Renewable sign-ins ----------
    // The access token stays short-lived and is kept by the tab. A random refresh token is
    // stored in an HttpOnly, SameSite=Strict cookie named per account, so tabs signed in to
    // different accounts in one browser keep their own sign-in.

    private static string Digest(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    internal static string CookieName(Guid userId) => CookiePrefix + userId.ToString("N");

    [GeneratedRegex(@"^/(?:[A-Za-z0-9._~-]+/){0,8}api/auth/session$")]
    private static partial Regex SessionPath();

    /// <summary>
    /// The browser may reach the API through a path prefix (the frontend's /backend proxy),
    /// so the frontend says where the session endpoints appear to it. Anything unexpected
    /// falls back to the API's own path.
    /// </summary>
    private static string CookiePath(HttpContext context)
    {
        var requested = context.Request.Headers[CookiePathHeader].ToString();
        return requested.Length <= 200 && SessionPath().IsMatch(requested) ? requested : "/api/auth/session";
    }

    private static CookieOptions Cookie(HttpContext context, DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Secure = context.Request.IsHttps || string.Equals(context.Request.Headers["X-Forwarded-Proto"], "https", StringComparison.OrdinalIgnoreCase),
        Path = CookiePath(context),
        Expires = expires,
        IsEssential = true,
    };

    private void ClearCookie(Guid userId)
    {
        if (http.HttpContext is { } context)
            context.Response.Cookies.Delete(CookieName(userId), Cookie(context, null));
    }

    /// <summary>Issues an access token plus a new renewable sign-in for this browser.</summary>
    internal async Task<AuthResponse> SignIn(User user, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        // Housekeeping: forget this account's sign-ins that can no longer be used. Replaced and
        // revoked tokens are kept for a day so a reused token is still recognised as reuse.
        var dayAgo = now.AddDays(-1);
        await db.RefreshSessions.Where(x => x.UserId == user.Id && (x.FamilyExpiresAt <= now || x.ExpiresAt <= now
                || x.ReplacedAt < dayAgo || x.RevokedAt < dayAgo))
            .ExecuteDeleteAsync(ct);
        var family = Guid.NewGuid();
        return await Issue(user, family, now.AddDays(settings.Value.RefreshMaxDays), now, ct);
    }

    private async Task<AuthResponse> Issue(User user, Guid family, DateTimeOffset familyExpires, DateTimeOffset now, CancellationToken ct)
    {
        var access = Token(user);
        if (http.HttpContext is not { } context) return access;
        var token = Base64UrlTokens.New();
        var row = new RefreshSession
        {
            UserId = user.Id, FamilyId = family, TokenHash = Digest(token), SecurityVersion = user.SecurityVersion,
            Role = user.Role.ToString(), CreatedAt = now, FamilyExpiresAt = familyExpires,
            ExpiresAt = Min(now.AddDays(settings.Value.RefreshDays), familyExpires),
        };
        db.RefreshSessions.Add(row);
        await db.SaveChangesAsync(ct);
        context.Response.Cookies.Append(CookieName(user.Id), token, Cookie(context, row.ExpiresAt));
        return access with { RefreshExpiresAt = row.ExpiresAt };
    }

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;

    private async Task RevokeFamily(Guid userId, Guid family, DateTimeOffset now, CancellationToken ct) =>
        await db.RefreshSessions.Where(x => x.UserId == userId && x.FamilyId == family && x.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), ct);

    private ApiException Expired(Guid userId)
    {
        ClearCookie(userId);
        return new ApiException(401, "Your session has ended. Sign in again.");
    }

    public async Task<AuthResponse> Refresh(Guid userId, CancellationToken ct)
    {
        var token = http.HttpContext?.Request.Cookies[CookieName(userId)];
        if (string.IsNullOrEmpty(token) || token.Length > 128) throw Expired(userId);
        var now = DateTimeOffset.UtcNow;
        var hash = Digest(token);
        var row = await db.RefreshSessions.SingleOrDefaultAsync(x => x.TokenHash == hash && x.UserId == userId, ct);
        if (row is null || row.RevokedAt != null || row.ExpiresAt <= now || row.FamilyExpiresAt <= now) throw Expired(userId);
        var user = await db.Users.Include(x => x.ProfilePhoto).SingleOrDefaultAsync(x => x.Id == userId, ct);
        if (user is null || !user.IsActive || user.SecurityVersion != row.SecurityVersion || user.Role.ToString() != row.Role)
        {
            // A password change, role change, suspension or "sign out everywhere" ends every renewal.
            await RevokeFamily(userId, row.FamilyId, now, ct);
            throw Expired(userId);
        }
        if (row.ReplacedAt is DateTimeOffset replaced)
        {
            // Another tab renewed first and the browser already holds the new cookie.
            if (now - replaced <= ReuseGrace) return Token(user) with { RefreshExpiresAt = row.ExpiresAt };
            // An old token came back: assume it was copied and end this whole sign-in.
            await RevokeFamily(userId, row.FamilyId, now, ct);
            throw Expired(userId);
        }
        var dayAgo = now.AddDays(-1);
        await db.RefreshSessions.Where(x => x.FamilyId == row.FamilyId && x.ReplacedAt < dayAgo).ExecuteDeleteAsync(ct);
        row.ReplacedAt = now;
        try
        {
            return await Issue(user, row.FamilyId, row.FamilyExpiresAt, now, ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A parallel request replaced this token first; it set the new cookie.
            return Token(user) with { RefreshExpiresAt = row.ExpiresAt };
        }
    }

    /// <summary>
    /// A new tab has no access token yet. Continue this browser's most recent renewable
    /// sign-in, if any account still has one.
    /// </summary>
    public async Task<AuthResponse> Resume(CancellationToken ct)
    {
        var cookies = http.HttpContext?.Request.Cookies;
        var candidates = new Dictionary<string, Guid>();
        foreach (var (name, value) in cookies ?? Enumerable.Empty<KeyValuePair<string, string>>())
        {
            if (candidates.Count >= 10) break;
            if (name.StartsWith(CookiePrefix, StringComparison.Ordinal) && value.Length <= 128
                && Guid.TryParseExact(name[CookiePrefix.Length..], "N", out var id))
                candidates[Digest(value)] = id;
        }
        if (candidates.Count == 0) throw new ApiException(401, "No saved sign-in.");
        var now = DateTimeOffset.UtcNow;
        var hashes = candidates.Keys.ToList();
        var latest = await db.RefreshSessions.AsNoTracking()
            .Where(x => hashes.Contains(x.TokenHash) && x.RevokedAt == null && x.ReplacedAt == null && x.ExpiresAt > now && x.FamilyExpiresAt > now
                && db.Users.Any(u => u.Id == x.UserId && u.IsActive && u.SecurityVersion == x.SecurityVersion))
            .OrderByDescending(x => x.CreatedAt).Select(x => new { x.UserId, x.TokenHash }).FirstOrDefaultAsync(ct);
        if (latest is null || candidates[latest.TokenHash] != latest.UserId) throw new ApiException(401, "No saved sign-in.");
        return await Refresh(latest.UserId, ct);
    }

    public async Task SignOut(Guid userId, CancellationToken ct)
    {
        var token = http.HttpContext?.Request.Cookies[CookieName(userId)];
        if (!string.IsNullOrEmpty(token) && token.Length <= 128)
        {
            var hash = Digest(token);
            var row = await db.RefreshSessions.AsNoTracking().SingleOrDefaultAsync(x => x.TokenHash == hash && x.UserId == userId, ct);
            if (row is not null) await RevokeFamily(userId, row.FamilyId, DateTimeOffset.UtcNow, ct);
        }
        ClearCookie(userId);
    }
}

internal static class Base64UrlTokens
{
    /// <summary>256 random bits, safe to place in a cookie.</summary>
    public static string New() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

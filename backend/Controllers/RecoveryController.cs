using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using Grab.Api.Data;
using Grab.Api.Middleware;
using Grab.Api.Models;
using Grab.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Controllers;

[ApiController, Route("api/auth"), EnableRateLimiting("auth")]
public class RecoveryController(GrabDbContext db, IPasswordHasher<User> hasher, AdminAccessService access) : ApiControllerBase
{
    public record Credentials([Required, StringLength(128)] string CurrentPassword);
    public record Change([Required, StringLength(128)] string CurrentPassword, [Required, StringLength(128, MinimumLength=12)] string NewPassword);
    public record Reset([Required, StringLength(30)] string PhoneNumber, [Required, StringLength(64)] string Code,
        [Required, StringLength(128, MinimumLength=12)] string NewPassword);
    public record Assisted([Required, StringLength(30)] string PhoneNumber, [Required, StringLength(300, MinimumLength=3)] string Reason);

    private static string Digest(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private async Task<User> Verify(string password, CancellationToken ct)
    {
        var user = await db.Users.SingleAsync(x => x.Id == UserId, ct);
        if (hasher.VerifyHashedPassword(user, user.PasswordHash, password) == PasswordVerificationResult.Failed)
            throw new ApiException(400, "Current password is incorrect.");
        return user;
    }

    private async Task<object> Issue(User user, TimeSpan lifetime, CancellationToken ct)
    {
        var row = await db.RecoveryCodes.SingleOrDefaultAsync(x => x.UserId == user.Id, ct);
        if (row == null) db.RecoveryCodes.Add(row = new RecoveryCode { UserId = user.Id });
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        row.Digest = Digest(code);
        row.ExpiresAt = DateTimeOffset.UtcNow.Add(lifetime);
        row.SecurityVersion = user.SecurityVersion;
        await db.SaveChangesAsync(ct);
        return new { code, row.ExpiresAt };
    }

    [HttpPost("recovery-code"), Authorize(Roles = "Customer,Merchant,Driver")]
    public async Task<object> Backup(Credentials r, CancellationToken ct) =>
        await Issue(await Verify(r.CurrentPassword, ct), TimeSpan.FromDays(365), ct);

    [HttpPost("assisted-reset"), Authorize(Roles = "Admin")]
    public async Task<object> Assist(Assisted r, CancellationToken ct)
    {
        var admin = await access.RequireSuper(UserId, "Only a super administrator may issue a recovery code.", ct);
        var phone = PhoneNumbers.Normalize(r.PhoneNumber);
        var user = await db.Users.SingleOrDefaultAsync(x => x.PhoneNumber == phone && x.IsActive && x.Role != Role.Admin, ct)
            ?? throw new ApiException(404, "No eligible account found.");
        if (r.Reason.Trim().Length < 3) throw new ApiException(400, "Record how the account owner was verified.");
        db.AdminAudits.Add(new() { ActorId = UserId, ActorName = admin.FullName, Resource = "users", TargetId = user.Id,
            Action = "Issued a temporary recovery code", Reason = r.Reason.Trim() });
        return await Issue(user, TimeSpan.FromMinutes(15), ct);
    }

    private async Task<object> Replace(User user, string password, CancellationToken ct)
    {
        user.PasswordHash = hasher.HashPassword(user, password);
        user.SecurityVersion++;
        await db.SaveChangesAsync(ct);
        return new { saved = true };
    }

    [HttpPost("password"), Authorize(Roles = "Customer,Merchant,Driver")]
    public async Task<object> Password(Change r, CancellationToken ct) =>
        await Replace(await Verify(r.CurrentPassword, ct), r.NewPassword, ct);

    [HttpPost("reset-password"), AllowAnonymous]
    public async Task<object> Recover(Reset r, CancellationToken ct)
    {
        var phone = PhoneNumbers.Normalize(r.PhoneNumber);
        var hash = Digest(r.Code.Trim().ToUpperInvariant());
        var result = await (from u in db.Users join c in db.RecoveryCodes on u.Id equals c.UserId
            where u.IsActive && u.PhoneNumber == phone && u.Role != Role.Admin && u.SecurityVersion == c.SecurityVersion
                && c.Digest == hash && c.ExpiresAt > DateTimeOffset.UtcNow select new { u, c }).SingleOrDefaultAsync(ct)
            ?? throw new ApiException(400, "Invalid or expired recovery code.");
        db.RecoveryCodes.Remove(result.c);
        return await Replace(result.u, r.NewPassword, ct);
    }
}

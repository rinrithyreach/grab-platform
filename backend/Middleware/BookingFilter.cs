using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Grab.Api.Data;
using Grab.Api.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Grab.Api.Middleware;

// Keep the booking, any stock or wallet changes, and the encrypted retry receipt in one transaction.
public sealed class BookingFilter(GrabDbContext db, IDataProtectionProvider protection, IOptions<JsonOptions> json) : IAsyncActionFilter
{
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        var path = http.Request.Path.Value?.TrimEnd('/').ToLowerInvariant();
        if (!HttpMethods.IsPost(http.Request.Method) ||
            path is not ("/api/orders" or "/api/orders/multi" or "/api/orders/guest" or "/api/rides" or "/api/rides/guest" or "/api/deliveries" or "/api/wallet/topups" or "/api/plus/pay" or "/api/plus/meals" or "/api/plus/trips") ||
            !http.Request.Headers.TryGetValue("Idempotency-Key", out var raw))
        {
            await next();
            return;
        }
        if (!Guid.TryParse(raw.ToString(), out var nonce) || nonce == Guid.Empty)
            throw new ApiException(400, "Use a unique UUID for this booking.");
        var key = Hash($"{path}/{http.User.FindFirst("sub")?.Value}/{nonce}");
        var data = context.ActionArguments.Values.Single(v => v is not CancellationToken);
        var fingerprint = Hash(JsonSerializer.Serialize(data, json.Value.JsonSerializerOptions));
        var protector = protection.CreateProtector("booking.v1",key);
        var ct = http.RequestAborted;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var prior = await db.Submissions.FromSqlInterpolated($"SELECT * FROM [Submissions] WITH (UPDLOCK, HOLDLOCK) WHERE [Key]={key}").SingleOrDefaultAsync(ct);
        if (prior != null)
        {
            if (prior.Fingerprint != fingerprint) throw new ApiException(409,"Use a new request ID when changing a booking.");
            context.Result = new ContentResult { ContentType="application/json", StatusCode=201, Content=protector.Unprotect(prior.Receipt) };
            return;
        }
        var result = await next();
        if (result.Exception != null || result.Result is not ObjectResult { StatusCode: 201 } created) return;
        db.Submissions.Add(new Submission { Key=key, Fingerprint=fingerprint,
            Receipt=protector.Protect(JsonSerializer.Serialize(created.Value, json.Value.JsonSerializerOptions)) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}

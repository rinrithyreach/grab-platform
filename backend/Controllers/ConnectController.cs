using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using Grab.Api.Data;
using Grab.Api.Middleware;
using Grab.Api.Models;
using Grab.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Controllers;

[ApiController, Route("api"), Authorize]
public sealed class ConnectController(GrabDbContext db, PushKeys keys) : ApiControllerBase
{
    public record Chat([Required,StringLength(600)] string Text);
    public record Device([Required,StringLength(2048)] string Endpoint, [StringLength(128)] string? Key, [StringLength(64)] string? Auth);

    private async Task<Guid[]> Participants(Guid id, CancellationToken ct)
    {
        var order = await db.MerchantOrders.Where(o => o.Id == id && o.CustomerId.HasValue &&
                (o.Status == MerchantOrderStatus.Pending || o.Status == MerchantOrderStatus.Accepted || o.Status == MerchantOrderStatus.OnTheWay))
            .Select(o => new { o.CustomerId, Store=(Guid?)o.Merchant.UserId, o.DriverId }).SingleOrDefaultAsync(ct);
        var ride = await db.Rides.Where(r => r.Id == id && r.CustomerId.HasValue && (r.Status == RideStatus.Accepted || r.Status == RideStatus.InProgress))
            .Select(r => new { r.CustomerId, Store=r.Merchant == null ? null : (Guid?)r.Merchant.UserId, r.DriverId }).SingleOrDefaultAsync(ct);
        var parcel = await db.ParcelDeliveries.Where(p => p.Id == id && p.CourierMerchant != null &&
                (p.Status == ParcelDeliveryStatus.Accepted || p.Status == ParcelDeliveryStatus.PickedUp || p.Status == ParcelDeliveryStatus.InTransit))
            .Select(p => new { CustomerId=(Guid?)p.CustomerId, Store=(Guid?)p.CourierMerchant!.UserId, DriverId=(Guid?)null }).SingleOrDefaultAsync(ct);
        var job = order ?? ride ?? parcel ?? throw new ApiException(404,"Chat is available during an active booking.");
        var people = new List<Guid> { job.CustomerId!.Value };
        if (job.Store.HasValue) people.Add(job.Store.Value);
        if (job.DriverId.HasValue) people.Add(await db.Drivers.Where(d => d.Id == job.DriverId).Select(d => d.UserId).SingleAsync(ct));
        if (!people.Contains(UserId)) throw new ApiException(404,"Booking not found.");
        return people.ToArray();
    }

    [HttpGet("chat/{id:guid}")]
    public async Task<object> Read(Guid id,CancellationToken ct)
    {
        var people = await Participants(id,ct);
        var posts = await db.ChatPosts.Where(x => x.BookingId == id && people.Contains(x.AuthorId)).OrderByDescending(x => x.Id)
            .Select(x => new { x.Id, mine=x.AuthorId == UserId, x.Role, x.Text, x.CreatedAt }).Take(80).ToListAsync(ct);
        posts.Reverse();
        return posts;
    }

    [HttpPost("chat/{id:guid}"),EnableRateLimiting("delivery-quote")]
    public async Task<object> Write(Guid id,Chat chat,CancellationToken ct)
    {
        var people = await Participants(id,ct);
        var post = new ConversationPost { BookingId=id, AuthorId=UserId, Role=UserRole.ToString(), Text=chat.Text.Trim() };
        db.ChatPosts.Add(post);
        foreach (var person in people.Where(x => x != UserId))
            db.PushNotices.Add(new PushNotice { UserId=person,Title="New booking message",Path="/messages" });
        await db.SaveChangesAsync(ct);
        return new { post.Id };
    }

    [HttpGet("chat")]
    public async Task<object> Inbox(CancellationToken ct)
    {
        var orders = await db.MerchantOrders.Where(o => o.CustomerId.HasValue &&
            (o.Status == MerchantOrderStatus.Pending || o.Status == MerchantOrderStatus.Accepted || o.Status == MerchantOrderStatus.OnTheWay) &&
            (o.CustomerId == UserId || o.Merchant.UserId == UserId || db.Drivers.Any(d => d.Id == o.DriverId && d.UserId == UserId)))
            .Select(o => new { o.Id, title=o.Merchant.BusinessName, o.CreatedAt }).ToListAsync(ct);
        var rides = await db.Rides.Where(r => r.CustomerId.HasValue && (r.Status == RideStatus.Accepted || r.Status == RideStatus.InProgress) &&
            (r.CustomerId == UserId || (r.Merchant != null && r.Merchant.UserId == UserId) || db.Drivers.Any(d => d.Id == r.DriverId && d.UserId == UserId)))
            .Select(r => new { r.Id, title="GrabRide · " + r.Destination, r.CreatedAt }).ToListAsync(ct);
        var parcels = await db.ParcelDeliveries.Where(p => p.CourierMerchant != null &&
            (p.Status == ParcelDeliveryStatus.Accepted || p.Status == ParcelDeliveryStatus.PickedUp || p.Status == ParcelDeliveryStatus.InTransit) &&
            (p.CustomerId == UserId || p.CourierMerchant.UserId == UserId))
            .Select(p => new { p.Id, title="GrabExpress · " + p.PickupAddress,p.CreatedAt }).ToListAsync(ct);
        var jobs = orders.Concat(rides).Concat(parcels).ToList();
        var ids = jobs.Select(j => j.Id).ToList();
        var latest = await db.ChatPosts.Where(p => ids.Contains(p.BookingId)).GroupBy(p => p.BookingId)
            .Select(g => new { id=g.Key, last=g.Max(p => p.CreatedAt) }).ToDictionaryAsync(x => x.id, x => x.last,ct);
        return jobs.Select(j => new { j.Id,j.title,updated=latest.GetValueOrDefault(j.Id,j.CreatedAt) }).OrderByDescending(j => j.updated);
    }

    [HttpGet("push/key")]
    public object PublicKey() => new { key=keys.Details?.PublicKey };

    [HttpPost("push"),EnableRateLimiting("delivery-booking")]
    public async Task<object> Register(Device input,CancellationToken ct)
    {
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input.Endpoint)));
        var device = await db.PushDevices.SingleOrDefaultAsync(x => x.Id == id,ct);
        if (input.Key == null && input.Auth == null)
        {
            if (device?.UserId == UserId) db.PushDevices.Remove(device);
        }
        else
        {
            if (keys.Details == null || !Uri.TryCreate(input.Endpoint,UriKind.Absolute,out var uri) || uri.Scheme != "https" ||
                !uri.IsDefaultPort || uri.UserInfo.Length != 0 || !(uri.Host is "fcm.googleapis.com" or "updates.push.services.mozilla.com"
                or "web.push.apple.com" || uri.Host.EndsWith(".notify.windows.com",StringComparison.OrdinalIgnoreCase)))
                throw new ApiException(400,"Push subscription provider unavailable.");
            try
            {
                var key = WebEncoders.Base64UrlDecode(input.Key ?? "");
                if (key.Length != 65 || key[0] != 4 || WebEncoders.Base64UrlDecode(input.Auth ?? "").Length != 16) throw new FormatException();
            }
            catch (FormatException) { throw new ApiException(400,"Invalid browser subscription."); }
            if (device == null) db.PushDevices.Add(device = new PushDevice { Id=id,Endpoint=input.Endpoint });
            device.UserId=UserId;
            device.Key=input.Key!;
            device.Auth=input.Auth!;
            device.SecurityVersion=await db.Users.Where(u => u.Id == UserId).Select(u => u.SecurityVersion).SingleAsync(ct);
        }
        await db.SaveChangesAsync(ct);
        return new { saved=true };
    }
}

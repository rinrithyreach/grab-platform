using System.Net;
using System.Text.Json;
using Grab.Api.Data;
using Grab.Api.Models;
using Microsoft.EntityFrameworkCore;
using WebPush;

namespace Grab.Api.Services;

public sealed class PushKeys
{
    public VapidDetails? Details { get; }
    public PushKeys(IConfiguration config, IHostEnvironment env)
    {
        var subject = config["Push:Subject"];
        if (config["Push:PublicKey"] is string pub && config["Push:PrivateKey"] is string priv && !string.IsNullOrWhiteSpace(subject))
            Details = new VapidDetails(subject, pub, priv);
        else if (env.IsDevelopment())
        {
            Details = VapidHelper.GenerateVapidKeys();
            Details.Subject = "mailto:demo@example.invalid";
        }
    }
}

public sealed class BookingWorker(IServiceScopeFactory scopes,PushKeys keys,ILogger<BookingWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        int ticks = 0;
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<GrabDbContext>();
                if (ticks++ % 3 == 0) await Sweep(db,scope.ServiceProvider.GetRequiredService<WalletService>(),ct);
                await Send(db,ct);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Booking maintenance will retry after {Failure}.",e.GetType().Name);
            }
        }
    }

    public static async Task Sweep(GrabDbContext db,WalletService wallet,CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        await db.Submissions.Where(s => s.CreatedAt < now.AddDays(-1)).ExecuteDeleteAsync(ct);
        await db.ChatPosts.Where(p => p.CreatedAt < now.AddDays(-30)).ExecuteDeleteAsync(ct);
        await db.PushNotices.Where(p => p.CreatedAt < now.AddDays(-1) || p.Attempts >= 4).ExecuteDeleteAsync(ct);
        var pending = await db.Rides.Where(r => r.Status == RideStatus.Pending && (r.ScheduledFor ?? r.CreatedAt) <= now.AddMinutes(-15)).OrderBy(r => r.CreatedAt).Take(200).ToListAsync(ct);
        foreach (var r in pending)
        {
            r.Status = RideStatus.Cancelled;
            r.Expired = true;
        }
        await db.SaveChangesAsync(ct);
        await OrderService.ExpireUnanswered(db, wallet, now, ct);
        await db.WalletTopUps.Where(t => t.Demo && t.Status == "pending" && t.ExpiresAt <= now)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status,"expired"),ct);
        if (wallet.Demo) return;
        var batch = await db.WalletTopUps.AsNoTracking().Where(t => !t.Demo && t.Status == "pending")
            .OrderBy(t => t.CreatedAt).Select(t => new { t.UserId,t.Id }).Take(25).ToListAsync(ct);
        foreach (var top in batch)
        {
            try { await wallet.Check(top.UserId,top.Id,false,false,ct); }
            catch (Exception e) when (e is Middleware.ApiException or DbUpdateException)
            {
                // Do not expire an unverified transfer during a network or provider failure.
                db.ChangeTracker.Clear();
            }
        }
    }

    private async Task Send(GrabDbContext db,CancellationToken ct)
    {
        if (keys.Details == null) return;
        var notices = await db.PushNotices.OrderBy(p => p.Id).Take(50).ToListAsync(ct);
        if (notices.Count == 0) return;
        using var client = new WebPushClient();
        foreach (var n in notices)
        {
            var devices = await db.PushDevices.Where(d => d.UserId == n.UserId &&
                db.Users.Any(u => u.Id == d.UserId && u.IsActive && u.SecurityVersion == d.SecurityVersion)).ToListAsync(ct);
            var retry = false;
            foreach (var device in devices)
            {
                try
                {
                    await client.SendNotificationAsync(new PushSubscription(device.Endpoint,device.Key,device.Auth),
                        JsonSerializer.Serialize(new { id=n.Id,title=n.Title,path=n.Path }),keys.Details,ct);
                }
                catch (WebPushException e) when (e.StatusCode is HttpStatusCode.Gone or HttpStatusCode.NotFound)
                { db.PushDevices.Remove(device); }
                catch (Exception) when (!ct.IsCancellationRequested) { retry = true; }
            }
            if (retry) n.Attempts++;
            else db.PushNotices.Remove(n);
        }
        await db.SaveChangesAsync(ct);
    }
}

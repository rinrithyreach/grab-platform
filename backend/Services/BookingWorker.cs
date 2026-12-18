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
    private readonly PendingPaymentChecks payments = new();

    // Each job has its own scope and timer. A slow provider cannot delay expiry,
    // lock up notification delivery or cause concurrent use of a DbContext.
    protected override Task ExecuteAsync(CancellationToken ct) => Task.WhenAll(
        Repeat("driver offers", 5, (db, services) => services.GetRequiredService<AutomaticDispatch>().Refresh(db, ct), ct),
        Repeat("booking expiry", 30, async (db, services) =>
        {
            services.GetRequiredService<DriverMatching>().Expire();
            var live = services.GetRequiredService<LiveUpdates>();
            live.Observe(db);
            await Sweep(db, services.GetRequiredService<WalletService>(), ct);
            await live.Publish(db);
        }, ct),
        Repeat("payment verification", 30, (db, services) => payments.CheckBatch(db, services.GetRequiredService<WalletService>(), ct), ct),
        Repeat("notifications", 10, (db, _) => Send(db, ct), ct));

    private async Task Repeat(string job, int seconds, Func<GrabDbContext, IServiceProvider, Task> run, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                using var scope = scopes.CreateScope();
                await run(scope.ServiceProvider.GetRequiredService<GrabDbContext>(), scope.ServiceProvider);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("The {Job} job will retry after {Failure}.", job, e.GetType().Name);
            }
        }
    }

    public static async Task Sweep(GrabDbContext db,WalletService wallet,CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        await db.Submissions.Where(s => s.CreatedAt < now.AddDays(-1)).ExecuteDeleteAsync(ct);
        await db.ShoppingEvents.Where(e => e.CreatedAt < now.AddDays(-90)).ExecuteDeleteAsync(ct);
        await db.ChatPosts.Where(p => p.CreatedAt < now.AddDays(-30)).ExecuteDeleteAsync(ct);
        await db.PushNotices.Where(p => p.CreatedAt < now.AddDays(-1) || p.Attempts >= 4).ExecuteDeleteAsync(ct);
        var pending = await db.Rides.Where(r => r.Status == RideStatus.Pending && (r.ScheduledFor ?? r.CreatedAt) <= now.AddMinutes(-15)).OrderBy(r => r.CreatedAt).Take(200).ToListAsync(ct);
        foreach (var r in pending)
        {
            r.Status = RideStatus.Cancelled;
            r.Expired = true;
            r.CancelledBy = "System";
            r.CancelledAt = now;
            await RideService.ReleaseCarriedFees(db, r, ct);
        }
        await db.SaveChangesAsync(ct);
        await OrderService.ExpireUnanswered(db, wallet, now, ct);
        await db.WalletTopUps.Where(t => t.Demo && t.Status == "pending" && t.ExpiresAt <= now)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status,"expired"),ct);
    }

    private async Task Send(GrabDbContext db,CancellationToken ct)
    {
        if (keys.Details == null) return;
        var notices = await db.PushNotices.Where(p => p.Attempts < 4 && p.CreatedAt >= DateTimeOffset.UtcNow.AddDays(-1))
            .OrderBy(p => p.Attempts).ThenBy(p => p.Id).Take(50).ToListAsync(ct);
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

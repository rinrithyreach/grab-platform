using Grab.Api.Data;
using Grab.Api.Middleware;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Services;

/// <summary>One cursor per worker. Each run continues past unresolved payments.</summary>
public sealed class PendingPaymentChecks
{
    private const int BatchSize = 25;
    private (DateTimeOffset CreatedAt, Guid Id)? last;

    public async Task CheckBatch(GrabDbContext db, WalletService wallet, CancellationToken ct)
    {
        if (wallet.Demo) return;
        var pending = db.WalletTopUps.AsNoTracking().Where(t => !t.Demo && t.Status == "pending")
            .OrderBy(t => t.CreatedAt).ThenBy(t => t.Id)
            .Select(t => new { t.UserId, t.Id, t.CreatedAt });
        var query = pending;
        if (last is { } cursor)
        {
            query = query.Where(t => t.CreatedAt > cursor.CreatedAt ||
                (t.CreatedAt == cursor.CreatedAt && t.Id.CompareTo(cursor.Id) > 0));
        }
        var batch = await query.Take(BatchSize).ToListAsync(ct);
        if (batch.Count == 0 && last != null)
        {
            // Exactly a full page left the cursor at the end of the queue.
            last = null;
            batch = await pending.Take(BatchSize).ToListAsync(ct);
        }

        foreach (var top in batch)
        {
            ct.ThrowIfCancellationRequested();
            last = (top.CreatedAt, top.Id);
            try
            {
                await wallet.Check(top.UserId, top.Id, false, false, ct);
            }
            catch (Exception e) when (e is ApiException or DbUpdateException)
            {
                // A failed verification is not evidence of non-payment. Leave
                // this request pending and retry it on the next pass.
                db.ChangeTracker.Clear();
            }
        }
        if (batch.Count < BatchSize) last = null;
    }
}

using Grab.Api.Data;
using Grab.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Services;

[Authorize]
public sealed class LiveHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        if (Context.User?.IsInRole("Driver") == true)
            await Groups.AddToGroupAsync(Context.ConnectionId, "drivers");
        await base.OnConnectedAsync();
    }
}

public sealed class LiveUserId : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection) => connection.User?.FindFirst("sub")?.Value;
}

// Only invalidate previously authorized views. Chat messages, addresses, PINs and
// other private data always come from the normal permission-checked HTTP endpoints.
public sealed class LiveUpdates(IHubContext<LiveHub> hub, DriverMatching matching, ILogger<LiveUpdates> logger)
{
    private readonly HashSet<Guid> users = [];
    private readonly HashSet<Guid> merchants = [];
    private readonly HashSet<Guid> drivers = [];
    private readonly HashSet<Guid> groupOrders = [];
    private readonly HashSet<Guid> groups = [];
    private readonly List<Ride> rides = [];
    private readonly List<MerchantOrder> jobs = [];
    private bool dispatch;

    public void Observe(GrabDbContext db)
    {
        db.SavingChanges += (_, _) =>
        {
            foreach (var entry in db.ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified ||
                e.State == EntityState.Deleted && e.Entity is FoodGroupMember))
            {
                switch (entry.Entity)
                {
                    case FoodGroup group:
                        users.UnionWith(group.People.Select(p => p.UserId));
                        break;
                    case FoodGroupMember member:
                        groups.Add(member.GroupId);
                        users.Add(member.UserId);
                        break;
                    case RefundRequest refund:
                        groupOrders.Add(refund.OrderId);
                        break;
                    case PushNotice n when entry.State == EntityState.Added:
                        users.Add(n.UserId);
                        break;
                    case ConversationPost post:
                        users.Add(post.AuthorId);
                        break;
                    case Ride ride:
                        if (ride.CustomerId.HasValue) users.Add(ride.CustomerId.Value);
                        if (ride.DriverId.HasValue) drivers.Add(ride.DriverId.Value);
                        if (ride.MerchantId.HasValue) merchants.Add(ride.MerchantId.Value);
                        dispatch |= entry.State == EntityState.Added || entry.Property(nameof(ride.Status)).IsModified;
                        if (ride.Status == RideStatus.Pending && RideDispatch.Open(ride, DateTimeOffset.UtcNow)) rides.Add(ride);
                        break;
                    case MerchantOrder order:
                        groupOrders.Add(order.Id);
                        if (order.CustomerId.HasValue) users.Add(order.CustomerId.Value);
                        merchants.Add(order.MerchantId);
                        if (order.DriverId.HasValue) drivers.Add(order.DriverId.Value);
                        dispatch |= entry.Property(nameof(order.DriverRequested)).IsModified || entry.Property(nameof(order.DriverId)).IsModified;
                        if (order.DriverRequested && order.DriverId == null && order.Status == MerchantOrderStatus.Accepted)
                            jobs.Add(order);
                        break;
                    case ParcelDelivery parcel:
                        users.Add(parcel.CustomerId);
                        if (parcel.CourierMerchantId.HasValue) merchants.Add(parcel.CourierMerchantId.Value);
                        break;
                }
            }
        };
    }

    public async Task Publish(GrabDbContext db)
    {
        try
        {
            if (groups.Count > 0 || groupOrders.Count > 0)
                users.UnionWith(await db.FoodGroups.Where(g => groups.Contains(g.Id) ||
                    g.OrderId.HasValue && groupOrders.Contains(g.OrderId.Value))
                    .SelectMany(g => g.People).Select(p => p.UserId).ToListAsync());
            if (merchants.Count > 0)
                users.UnionWith(await db.Merchants.Where(m => merchants.Contains(m.Id)).Select(m => m.UserId).ToListAsync());
            if (drivers.Count > 0)
                users.UnionWith(await db.Drivers.Where(d => drivers.Contains(d.Id)).Select(d => d.UserId).ToListAsync());
            if (users.Count > 0) await hub.Clients.Users(users.Select(id => id.ToString()).ToList()).SendAsync("Changed");
            if (dispatch) await hub.Clients.Group("drivers").SendAsync("Changed");
            foreach (var ride in rides)
                await Suggest(db, ride.Id, ride.PickupLatitude, ride.PickupLongitude, ride.VehicleType);
            foreach (var job in jobs)
            {
                var store = await db.Merchants.FindAsync(job.MerchantId);
                if (store == null) continue;
                var (lat, lng) = FoodDelivery.Pickup(store);
                await Suggest(db, job.Id, lat, lng, null, job.ReadyAt ?? job.EstimatedReadyAt);
            }
        }
        catch (Exception error)
        {
            logger.LogWarning("Live refresh unavailable ({Failure}). Clients can refresh normally.", error.GetType().Name);
        }
    }

    private async Task Suggest(GrabDbContext db, Guid jobId, double? lat, double? lng, RideVehicleType? vehicle, DateTimeOffset? ready = null)
    {
        var recommended = await matching.Recommend(db, lat, lng, vehicle, ready);
        if (recommended.HasValue) await hub.Clients.User(recommended.Value.ToString()).SendAsync("NearbyJob", jobId);
    }
}

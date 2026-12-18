using Grab.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Data;

public class GrabDbContext(DbContextOptions<GrabDbContext> options) : DbContext(options)
{
    public DbSet<Gift> Gifts => Set<Gift>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<Ingredient> Ingredients => Set<Ingredient>();
    public DbSet<Recipe> Recipes => Set<Recipe>();
    public DbSet<SupplyOrder> SupplyOrders => Set<SupplyOrder>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<DamageClaim> DamageClaims => Set<DamageClaim>();
    public DbSet<ShoppingEvent> ShoppingEvents => Set<ShoppingEvent>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<FoodGroup> FoodGroups => Set<FoodGroup>();
    public DbSet<FoodGroupMember> FoodGroupMembers => Set<FoodGroupMember>();
    public DbSet<AdminAudit> AdminAudits => Set<AdminAudit>();
    public DbSet<AdminProfile> AdminProfiles => Set<AdminProfile>();
    public DbSet<AdminRole> AdminRoles => Set<AdminRole>();
    public DbSet<HomeBanner> HomeBanners => Set<HomeBanner>();
    public DbSet<Promotion> Promotions => Set<Promotion>();
    public DbSet<ProductCategory> ProductCategories => Set<ProductCategory>();
    public DbSet<PlatformSettings> PlatformSettings => Set<PlatformSettings>();
    public DbSet<User> Users => Set<User>();
    public DbSet<UserProfilePhoto> UserProfilePhotos => Set<UserProfilePhoto>();
    public DbSet<Driver> Drivers => Set<Driver>();
    public DbSet<Ride> Rides => Set<Ride>();
    public DbSet<RideMerchantResponse> RideMerchantResponses => Set<RideMerchantResponse>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Review> Reviews => Set<Review>();
    public DbSet<Merchant> Merchants => Set<Merchant>();
    public DbSet<MerchantListing> MerchantListings => Set<MerchantListing>();
    public DbSet<MerchantImage> MerchantImages => Set<MerchantImage>();
    public DbSet<MerchantOrder> MerchantOrders => Set<MerchantOrder>();
    public DbSet<MerchantOrderItem> MerchantOrderItems => Set<MerchantOrderItem>();
    public DbSet<ParcelDelivery> ParcelDeliveries => Set<ParcelDelivery>();
    public DbSet<DeliveryStop> DeliveryStops => Set<DeliveryStop>();
    public DbSet<AccountData> AccountData => Set<AccountData>();
    public DbSet<SharedStorageIdentity> SharedStorageIdentities => Set<SharedStorageIdentity>();
    public DbSet<RecoveryCode> RecoveryCodes => Set<RecoveryCode>();
    public DbSet<MerchantFeedback> MerchantFeedback => Set<MerchantFeedback>();
    public DbSet<SupportTicket> SupportTickets => Set<SupportTicket>();
    public DbSet<Wallet> Wallets => Set<Wallet>();
    public DbSet<WalletEntry> WalletEntries => Set<WalletEntry>();
    public DbSet<WalletTopUp> WalletTopUps => Set<WalletTopUp>();
    public DbSet<RefundRequest> Refunds => Set<RefundRequest>();

    public DbSet<ProductChoice> Choices => Set<ProductChoice>();
    public DbSet<Submission> Submissions => Set<Submission>();
    public DbSet<LoyaltyMember> Members => Set<LoyaltyMember>();
    public DbSet<CommissionRule> CommissionRules => Set<CommissionRule>();
    public DbSet<Earning> Earnings => Set<Earning>();
    public DbSet<Payout> Payouts => Set<Payout>();
    public DbSet<ConversationPost> ChatPosts => Set<ConversationPost>();
    public DbSet<PushDevice> PushDevices => Set<PushDevice>();
    public DbSet<PushNotice> PushNotices => Set<PushNotice>();
    public DbSet<RefreshSession> RefreshSessions => Set<RefreshSession>();
    public DbSet<SafetyAlert> SafetyAlerts => Set<SafetyAlert>();

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        Services.Inventory.Record(this);
        // Store status alerts alongside the change. Location updates must not produce a new alert.
        foreach (var entry in ChangeTracker.Entries().Where(x => x.State == EntityState.Modified).ToList())
        {
            if (entry.Entity is MerchantOrder o && o.CustomerId is Guid buyer && entry.Property(nameof(o.Status)).IsModified)
                PushNotices.Add(new PushNotice { UserId=buyer,Title=o.Expired ? "Restaurant did not respond · Order cancelled" : $"Order · {o.Status}",Path="/orders" });
            if (entry.Entity is Ride r && r.CustomerId is Guid rider && entry.Property(nameof(r.Status)).IsModified)
                PushNotices.Add(new PushNotice { UserId=rider,Title=r.Expired ? "Ride request expired" : $"Ride · {r.Status}",Path="/rides" });
            if (entry.Entity is ParcelDelivery p && entry.Property(nameof(p.Status)).IsModified)
                PushNotices.Add(new PushNotice { UserId=p.CustomerId,Title=$"Parcel · {p.Status}",Path="/deliveries" });
        }
        return base.SaveChangesAsync(cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Merchant>().Property(x => x.KitchenRevision).IsConcurrencyToken();
        b.Entity<RefundRequest>().Property(x => x.Amount).HasPrecision(12,2);
        b.Entity<ShoppingEvent>().HasIndex(e => e.CreatedAt);
        b.Entity<SupplyOrder>().HasIndex(e => e.IngredientId).IsUnique().HasFilter("[Received] IS NULL");
        b.Entity<FoodGroup>().HasOne<Merchant>().WithMany().HasForeignKey(g => g.MerchantId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<FoodGroup>().HasOne<MerchantOrder>().WithOne().HasForeignKey<FoodGroup>(g => g.OrderId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<FoodGroup>().HasMany(g => g.People).WithOne().HasForeignKey(p => p.GroupId);
        b.Entity<FoodGroupMember>().HasIndex(p => new { p.UserId, p.GroupId }).IsUnique();
        b.Entity<FoodGroupMember>().HasOne<User>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<FoodGroupMember>().HasOne<Wallet>().WithMany().HasForeignKey(p => p.WalletId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MerchantListing>().Property(l => l.LowStockThreshold).HasDefaultValue(5).HasSentinel(-1);
        b.Entity<StockMovement>().HasIndex(m => new { m.ListingId, m.CreatedAt });
        b.Entity<MerchantListing>().HasMany(l => l.Choices).WithOne().HasForeignKey(v => v.ListingId);
        b.Entity<ProductChoice>().ToTable(t => t.HasCheckConstraint("CK_Choice", "[Stock] >= 0 AND [Price] > 0"));
        b.Entity<MerchantOrder>().Property(o => o.DeliveryIssue).HasMaxLength(300);
        b.Entity<Submission>().HasIndex(x => x.CreatedAt);
        b.Entity<LoyaltyMember>().HasIndex(x => x.Code).IsUnique();
        b.Entity<Earning>().HasIndex(x => new { x.OrderId, x.Source, x.Refund }).IsUnique();
        b.Entity<Earning>().HasIndex(x => new { x.UserId, x.Demo });
        b.Entity<Payout>().HasIndex(x => new { x.UserId, x.Demo }).IsUnique().HasFilter("[Status] = 'Pending'");
        b.Entity<ConversationPost>().HasIndex(x => new { x.BookingId, x.Id });
        b.Entity<PushDevice>().HasIndex(x => x.UserId);
        b.Entity<Merchant>().Property(x => x.Approval).HasMaxLength(16).IsConcurrencyToken();
        b.Entity<Merchant>().Property(x => x.ApprovalNote).HasMaxLength(300);
        b.Entity<MerchantOrder>().HasOne<Driver>().WithMany().HasForeignKey(o => o.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MerchantOrder>().HasOne<Wallet>().WithMany().HasForeignKey(o => o.WalletId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MerchantOrder>().HasOne(o => o.Refund).WithOne().HasForeignKey<RefundRequest>(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<RecoveryCode>().HasOne<User>().WithOne().HasForeignKey<RecoveryCode>(x => x.UserId);
        b.Entity<SupportTicket>().HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MerchantFeedback>().HasOne<Merchant>().WithMany().HasForeignKey(x => x.MerchantId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MerchantFeedback>().HasOne<User>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MerchantFeedback>().HasOne<Ride>().WithMany().HasForeignKey(x => x.RideId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MerchantFeedback>().HasOne<MerchantOrder>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MerchantFeedback>().HasIndex(x => new { x.OrderId, x.ListingId }).IsUnique().HasFilter("[OrderId] IS NOT NULL");
        b.Entity<MerchantFeedback>().HasIndex(x => x.RideId).IsUnique();
        b.Entity<MerchantFeedback>().ToTable(t => t.HasCheckConstraint("CK_Feedback_Source", "[Rating] BETWEEN 1 AND 5 AND (([OrderId] IS NULL AND [RideId] IS NOT NULL AND [ListingId] IS NULL) OR ([RideId] IS NULL AND [OrderId] IS NOT NULL))"));
        b.Entity<Wallet>().HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Wallet>().HasIndex(x => new { x.UserId, x.Demo }).IsUnique();
        b.Entity<Wallet>().ToTable(t => t.HasCheckConstraint("CK_Wallet_Balance", "[Balance] >= 0"));
        b.Entity<WalletEntry>().HasOne<Wallet>().WithMany().HasForeignKey(x => x.WalletId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<WalletEntry>().HasIndex(x => new { x.Reference, x.Kind }).IsUnique();
        b.Entity<WalletTopUp>().HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<WalletTopUp>().HasIndex(x => x.PaymentHash).IsUnique();
        b.Entity<User>().Property(x => x.IsActive).HasDefaultValue(true);
        b.Entity<User>().Property(x => x.SecurityVersion).IsConcurrencyToken();
        b.Entity<RefreshSession>().HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<RefreshSession>().HasIndex(x => x.TokenHash).IsUnique();
        b.Entity<RefreshSession>().HasIndex(x => new { x.UserId, x.FamilyId });
        // Two tabs refreshing the same token at once: only one replacement wins.
        b.Entity<RefreshSession>().Property(x => x.ReplacedAt).IsConcurrencyToken();
        b.Entity<UserProfilePhoto>().HasKey(x => x.UserId);
        b.Entity<UserProfilePhoto>().HasOne<User>().WithOne(x => x.ProfilePhoto).HasForeignKey<UserProfilePhoto>(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<UserProfilePhoto>().Property(x => x.ContentType).HasMaxLength(30);
        b.Entity<AdminProfile>().HasKey(x => x.UserId);
        b.Entity<AdminProfile>().HasOne<User>().WithOne().HasForeignKey<AdminProfile>(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AdminProfile>().Property(x => x.ContactPhone).HasMaxLength(30);
        b.Entity<AdminProfile>().Property(x => x.JobTitle).HasMaxLength(100);
        b.Entity<AdminProfile>().Property(x => x.Bio).HasMaxLength(500);
        b.Entity<AdminProfile>().Property(x => x.AvatarContentType).HasMaxLength(30);
        b.Entity<AdminProfile>().Property(x => x.Version).IsRowVersion();
        // Restrict: a role cannot be deleted while administrators are assigned to it.
        b.Entity<AdminProfile>().HasOne<AdminRole>().WithMany().HasForeignKey(x => x.AdminRoleId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AdminRole>().Property(x => x.Name).HasMaxLength(60);
        b.Entity<AdminRole>().HasIndex(x => x.Name).IsUnique();
        b.Entity<AdminRole>().Property(x => x.Description).HasMaxLength(300);
        b.Entity<AdminRole>().Property(x => x.Permissions).HasMaxLength(1000);
        b.Entity<AdminRole>().Property(x => x.Version).IsRowVersion();
        b.Entity<PlatformSettings>().Property(x => x.Id).ValueGeneratedNever();
        b.Entity<PlatformSettings>().Property(x => x.SupportEmail).HasMaxLength(254);
        b.Entity<PlatformSettings>().Property(x => x.SupportPhone).HasMaxLength(30);
        b.Entity<PlatformSettings>().Property(x => x.SupportHours).HasMaxLength(120);
        b.Entity<PlatformSettings>().Property(x => x.OfficeAddress).HasMaxLength(300);
        b.Entity<PlatformSettings>().Property(x => x.Announcement).HasMaxLength(300);
        b.Entity<PlatformSettings>().Property(x => x.MaintenanceMessage).HasMaxLength(300);
        b.Entity<PlatformSettings>().Property(x => x.Version).IsRowVersion();
        b.Entity<AdminAudit>().Property(x => x.ActorName).HasMaxLength(120);
        b.Entity<AdminAudit>().Property(x => x.Resource).HasMaxLength(40);
        b.Entity<AdminAudit>().Property(x => x.Action).HasMaxLength(100);
        b.Entity<AdminAudit>().Property(x => x.Reason).HasMaxLength(300);
        b.Entity<AdminAudit>().HasIndex(x => x.CreatedAt);
        b.Entity<HomeBanner>().Property(x => x.Title).HasMaxLength(80);
        b.Entity<HomeBanner>().Property(x => x.Subtitle).HasMaxLength(160);
        b.Entity<HomeBanner>().Property(x => x.LinkUrl).HasMaxLength(300);
        b.Entity<HomeBanner>().Property(x => x.ContentType).HasMaxLength(30);
        b.Entity<HomeBanner>().HasIndex(x => new { x.IsActive, x.SortOrder });
        b.Entity<Promotion>().Property(x => x.Name).HasMaxLength(100);
        b.Entity<Promotion>().Property(x => x.Code).HasMaxLength(32);
        b.Entity<Promotion>().HasIndex(x => x.Code).IsUnique().HasFilter("[Code] IS NOT NULL");
        b.Entity<Promotion>().Property(x => x.Kind).HasMaxLength(20);
        b.Entity<Promotion>().Property(x => x.StoreId).HasMaxLength(80);
        b.Entity<Promotion>().Property(x => x.ProductId).HasMaxLength(80);
        b.Entity<Promotion>().Property(x => x.Value).HasPrecision(12, 2);
        b.Entity<Promotion>().Property(x => x.MinSubtotal).HasPrecision(12, 2);
        b.Entity<Promotion>().Property(x => x.MaxDiscount).HasPrecision(12, 2);
        b.Entity<AccountData>().HasKey(x => x.UserId);
        b.Entity<AccountData>().HasOne<User>().WithOne().HasForeignKey<AccountData>(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AccountData>().Property(x => x.Version).IsConcurrencyToken();
        b.Entity<SharedStorageIdentity>().Property(x => x.StorageId).HasDefaultValueSql("NEWID()");
        b.Entity<SharedStorageIdentity>().HasData(new { Id = 1 });
        b.Entity<User>().HasIndex(x => x.Email).IsUnique().HasFilter("[Email] IS NOT NULL");
        b.Entity<User>().HasIndex(x => x.PhoneNumber).IsUnique();
        b.Entity<User>().Property(x => x.Email).HasMaxLength(254);
        b.Entity<User>().Property(x => x.FullName).HasMaxLength(120);
        b.Entity<User>().Property(x => x.PhoneNumber).HasMaxLength(30);
        b.Entity<User>().Property(x => x.EmergencyContactName).HasMaxLength(120);
        b.Entity<User>().Property(x => x.EmergencyContactPhone).HasMaxLength(16);
        b.Entity<User>().Property(x => x.Role).HasConversion<string>().HasMaxLength(20);
        b.Entity<Driver>().HasIndex(x => x.UserId).IsUnique();
        b.Entity<Driver>().HasIndex(x => x.VehiclePlate).IsUnique();
        b.Entity<Driver>().Property(x => x.VehiclePlate).HasMaxLength(30);
        b.Entity<Driver>().Property(x => x.VehicleType).HasMaxLength(50);
        b.Entity<Driver>().Property(x => x.Version).IsRowVersion();
        b.Entity<Driver>().HasOne<User>().WithOne().HasForeignKey<Driver>(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Ride>().HasOne<User>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Ride>().HasOne<Driver>().WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Ride>().HasOne(x => x.Merchant).WithMany().HasForeignKey(x => x.MerchantId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Ride>().HasIndex(x => new { x.MerchantId, x.Status });
        b.Entity<RideMerchantResponse>().HasKey(x => new { x.RideId, x.MerchantId });
        b.Entity<RideMerchantResponse>().HasOne<Ride>().WithMany().HasForeignKey(x => x.RideId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<RideMerchantResponse>().HasOne<Merchant>().WithMany().HasForeignKey(x => x.MerchantId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<RideMerchantResponse>().HasIndex(x => x.MerchantId).IsUnique().HasFilter("[IsActive] = 1");
        b.Entity<RideMerchantResponse>().HasIndex(x => x.RideId).IsUnique().HasFilter("[IsActive] = 1");
        b.Entity<RideMerchantResponse>().ToTable(t => t.HasCheckConstraint("CK_RideMerchantResponses_ActiveAccepted", "[IsActive] = 0 OR [Accepted] = 1"));
        b.Entity<Ride>().Property(x => x.Version).IsRowVersion();
        b.Entity<Ride>().Property(x => x.Fare).HasPrecision(12, 2);
        b.Entity<Ride>().Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Entity<Ride>().Property(x => x.VehicleType).HasConversion<string>().HasMaxLength(20).HasDefaultValue(RideVehicleType.Motorcycle);
        b.Entity<Ride>().Property(x => x.PickupLocation).HasMaxLength(300);
        b.Entity<Ride>().Property(x => x.Destination).HasMaxLength(300);
        b.Entity<Ride>().Property(x => x.GuestName).HasMaxLength(120);
        b.Entity<Ride>().Property(x => x.GuestPhone).HasMaxLength(16);
        b.Entity<Ride>().Property(x => x.GuestTokenHash).HasMaxLength(64);
        b.Entity<Ride>().ToTable(t => t.HasCheckConstraint("CK_Rides_CustomerOrGuest", "[CustomerId] IS NOT NULL OR ([GuestName] IS NOT NULL AND [GuestPhone] IS NOT NULL AND [GuestTokenHash] IS NOT NULL)"));
        b.Entity<Ride>().HasIndex(x => new { x.CustomerId, x.CreatedAt });
        b.Entity<Ride>().HasIndex(x => new { x.DriverId, x.Status });
        b.Entity<Ride>().Property(x => x.CancelledBy).HasMaxLength(16);
        b.Entity<Ride>().Property(x => x.CancelReason).HasMaxLength(120);
        b.Entity<Ride>().Property(x => x.FeeStatus).HasMaxLength(12);
        b.Entity<Ride>().Property(x => x.CancellationFee).HasPrecision(12, 2);
        b.Entity<Ride>().Property(x => x.CarriedFee).HasPrecision(12, 2);
        // Finds a customer's uncollected fees when they book again.
        b.Entity<Ride>().HasIndex(x => new { x.CustomerId, x.FeeStatus }).HasFilter("[FeeStatus] IS NOT NULL");
        b.Entity<Ride>().HasIndex(x => x.CarriedToRideId).HasFilter("[CarriedToRideId] IS NOT NULL");
        b.Entity<SafetyAlert>().HasOne<Ride>().WithMany().HasForeignKey(x => x.RideId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<SafetyAlert>().HasOne<User>().WithMany().HasForeignKey(x => x.ReporterId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<SafetyAlert>().Property(x => x.ReporterRole).HasMaxLength(16);
        b.Entity<SafetyAlert>().Property(x => x.Status).HasMaxLength(16);
        b.Entity<SafetyAlert>().Property(x => x.Message).HasMaxLength(300);
        b.Entity<SafetyAlert>().Property(x => x.Note).HasMaxLength(300);
        b.Entity<SafetyAlert>().Property(x => x.HandledByName).HasMaxLength(120);
        b.Entity<SafetyAlert>().Property(x => x.Version).IsRowVersion();
        // One unresolved alert per ride and reporter, so repeated presses cannot flood the queue.
        b.Entity<SafetyAlert>().HasIndex(x => new { x.RideId, x.ReporterId }).IsUnique().HasFilter("[Status] <> 'Resolved'");
        b.Entity<SafetyAlert>().HasIndex(x => new { x.Status, x.CreatedAt });
        b.Entity<Payment>().HasOne<Ride>().WithOne().HasForeignKey<Payment>(x => x.RideId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Payment>().Property(x => x.Amount).HasPrecision(12, 2);
        b.Entity<Review>().HasOne<Ride>().WithOne().HasForeignKey<Review>(x => x.RideId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Review>().HasOne<User>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Review>().HasOne<Driver>().WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Review>().Property(x => x.Comment).HasMaxLength(1000);
        b.Entity<Review>().ToTable(t => t.HasCheckConstraint("CK_Reviews_Rating", "[Rating] BETWEEN 1 AND 5"));
        b.Entity<Merchant>().HasIndex(x => x.UserId).IsUnique();
        b.Entity<Merchant>().HasOne<User>().WithOne().HasForeignKey<Merchant>(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Merchant>().Property(x => x.Service).HasConversion<string>().HasMaxLength(20);
        b.Entity<Merchant>().Property(x => x.BusinessName).HasMaxLength(120);
        b.Entity<Merchant>().Property(x => x.OwnerName).HasMaxLength(120);
        b.Entity<Merchant>().Property(x => x.ContactPhone).HasMaxLength(30);
        b.Entity<Merchant>().Property(x => x.Email).HasMaxLength(254);
        b.Entity<Merchant>().Property(x => x.Address).HasMaxLength(300);
        b.Entity<Merchant>().Property(x => x.City).HasMaxLength(100);
        b.Entity<Merchant>().Property(x => x.Category).HasMaxLength(100);
        b.Entity<Merchant>().Property(x => x.Description).HasMaxLength(1500);
        b.Entity<Merchant>().Property(x => x.OpeningHours).HasMaxLength(200);
        b.Entity<Merchant>().Property(x => x.MotorcycleLicensePlate).HasMaxLength(30);
        b.Entity<MerchantListing>().HasOne(x => x.Merchant).WithMany().HasForeignKey(x => x.MerchantId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MerchantListing>().HasOne<MerchantImage>().WithMany().HasForeignKey(x => x.ImageId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MerchantListing>().Property(x => x.Title).HasMaxLength(120);
        b.Entity<ProductCategory>().Property(x => x.Service).HasConversion<string>().HasMaxLength(20);
        b.Entity<ProductCategory>().Property(x => x.Name).HasMaxLength(100);
        b.Entity<ProductCategory>().Property(x => x.KhmerName).HasMaxLength(100);
        b.Entity<ProductCategory>().HasOne(x => x.Parent).WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ProductCategory>().HasIndex(x => new { x.Service, x.ParentId, x.Name }).IsUnique().HasFilter(null);
        b.Entity<MerchantListing>().HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MerchantListing>().Property(x => x.Description).HasMaxLength(1500);
        b.Entity<MerchantListing>().Property(x => x.Price).HasPrecision(12, 2);
        b.Entity<MerchantListing>().HasIndex(x => new { x.IsPublished, x.UpdatedAt });
        b.Entity<MerchantListing>().Property(x => x.Stock).IsConcurrencyToken();
        b.Entity<MerchantListing>().ToTable(t => t.HasCheckConstraint("CK_MerchantListings_Stock", "[Stock] >= 0"));
        b.Entity<MerchantListing>().ToTable(t => t.HasCheckConstraint("CK_MerchantListings_Price", "[Price] > 0"));
        b.Entity<MerchantImage>().HasOne<Merchant>().WithMany().HasForeignKey(x => x.MerchantId).OnDelete(DeleteBehavior.Restrict);
        // Parcel photos must never pass through public listing or gallery queries.
        b.Entity<MerchantImage>().HasQueryFilter(x => !x.IsDeliveryProof);
        b.Entity<MerchantImage>().Property(x => x.ContentType).HasMaxLength(30);
        b.Entity<MerchantOrder>().HasOne<User>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MerchantOrder>().HasOne(x => x.Merchant).WithMany().HasForeignKey(x => x.MerchantId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MerchantOrder>().HasMany(x => x.Items).WithOne().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<MerchantOrder>().Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Entity<MerchantOrder>().Property(x => x.PaymentMethod).HasConversion<string>().HasMaxLength(20);
        b.Entity<MerchantOrder>().Property(x => x.Currency).HasConversion<string>().HasMaxLength(3);
        b.Entity<MerchantOrder>().Property(x => x.ExchangeRate).HasPrecision(12, 2);
        b.Entity<MerchantOrder>().Property(x => x.Discount).HasPrecision(12, 2);
        b.Entity<MerchantOrder>().Property(x => x.CodeDiscount).HasPrecision(12, 2);
        b.Entity<MerchantOrder>().Property(x => x.PromoCode).HasMaxLength(32);
        b.Entity<MerchantOrder>().Property(x => x.GuestName).HasMaxLength(120);
        b.Entity<MerchantOrder>().Property(x => x.GuestPhone).HasMaxLength(16);
        b.Entity<MerchantOrder>().Property(x => x.GuestTokenHash).HasMaxLength(64);
        b.Entity<MerchantOrder>().Property(x => x.DeliveryAddress).HasMaxLength(300);
        b.Entity<MerchantOrder>().Property(x => x.DeliveryPin).HasMaxLength(6);
        b.Entity<MerchantOrder>().HasIndex(x => new { x.Status, x.CreatedAt });
        b.Entity<MerchantOrder>().Property(x => x.Note).HasMaxLength(500);
        b.Entity<MerchantOrder>().Property(x => x.Subtotal).HasPrecision(12, 2);
        b.Entity<MerchantOrder>().Property(x => x.DeliveryFee).HasPrecision(12, 2);
        b.Entity<MerchantOrder>().Property(x => x.Total).HasPrecision(12, 2);
        b.Entity<MerchantOrder>().Property(x => x.Version).IsRowVersion();
        b.Entity<MerchantOrder>().HasIndex(x => new { x.CustomerId, x.CreatedAt });
        b.Entity<MerchantOrder>().HasIndex(x => x.CheckoutId).HasFilter("[CheckoutId] IS NOT NULL");
        b.Entity<MerchantOrder>().HasIndex(x => new { x.MerchantId, x.Status });
        b.Entity<MerchantOrder>().ToTable(t => t.HasCheckConstraint("CK_MerchantOrders_Total", "[Subtotal] > 0 AND [Discount] >= 0 AND [CodeDiscount] >= 0 AND [Subtotal] >= [Discount] + [CodeDiscount] AND [DeliveryFee] >= 0 AND [Total] = [Subtotal] - [Discount] - [CodeDiscount] + [DeliveryFee]"));
        b.Entity<MerchantOrderItem>().HasOne<MerchantListing>().WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MerchantOrderItem>().Property(x => x.Title).HasMaxLength(120);
        b.Entity<MerchantOrderItem>().Property(x => x.UnitPrice).HasPrecision(12, 2);
        b.Entity<MerchantOrderItem>().ToTable(t => t.HasCheckConstraint("CK_MerchantOrderItems_Quantity", "[Quantity] BETWEEN 1 AND 50 AND [UnitPrice] > 0"));

        b.Entity<ParcelDelivery>().HasOne<User>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ParcelDelivery>().HasOne(x => x.CourierMerchant).WithMany().HasForeignKey(x => x.CourierMerchantId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ParcelDelivery>().HasOne<MerchantImage>().WithMany().HasForeignKey(x => x.PickupProofPhotoId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ParcelDelivery>().HasMany(x => x.Stops).WithOne().HasForeignKey(x => x.DeliveryId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ParcelDelivery>().HasIndex(x => new { x.CustomerId, x.CreatedAt });
        b.Entity<ParcelDelivery>().HasIndex(x => new { x.Status, x.VehicleType, x.CreatedAt });
        b.Entity<ParcelDelivery>().HasIndex(x => x.CourierMerchantId).IsUnique()
            .HasFilter("[CourierMerchantId] IS NOT NULL AND [Status] IN (N'Accepted', N'PickedUp', N'InTransit')");
        b.Entity<ParcelDelivery>().Property(x => x.Version).IsRowVersion();
        b.Entity<ParcelDelivery>().Property(x => x.ServiceType).HasConversion<string>().HasMaxLength(20);
        b.Entity<ParcelDelivery>().Property(x => x.VehicleType).HasConversion<string>().HasMaxLength(20);
        b.Entity<ParcelDelivery>().Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Entity<ParcelDelivery>().Property(x => x.PaymentMethod).HasConversion<string>().HasMaxLength(20);
        b.Entity<ParcelDelivery>().Property(x => x.InsuranceTier).HasConversion<string>().HasMaxLength(20);
        b.Entity<ParcelDelivery>().Property(x => x.PickupName).HasMaxLength(120);
        b.Entity<ParcelDelivery>().Property(x => x.PickupPhone).HasMaxLength(30);
        b.Entity<ParcelDelivery>().Property(x => x.PickupAddress).HasMaxLength(300);
        b.Entity<ParcelDelivery>().Property(x => x.PricingMode).HasMaxLength(40);
        foreach (var property in new[] { nameof(ParcelDelivery.BaseFare), nameof(ParcelDelivery.DistanceFare),
            nameof(ParcelDelivery.VehicleFare), nameof(ParcelDelivery.SizeFare), nameof(ParcelDelivery.ExtraStopFare),
            nameof(ParcelDelivery.InsuranceFare), nameof(ParcelDelivery.CodFee), nameof(ParcelDelivery.TotalFare),
            nameof(ParcelDelivery.CodAmount) })
            b.Entity<ParcelDelivery>().Property<decimal>(property).HasPrecision(12, 2);
        b.Entity<ParcelDelivery>().ToTable(t => t.HasCheckConstraint("CK_ParcelDeliveries_Fare",
            "[TotalFare] = [BaseFare] + [DistanceFare] + [VehicleFare] + [SizeFare] + [ExtraStopFare] + [InsuranceFare] + [CodFee] AND [TotalFare] >= 0 AND [CodAmount] >= 0"));

        b.Entity<DeliveryStop>().HasOne<MerchantImage>().WithMany().HasForeignKey(x => x.ProofPhotoId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<DeliveryStop>().HasIndex(x => new { x.DeliveryId, x.Position }).IsUnique();
        b.Entity<DeliveryStop>().Property(x => x.RecipientName).HasMaxLength(120);
        b.Entity<DeliveryStop>().Property(x => x.RecipientPhone).HasMaxLength(30);
        b.Entity<DeliveryStop>().Property(x => x.Address).HasMaxLength(300);
        b.Entity<DeliveryStop>().Property(x => x.Description).HasMaxLength(300);
        b.Entity<DeliveryStop>().Property(x => x.FailureReason).HasMaxLength(300);
        b.Entity<DeliveryStop>().Property(x => x.DeliveryPin).HasMaxLength(6);
        b.Entity<DeliveryStop>().Property(x => x.ParcelSize).HasConversion<string>().HasMaxLength(20);
        b.Entity<DeliveryStop>().Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Entity<DeliveryStop>().Property(x => x.WeightKg).HasPrecision(8, 2);
        b.Entity<DeliveryStop>().Property(x => x.CodAmount).HasPrecision(12, 2);
        b.Entity<DeliveryStop>().ToTable(t => t.HasCheckConstraint("CK_DeliveryStops_Values",
            "[Position] BETWEEN 1 AND 5 AND [WeightKg] > 0 AND [CodAmount] BETWEEN 0 AND 200"));
    }
}

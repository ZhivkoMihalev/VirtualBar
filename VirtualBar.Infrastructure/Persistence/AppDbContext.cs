using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using VirtualBar.Application.Common;
using VirtualBar.Domain.Entities;
using VirtualBar.Infrastructure.Persistence.Conversions;

namespace VirtualBar.Infrastructure.Persistence;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options), IDataProtectionKeyContext
{
    public DbSet<Bottle> Bottles => Set<Bottle>();
    public DbSet<BottleImage> BottleImages => Set<BottleImage>();
    public DbSet<BottleLike> BottleLikes => Set<BottleLike>();
    public DbSet<BottleComment> BottleComments => Set<BottleComment>();
    public DbSet<UserFollow> UserFollows => Set<UserFollow>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<NewsPost> NewsPosts => Set<NewsPost>();
    public DbSet<NewsPostTranslation> NewsPostTranslations => Set<NewsPostTranslation>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<WishListItem> WishListItems => Set<WishListItem>();
    public DbSet<Distillery> Distilleries => Set<Distillery>();
    public DbSet<DistilleryCategory> DistilleryCategories => Set<DistilleryCategory>();
    public DbSet<DistilleryTranslation> DistilleryTranslations => Set<DistilleryTranslation>();
    public DbSet<DistilleryPhoto> DistilleryPhotos => Set<DistilleryPhoto>();
    public DbSet<NewsPostDistillery> NewsPostDistilleries => Set<NewsPostDistillery>();
    public DbSet<Offer> Offers => Set<Offer>();
    public DbSet<DealRating> DealRatings => Set<DealRating>();
    public DbSet<PriceSnapshot> PriceSnapshots => Set<PriceSnapshot>();
    public DbSet<BottleReview> BottleReviews => Set<BottleReview>();
    public DbSet<BottleReviewFlavor> BottleReviewFlavors => Set<BottleReviewFlavor>();
    public DbSet<UserBadge> UserBadges => Set<UserBadge>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductRequest> ProductRequests => Set<ProductRequest>();
    public DbSet<ProductBarcode> ProductBarcodes => Set<ProductBarcode>();
    public DbSet<ProductRetiredKey> ProductRetiredKeys => Set<ProductRetiredKey>();

    /// <summary>
    /// The Data Protection keys that sign the confirmation and reset links (#187), kept here so that a link made before
    /// a restart or a deploy, or by another instance, still works.
    /// </summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);

        // Every DateTime in this codebase is UTC, but the provider column carries no offset — without
        // these the API serialises timestamps with no "Z" and clients read UTC as local time.
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<NullableUtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        foreach (var relationship in builder.Model.GetEntityTypes()
            .SelectMany(e => e.GetForeignKeys()))
        {
            relationship.DeleteBehavior = DeleteBehavior.Restrict;
        }

        builder.Entity<BottleLike>()
            .HasKey(l => new { l.BottleId, l.UserId });

        builder.Entity<UserFollow>()
            .HasKey(f => new { f.FollowerId, f.FollowedId });

        builder.Entity<UserFollow>()
            .HasOne(f => f.Follower)
            .WithMany(u => u.Following)
            .HasForeignKey(f => f.FollowerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<UserFollow>()
            .HasOne(f => f.Followed)
            .WithMany(u => u.Followers)
            .HasForeignKey(f => f.FollowedId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<Message>()
            .HasOne(m => m.Sender)
            .WithMany(u => u.SentMessages)
            .HasForeignKey(m => m.SenderId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<Message>()
            .HasOne(m => m.Receiver)
            .WithMany(u => u.ReceivedMessages)
            .HasForeignKey(m => m.ReceiverId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<Bottle>()
            .Property(b => b.AskingPrice)
            .HasColumnType("decimal(18,2)");

        // Existing rows predate the column, so the store default backfills them to a single bottle.
        builder.Entity<Bottle>()
            .Property(b => b.Quantity)
            .HasDefaultValue(1);

        builder.Entity<AppUser>()
            .HasIndex(u => u.DisplayName);

        builder.Entity<Bottle>()
            .HasIndex(b => new { b.UserId, b.IsDeleted });

        // The barcode lookup reads other collectors' bottles by barcode (#49); a GTIN is at most 14 digits.
        builder.Entity<Bottle>()
            .Property(b => b.Barcode)
            .HasMaxLength(BarcodeFormat.MaxLength);

        builder.Entity<Bottle>()
            .HasIndex(b => b.Barcode);

        // The deal a bottle came from (#130). Configured explicitly so EF never pairs it with Offer.Bottle,
        // which points the other way (the offer's bottle is the seller's, this one is the buyer's).
        builder.Entity<Bottle>()
            .HasOne(b => b.AcquiredFromOffer)
            .WithMany()
            .HasForeignKey(b => b.AcquiredFromOfferId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<UserFollow>()
            .HasIndex(f => f.FollowedId);

        builder.Entity<Message>()
            .HasIndex(m => m.SenderId);

        builder.Entity<Message>()
            .HasIndex(m => m.ReceiverId);

        builder.Entity<BottleComment>()
            .HasIndex(c => c.BottleId);

        builder.Entity<NewsPostTranslation>(e =>
        {
            e.HasKey(t => new { t.PostId, t.LanguageCode });
            e.HasOne(t => t.Post)
                .WithMany(p => p.Translations)
                .HasForeignKey(t => t.PostId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Notification>(e =>
        {
            e.HasOne(n => n.User)
                .WithMany()
                .HasForeignKey(n => n.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(n => n.Actor)
                .WithMany()
                .HasForeignKey(n => n.ActorId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasIndex(n => new { n.UserId, n.IsDeleted, n.CreatedAt });
        });

        builder.Entity<WishListItem>(e =>
        {
            e.HasOne(w => w.User)
                .WithMany()
                .HasForeignKey(w => w.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(w => w.Distillery)
                .WithMany()
                .HasForeignKey(w => w.DistilleryId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(w => w.Product)
                .WithMany()
                .HasForeignKey(w => w.ProductId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasIndex(w => new { w.UserId, w.IsDeleted });
        });

        builder.Entity<Distillery>(e =>
        {
            e.HasIndex(d => d.Name)
                .IsUnique();

            e.HasMany(d => d.Bottles)
                .WithOne(b => b.Distillery)
                .HasForeignKey(b => b.DistilleryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<DistilleryCategory>()
            .HasKey(dc => new { dc.DistilleryId, dc.Category });

        builder.Entity<DistilleryCategory>()
            .HasOne(dc => dc.Distillery)
            .WithMany(d => d.Categories)
            .HasForeignKey(dc => dc.DistilleryId)
            .OnDelete(DeleteBehavior.Cascade);

        // The admin-written profile (#142). The seeder never writes these columns and tables, so a restart keeps them.
        builder.Entity<Distillery>()
            .Property(d => d.WebsiteUrl)
            .HasMaxLength(DistilleryProfileLimits.MaxWebsiteUrlLength);

        builder.Entity<DistilleryTranslation>(e =>
        {
            e.HasKey(t => new { t.DistilleryId, t.LanguageCode });
            e.Property(t => t.LanguageCode).HasMaxLength(8);
            e.HasOne(t => t.Distillery)
                .WithMany(d => d.Translations)
                .HasForeignKey(t => t.DistilleryId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<DistilleryPhoto>(e =>
        {
            e.HasOne(p => p.Distillery)
                .WithMany(d => d.Photos)
                .HasForeignKey(p => p.DistilleryId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(p => new { p.DistilleryId, p.IsDeleted });
        });

        builder.Entity<NewsPostDistillery>(e =>
        {
            e.HasKey(t => new { t.PostId, t.DistilleryId });
            e.HasOne(t => t.Post)
                .WithMany(p => p.Distilleries)
                .HasForeignKey(t => t.PostId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(t => t.Distillery)
                .WithMany()
                .HasForeignKey(t => t.DistilleryId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(t => t.DistilleryId);
        });

        builder.Entity<Offer>(e =>
        {
            e.Property(o => o.OfferedPrice)
                .HasColumnType("decimal(18,2)");

            // One PENDING offer per buyer per bottle — DB-enforced. The decorator's pre-check is only a
            // friendly fast path; this filtered unique index closes the concurrent-create race (Pending = 0).
            e.HasIndex(o => new { o.BottleId, o.BuyerId })
                .IsUnique()
                .HasFilter("[Status] = 0 AND [IsDeleted] = 0");

            e.HasOne(o => o.Bottle)
                .WithMany()
                .HasForeignKey(o => o.BottleId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(o => o.Buyer)
                .WithMany()
                .HasForeignKey(o => o.BuyerId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(o => o.Seller)
                .WithMany()
                .HasForeignKey(o => o.SellerId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<DealRating>(e =>
        {
            e.Property(r => r.Comment)
                .HasMaxLength(500);

            // One live rating per side per deal (#128) — DB-enforced. The decorator's pre-check is only a friendly
            // fast path; this filtered unique index closes the concurrent-create race.
            e.HasIndex(r => new { r.OfferId, r.RaterId })
                .IsUnique()
                .HasFilter("[IsDeleted] = 0");

            // A collector's ratings, for their summary next to every listing and on their bar.
            e.HasIndex(r => new { r.RatedUserId, r.IsDeleted });

            e.HasOne(r => r.Offer)
                .WithMany()
                .HasForeignKey(r => r.OfferId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(r => r.Rater)
                .WithMany()
                .HasForeignKey(r => r.RaterId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(r => r.RatedUser)
                .WithMany()
                .HasForeignKey(r => r.RatedUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<PriceSnapshot>(e =>
        {
            e.Property(p => p.EstimatedPrice)
                .HasColumnType("decimal(18,2)");

            e.Property(p => p.LowEstimate)
                .HasColumnType("decimal(18,2)");

            e.Property(p => p.HighEstimate)
                .HasColumnType("decimal(18,2)");

            // No explicit column type: a non-length-bounded string already maps to nvarchar(max) on SQL
            // Server (matching the existing migration) while staying provider-agnostic (TEXT on SQLite).

            e.HasIndex(p => p.ProductKey)
                .IsUnique();

            e.HasIndex(p => new { p.Category, p.FetchedAt });

            e.HasIndex(p => p.Barcode);
        });

        builder.Entity<BottleReview>(e =>
        {
            // One review per (BottleId, UserId) — DB-enforced. The decorator's already-reviewed pre-check is
            // only a friendly fast path; this filtered unique index closes the concurrent-create race.
            e.HasIndex(r => new { r.BottleId, r.UserId })
                .IsUnique()
                .HasFilter("[IsDeleted] = 0");

            e.HasIndex(r => new { r.BottleId, r.IsDeleted });
        });

        builder.Entity<BottleReviewFlavor>(e =>
        {
            e.HasKey(f => new { f.ReviewId, f.Flavor });

            e.HasOne(f => f.Review)
                .WithMany(r => r.Flavors)
                .HasForeignKey(f => f.ReviewId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<UserBadge>(e =>
        {
            e.HasKey(b => new { b.UserId, b.Badge });

            e.HasIndex(b => b.UserId);

            e.HasOne(b => b.User)
                .WithMany(u => u.Badges)
                .HasForeignKey(b => b.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Product>(e =>
        {
            e.HasIndex(p => p.CanonicalKey)
                .IsUnique()
                .HasFilter("[IsDeleted] = 0");

            e.HasIndex(p => p.Barcode);

            e.HasIndex(p => new { p.Category, p.Name });

            // A year is either the vintage or the edition, never both (#59).
            e.ToTable(t => t.HasCheckConstraint(
                "CK_Products_OneYearKind", "[VintageYear] IS NULL OR [ReleaseYear] IS NULL"));
        });

        builder.Entity<ProductRetiredKey>(e =>
        {
            // The same length as Product.CanonicalKey, whose unique index gives it nvarchar(450).
            e.Property(k => k.CanonicalKey)
                .HasMaxLength(450);

            e.HasIndex(k => new { k.ProductId, k.CanonicalKey });

            e.HasOne(k => k.Product)
                .WithMany()
                .HasForeignKey(k => k.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<ProductBarcode>(e =>
        {
            e.Property(b => b.Barcode)
                .HasMaxLength(BarcodeFormat.MaxLength);

            // Not unique: two collectors linking the same new pair at the same moment both get a row, which a lookup
            // tolerates (the oldest wins), while a unique index would fail one of the two bottle saves.
            e.HasIndex(b => new { b.Barcode, b.ProductId });

            e.HasOne(b => b.Product)
                .WithMany()
                .HasForeignKey(b => b.ProductId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(b => b.AddedByUser)
                .WithMany()
                .HasForeignKey(b => b.AddedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<ProductRequest>(e =>
        {
            e.HasIndex(r => r.CanonicalKey)
                .IsUnique()
                .HasFilter("[Status] = 0 AND [IsDeleted] = 0");

            // The same rule as a product's years (#59).
            e.ToTable(t => t.HasCheckConstraint(
                "CK_ProductRequests_OneYearKind", "[VintageYear] IS NULL OR [ReleaseYear] IS NULL"));

            e.HasIndex(r => new { r.UserId, r.IsDeleted });

            e.HasIndex(r => new { r.Status, r.IsDeleted, r.CreatedAt });

            e.HasOne<Bottle>()
                .WithMany()
                .HasForeignKey(r => r.SourceBottleId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}

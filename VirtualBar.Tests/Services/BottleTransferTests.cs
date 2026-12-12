using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Services;

namespace VirtualBar.Tests.Services;

/// <summary>
/// <see cref="BottleTransfer.MoveReservedAsync"/> for more than one bottle at a time, which auctions need (#215). Moving
/// one bottle, the copied fields and the image copy are covered through <c>OfferServiceTests</c>'s confirm-receipt tests.
/// <see cref="BottleTransfer.AddToBuyersBarAsync"/>: which entry a bought bottle joins (#220), for offers and auctions.
/// </summary>
public sealed class BottleTransferTests
{
    private static readonly DateTime Now = new(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);

    // SQLite in-memory: EF InMemory does not support ExecuteUpdateAsync.
    private static AppDbContext CreateSqliteDbContext(IInterceptor? interceptor = null)
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection);
        if (interceptor is not null)
            options.AddInterceptors(interceptor);
        var db = new AppDbContext(options.Options);
        db.Database.EnsureCreated();
        return db;
    }

    /// <summary>Removes the buyer's entry just before the update that would add the bought bottle to it.</summary>
    private sealed class RemoveEntryBeforeJoinInterceptor : DbCommandInterceptor
    {
        public Guid? EntryId { get; set; }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            var updatesTheEntry = EntryId is not null && command.Parameters
                .Cast<DbParameter>()
                .Any(p => string.Equals(p.Value?.ToString(), EntryId.ToString(), StringComparison.OrdinalIgnoreCase));

            if (updatesTheEntry)
            {
                var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(command.Connection!).Options;
                await using var ownersContext = new AppDbContext(options);
                await ownersContext.Database.UseTransactionAsync(command.Transaction, cancellationToken);
                await ownersContext.Bottles
                    .Where(b => b.Id == EntryId)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(b => b.IsDeleted, true), cancellationToken);
                EntryId = null;
            }

            return result;
        }
    }

    private static Product SeedProduct(AppDbContext db)
    {
        var product = new Product
        {
            Name = "16 Year Old",
            Brand = "Lagavulin",
            Category = SpiritCategory.Whisky,
            CanonicalKey = $"lagavulin|16-year-old|{Guid.NewGuid()}",
            Origin = ProductOrigin.Seeded,
        };
        db.Products.Add(product);
        db.SaveChanges();
        return product;
    }

    /// <summary>A bottle of the buyer's: their own entry, or with <paramref name="hidden"/> the copy of a bought one.</summary>
    private static Bottle SeedBuyersBottle(
        AppDbContext db,
        Guid buyerId,
        Guid? productId,
        int quantity = 1,
        int? vintageYear = 2005,
        BottleCondition condition = BottleCondition.Sealed,
        bool hidden = false,
        DateTime? createdAt = null)
    {
        var bottle = new Bottle
        {
            UserId = buyerId,
            Name = "Lagavulin 16",
            Category = SpiritCategory.Whisky,
            ProductId = productId,
            VintageYear = vintageYear,
            Condition = condition,
            Quantity = quantity,
            IsDeleted = hidden,
            DeletedAt = hidden ? Now.AddDays(-1) : null,
            CreatedAt = createdAt ?? Now.AddDays(-30),
            UpdatedAt = createdAt ?? Now.AddDays(-30),
        };
        db.Bottles.Add(bottle);
        db.SaveChanges();
        return bottle;
    }

    private static Task<Bottle> ReadAsync(AppDbContext db, Guid bottleId) =>
        db.Bottles.AsNoTracking().SingleAsync(b => b.Id == bottleId);

    private static AppUser SeedUser(AppDbContext db, string name)
    {
        var user = new AppUser { Id = Guid.NewGuid(), UserName = $"{name}@example.com", Email = $"{name}@example.com", DisplayName = name };
        db.Users.Add(user);
        db.SaveChanges();
        return user;
    }

    private static Bottle SeedBottle(AppDbContext db, Guid sellerId, int quantity, int reservedQuantity)
    {
        var bottle = new Bottle
        {
            UserId = sellerId,
            Name = "Lagavulin 16",
            Category = SpiritCategory.Whisky,
            Age = 16,
            VolumeMl = 700,
            Quantity = quantity,
            ReservedQuantity = reservedQuantity,
            Description = "The seller's own note",
        };
        db.Bottles.Add(bottle);
        db.SaveChanges();
        return bottle;
    }

    [Fact]
    public async Task MoveReservedAsync_WhenPartOfTheEntry_MovesThoseBottlesAndKeepsTheRest()
    {
        using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "seller");
        var buyer = SeedUser(db, "buyer");
        var bottle = SeedBottle(db, seller.Id, quantity: 5, reservedQuantity: 3);
        var marked = false;

        var moved = await BottleTransfer.MoveReservedAsync(
            db, bottle.Id, 3, buyer.Id, _ => marked = true, Now, CancellationToken.None);
        await db.SaveChangesAsync();

        Assert.NotNull(moved);
        Assert.True(marked);
        var sellers = await db.Bottles.AsNoTracking().FirstAsync(b => b.Id == bottle.Id);
        Assert.Equal(2, sellers.Quantity);
        Assert.Equal(0, sellers.ReservedQuantity);
        Assert.False(sellers.IsDeleted);

        var buyers = await db.Bottles.AsNoTracking().SingleAsync(b => b.UserId == buyer.Id);
        Assert.Equal(3, buyers.Quantity);
        Assert.Equal("Lagavulin 16", buyers.Name);
        Assert.Equal(16, buyers.Age);
        Assert.Null(buyers.Description);
        Assert.False(buyers.IsForSale);
    }

    [Fact]
    public async Task MoveReservedAsync_WhenEveryBottleOfTheEntry_DeletesTheSellersEntry()
    {
        using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "seller");
        var buyer = SeedUser(db, "buyer");
        var bottle = SeedBottle(db, seller.Id, quantity: 2, reservedQuantity: 2);

        var moved = await BottleTransfer.MoveReservedAsync(
            db, bottle.Id, 2, buyer.Id, _ => { }, Now, CancellationToken.None);
        await db.SaveChangesAsync();

        Assert.NotNull(moved);
        var sellers = await db.Bottles.AsNoTracking().FirstAsync(b => b.Id == bottle.Id);
        Assert.True(sellers.IsDeleted);
        Assert.Equal(Now, sellers.DeletedAt);
        Assert.Equal(2, (await db.Bottles.AsNoTracking().SingleAsync(b => b.UserId == buyer.Id)).Quantity);
    }

    [Fact]
    public async Task MoveReservedAsync_WhenFewerReservedThanAsked_MovesNothing()
    {
        using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "seller");
        var buyer = SeedUser(db, "buyer");
        var bottle = SeedBottle(db, seller.Id, quantity: 5, reservedQuantity: 1);

        var moved = await BottleTransfer.MoveReservedAsync(
            db, bottle.Id, 2, buyer.Id, _ => { }, Now, CancellationToken.None);
        await db.SaveChangesAsync();

        Assert.Null(moved);
        var sellers = await db.Bottles.AsNoTracking().FirstAsync(b => b.Id == bottle.Id);
        Assert.Equal(5, sellers.Quantity);
        Assert.Equal(1, sellers.ReservedQuantity);
        Assert.False(await db.Bottles.AnyAsync(b => b.UserId == buyer.Id));
    }

    /// <summary>A bought bottle the buyer already has goes into that entry, up to the most an entry holds (#220).</summary>
    [Theory]
    [InlineData(1, 3)]
    [InlineData(97, 99)]
    public async Task AddToBuyersBarAsync_WhenTheBuyerHasTheSameBottle_AddsItToThatEntry(int had, int has)
    {
        using var db = CreateSqliteDbContext();
        var buyer = SeedUser(db, "buyer");
        var product = SeedProduct(db);
        var entry = SeedBuyersBottle(db, buyer.Id, product.Id, quantity: had);
        var copy = SeedBuyersBottle(db, buyer.Id, product.Id, quantity: 2, hidden: true);

        var added = await BottleTransfer.AddToBuyersBarAsync(db, b => b.Id == copy.Id, Now, CancellationToken.None);

        Assert.Equal(entry.Id, added);
        var joined = await ReadAsync(db, entry.Id);
        Assert.Equal(has, joined.Quantity);
        Assert.Equal(entry.CreatedAt, joined.CreatedAt);
        Assert.Equal(Now, joined.UpdatedAt);
        Assert.True((await ReadAsync(db, copy.Id)).IsDeleted);
    }

    [Fact]
    public async Task AddToBuyersBarAsync_WhenNeitherHasAVintage_AddsItToThatEntry()
    {
        using var db = CreateSqliteDbContext();
        var buyer = SeedUser(db, "buyer");
        var product = SeedProduct(db);
        var entry = SeedBuyersBottle(db, buyer.Id, product.Id, vintageYear: null);
        var copy = SeedBuyersBottle(db, buyer.Id, product.Id, vintageYear: null, hidden: true);

        var added = await BottleTransfer.AddToBuyersBarAsync(db, b => b.Id == copy.Id, Now, CancellationToken.None);

        Assert.Equal(entry.Id, added);
        Assert.Equal(2, (await ReadAsync(db, entry.Id)).Quantity);
    }

    [Fact]
    public async Task AddToBuyersBarAsync_WhenSeveralEntriesAreTheSameBottle_AddsItToTheOldest()
    {
        using var db = CreateSqliteDbContext();
        var buyer = SeedUser(db, "buyer");
        var product = SeedProduct(db);
        var newer = SeedBuyersBottle(db, buyer.Id, product.Id, createdAt: Now.AddDays(-2));
        var oldest = SeedBuyersBottle(db, buyer.Id, product.Id, createdAt: Now.AddDays(-9));
        var copy = SeedBuyersBottle(db, buyer.Id, product.Id, hidden: true);

        var added = await BottleTransfer.AddToBuyersBarAsync(db, b => b.Id == copy.Id, Now, CancellationToken.None);

        Assert.Equal(oldest.Id, added);
        Assert.Equal(2, (await ReadAsync(db, oldest.Id)).Quantity);
        Assert.Equal(1, (await ReadAsync(db, newer.Id)).Quantity);
    }

    [Fact]
    public async Task AddToBuyersBarAsync_WhenTheOldestEntryIsFull_AddsItToTheNextOne()
    {
        using var db = CreateSqliteDbContext();
        var buyer = SeedUser(db, "buyer");
        var product = SeedProduct(db);
        var full = SeedBuyersBottle(db, buyer.Id, product.Id, quantity: 99, createdAt: Now.AddDays(-9));
        var next = SeedBuyersBottle(db, buyer.Id, product.Id, createdAt: Now.AddDays(-2));
        var copy = SeedBuyersBottle(db, buyer.Id, product.Id, hidden: true);

        var added = await BottleTransfer.AddToBuyersBarAsync(db, b => b.Id == copy.Id, Now, CancellationToken.None);

        Assert.Equal(next.Id, added);
        Assert.Equal(99, (await ReadAsync(db, full.Id)).Quantity);
        Assert.Equal(2, (await ReadAsync(db, next.Id)).Quantity);
    }

    /// <summary>
    /// An entry the buyer has listed, with a bottle reserved for another buyer, takes the bought bottle and keeps its
    /// listing, its reservation and its place on the shelf: only its bottles grow (#220).
    /// </summary>
    [Fact]
    public async Task AddToBuyersBarAsync_WhenTheEntryIsListedAndReserved_KeepsItsListingAndReservations()
    {
        using var db = CreateSqliteDbContext();
        var buyer = SeedUser(db, "buyer");
        var product = SeedProduct(db);
        var entry = SeedBuyersBottle(db, buyer.Id, product.Id, quantity: 3);
        entry.IsForSale = true;
        entry.ForSaleQuantity = 1;
        entry.ReservedQuantity = 1;
        entry.AskingPrice = 250m;
        entry.Currency = "EUR";
        entry.ForSaleAt = Now.AddDays(-3);
        entry.DisplayOrder = 4;
        db.SaveChanges();
        var copy = SeedBuyersBottle(db, buyer.Id, product.Id, hidden: true);

        var added = await BottleTransfer.AddToBuyersBarAsync(db, b => b.Id == copy.Id, Now, CancellationToken.None);

        Assert.Equal(entry.Id, added);
        var joined = await ReadAsync(db, entry.Id);
        Assert.Equal(4, joined.Quantity);
        Assert.True(joined.IsForSale);
        Assert.Equal(1, joined.ForSaleQuantity);
        Assert.Equal(1, joined.ReservedQuantity);
        Assert.Equal(250m, joined.AskingPrice);
        Assert.Equal("EUR", joined.Currency);
        Assert.Equal(Now.AddDays(-3), joined.ForSaleAt);
        Assert.Equal(4, joined.DisplayOrder);
    }

    public enum Difference { Condition, Vintage, Product, NoProduct, RemovedEntry, OtherCollector, TooMany }

    /// <summary>
    /// Without an entry of the same catalog product, vintage and condition, or one with room for the bottles, the copy
    /// itself joins the bar as the buyer's newest bottle, as before #220.
    /// </summary>
    [Theory]
    [InlineData(Difference.Condition)]
    [InlineData(Difference.Vintage)]
    [InlineData(Difference.Product)]
    [InlineData(Difference.NoProduct)]
    [InlineData(Difference.RemovedEntry)]
    [InlineData(Difference.OtherCollector)]
    [InlineData(Difference.TooMany)]
    public async Task AddToBuyersBarAsync_WhenNoEntryIsTheSameBottle_RestoresTheCopy(Difference difference)
    {
        using var db = CreateSqliteDbContext();
        var buyer = SeedUser(db, "buyer");
        var other = SeedUser(db, "other");
        var product = SeedProduct(db);
        var copyProductId = difference == Difference.NoProduct ? (Guid?)null : product.Id;
        var entry = SeedBuyersBottle(
            db,
            difference == Difference.OtherCollector ? other.Id : buyer.Id,
            difference switch
            {
                Difference.Product => SeedProduct(db).Id,
                Difference.NoProduct => null,
                _ => product.Id,
            },
            quantity: difference == Difference.TooMany ? 98 : 1,
            vintageYear: difference == Difference.Vintage ? 2010 : 2005,
            condition: difference == Difference.Condition ? BottleCondition.Opened : BottleCondition.Sealed,
            hidden: difference == Difference.RemovedEntry);
        var copy = SeedBuyersBottle(db, buyer.Id, copyProductId, quantity: 2, hidden: true);

        var added = await BottleTransfer.AddToBuyersBarAsync(db, b => b.Id == copy.Id, Now, CancellationToken.None);

        Assert.Equal(copy.Id, added);
        var restored = await ReadAsync(db, copy.Id);
        Assert.False(restored.IsDeleted);
        Assert.Null(restored.DeletedAt);
        Assert.Equal(Now, restored.CreatedAt);
        Assert.Equal(2, restored.Quantity);
        Assert.Equal(difference == Difference.TooMany ? 98 : 1, (await ReadAsync(db, entry.Id)).Quantity);
    }

    /// <summary>The buyer removes the entry between the lookup and the update: the bottle is not lost with it.</summary>
    [Fact]
    public async Task AddToBuyersBarAsync_WhenTheEntryIsRemovedJustBeforeTheJoin_RestoresTheCopy()
    {
        var interceptor = new RemoveEntryBeforeJoinInterceptor();
        using var db = CreateSqliteDbContext(interceptor);
        var buyer = SeedUser(db, "buyer");
        var product = SeedProduct(db);
        var entry = SeedBuyersBottle(db, buyer.Id, product.Id);
        var copy = SeedBuyersBottle(db, buyer.Id, product.Id, hidden: true);
        interceptor.EntryId = entry.Id;

        await using var transaction = await db.Database.BeginTransactionAsync();
        var added = await BottleTransfer.AddToBuyersBarAsync(db, b => b.Id == copy.Id, Now, CancellationToken.None);
        await transaction.CommitAsync();

        Assert.Equal(copy.Id, added);
        Assert.False((await ReadAsync(db, copy.Id)).IsDeleted);
        var removed = await ReadAsync(db, entry.Id);
        Assert.True(removed.IsDeleted);
        Assert.Equal(1, removed.Quantity);
    }

    /// <summary>Only a hidden copy is added: one already in the bar, or none at all, changes nothing.</summary>
    [Fact]
    public async Task AddToBuyersBarAsync_WhenThereIsNoHiddenCopy_ReturnsNullAndChangesNothing()
    {
        using var db = CreateSqliteDbContext();
        var buyer = SeedUser(db, "buyer");
        var product = SeedProduct(db);
        var entry = SeedBuyersBottle(db, buyer.Id, product.Id);
        var inTheBar = SeedBuyersBottle(db, buyer.Id, product.Id);

        var added = await BottleTransfer.AddToBuyersBarAsync(db, b => b.Id == inTheBar.Id, Now, CancellationToken.None);

        Assert.Null(added);
        Assert.Equal(1, (await ReadAsync(db, entry.Id)).Quantity);
        Assert.Equal(1, (await ReadAsync(db, inTheBar.Id)).Quantity);
    }
}

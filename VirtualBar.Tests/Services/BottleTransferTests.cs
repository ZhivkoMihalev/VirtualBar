using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Services;

namespace VirtualBar.Tests.Services;

/// <summary>
/// <see cref="BottleTransfer.MoveReservedAsync"/> for more than one bottle at a time, which auctions need (#215). Moving
/// one bottle, the copied fields and the image copy are covered through <c>OfferServiceTests</c>'s confirm-receipt tests.
/// </summary>
public sealed class BottleTransferTests
{
    private static readonly DateTime Now = new(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);

    // SQLite in-memory: EF InMemory does not support ExecuteUpdateAsync.
    private static AppDbContext CreateSqliteDbContext()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();
        return db;
    }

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
}

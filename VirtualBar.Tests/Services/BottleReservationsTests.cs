using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using VirtualBar.Domain.Entities;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Services;

namespace VirtualBar.Tests.Services;

/// <summary>
/// <see cref="BottleReservations"/> for more than one bottle at a time, which auctions need (#215). Reserving and freeing
/// one bottle is covered through <c>OfferServiceTests</c>, which runs it for every accept and cancel.
/// </summary>
public sealed class BottleReservationsTests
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

    private static Bottle SeedBottle(
        AppDbContext db,
        int quantity,
        int reservedQuantity = 0,
        int forSaleQuantity = 0,
        bool isDeleted = false)
    {
        var user = new AppUser { Id = Guid.NewGuid(), UserName = "seller@example.com", Email = "seller@example.com", DisplayName = "Seller" };
        db.Users.Add(user);

        var bottle = new Bottle
        {
            UserId = user.Id,
            Name = "Lagavulin 16",
            Quantity = quantity,
            ReservedQuantity = reservedQuantity,
            ForSaleQuantity = forSaleQuantity,
            IsForSale = forSaleQuantity > 0,
            AskingPrice = forSaleQuantity > 0 ? 120m : null,
            Currency = forSaleQuantity > 0 ? "EUR" : null,
            ForSaleAt = forSaleQuantity > 0 ? Now.AddDays(-1) : null,
            IsDeleted = isDeleted,
        };
        db.Bottles.Add(bottle);
        db.SaveChanges();
        return bottle;
    }

    private static Task<Bottle> ReloadAsync(AppDbContext db, Guid bottleId) =>
        db.Bottles.AsNoTracking().FirstAsync(b => b.Id == bottleId);

    [Fact]
    public async Task ReserveAsync_WhenSeveralFreeBottles_ReservesThemAll()
    {
        using var db = CreateSqliteDbContext();
        var bottle = SeedBottle(db, quantity: 5, reservedQuantity: 1);

        var reserved = await BottleReservations.ReserveAsync(db, bottle.Id, 3, Now, CancellationToken.None);

        Assert.True(reserved);
        var saved = await ReloadAsync(db, bottle.Id);
        Assert.Equal(4, saved.ReservedQuantity);
        Assert.Equal(5, saved.Quantity);
        Assert.Equal(Now, saved.UpdatedAt);
    }

    [Fact]
    public async Task ReserveAsync_WhenFewerFreeBottlesThanAsked_ReservesNothing()
    {
        using var db = CreateSqliteDbContext();
        var bottle = SeedBottle(db, quantity: 5, reservedQuantity: 3);

        var reserved = await BottleReservations.ReserveAsync(db, bottle.Id, 3, Now, CancellationToken.None);

        Assert.False(reserved);
        Assert.Equal(3, (await ReloadAsync(db, bottle.Id)).ReservedQuantity);
    }

    [Fact]
    public async Task ReserveAsync_WhenDeletedEntry_ReservesNothing()
    {
        using var db = CreateSqliteDbContext();
        var bottle = SeedBottle(db, quantity: 5, isDeleted: true);

        var reserved = await BottleReservations.ReserveAsync(db, bottle.Id, 2, Now, CancellationToken.None);

        Assert.False(reserved);
        Assert.Equal(0, (await ReloadAsync(db, bottle.Id)).ReservedQuantity);
    }

    [Fact]
    public async Task ReserveAsync_WhenFewerThanTheListedBottles_KeepsTheRestListed()
    {
        using var db = CreateSqliteDbContext();
        var bottle = SeedBottle(db, quantity: 6, forSaleQuantity: 4);

        await BottleReservations.ReserveAsync(db, bottle.Id, 3, Now, CancellationToken.None);

        var saved = await ReloadAsync(db, bottle.Id);
        Assert.True(saved.IsForSale);
        Assert.Equal(1, saved.ForSaleQuantity);
        Assert.Equal(120m, saved.AskingPrice);
        Assert.Equal("EUR", saved.Currency);
        Assert.NotNull(saved.ForSaleAt);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    public async Task ReserveAsync_WhenAtLeastTheListedBottles_UnlistsTheEntry(int quantity)
    {
        using var db = CreateSqliteDbContext();
        var bottle = SeedBottle(db, quantity: 6, forSaleQuantity: 3);

        await BottleReservations.ReserveAsync(db, bottle.Id, quantity, Now, CancellationToken.None);

        var saved = await ReloadAsync(db, bottle.Id);
        Assert.False(saved.IsForSale);
        Assert.Equal(0, saved.ForSaleQuantity);
        Assert.Null(saved.AskingPrice);
        Assert.Null(saved.Currency);
        Assert.Null(saved.ForSaleAt);
        Assert.Equal(quantity, saved.ReservedQuantity);
    }

    [Fact]
    public async Task ReserveAsync_WhenUnlistedEntry_LeavesItUnlisted()
    {
        using var db = CreateSqliteDbContext();
        var bottle = SeedBottle(db, quantity: 4);

        await BottleReservations.ReserveAsync(db, bottle.Id, 2, Now, CancellationToken.None);

        var saved = await ReloadAsync(db, bottle.Id);
        Assert.False(saved.IsForSale);
        Assert.Equal(0, saved.ForSaleQuantity);
    }

    [Fact]
    public async Task ReleaseAsync_WhenSeveralReservedBottles_FreesThem()
    {
        using var db = CreateSqliteDbContext();
        var bottle = SeedBottle(db, quantity: 5, reservedQuantity: 4);

        var released = await BottleReservations.ReleaseAsync(db, bottle.Id, 3, Now, CancellationToken.None);

        Assert.True(released);
        var saved = await ReloadAsync(db, bottle.Id);
        Assert.Equal(1, saved.ReservedQuantity);
        Assert.Equal(5, saved.Quantity);
        Assert.False(saved.IsForSale);
    }

    [Fact]
    public async Task ReleaseAsync_WhenFewerReservedThanAsked_FreesNothing()
    {
        using var db = CreateSqliteDbContext();
        var bottle = SeedBottle(db, quantity: 5, reservedQuantity: 2);

        var released = await BottleReservations.ReleaseAsync(db, bottle.Id, 3, Now, CancellationToken.None);

        Assert.False(released);
        Assert.Equal(2, (await ReloadAsync(db, bottle.Id)).ReservedQuantity);
    }
}

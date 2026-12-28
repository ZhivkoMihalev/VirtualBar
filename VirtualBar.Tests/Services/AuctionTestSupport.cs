using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Moq;
using VirtualBar.Application.Interfaces;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Tests.Services.Pricing;

namespace VirtualBar.Tests.Services;

/// <summary>
/// What the auction tests share (#215): the SQLite database the conditional updates need, the clock, and seeds of an
/// auction in any state, so <c>AuctionServiceTests</c>, <c>AuctionDealServiceTests</c>, <c>AuctionCloserTests</c> and the
/// decorator tests build the same rows the same way.
/// </summary>
internal static class AuctionTestSupport
{
    /// <summary>The tests' "now": a fixed moment, moved on with <see cref="MutableTimeProvider.Advance"/>.</summary>
    public static readonly DateTimeOffset Start = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

    public static MutableTimeProvider Clock() => new(Start);

    /// <summary>SQLite in memory: the conditional updates (<c>ExecuteUpdateAsync</c>) and the filtered unique indexes.</summary>
    public static AppDbContext CreateSqliteDbContext(params IInterceptor[] interceptors)
    {
        var connection = new SqliteConnection("DataSource=:memory:;Foreign Keys=True");
        connection.Open();
        var builder = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection);

        if (interceptors.Length > 0)
            builder.AddInterceptors(interceptors);

        var db = new AppDbContext(builder.Options);
        db.Database.EnsureCreated();
        return db;
    }

    /// <summary>A second context on the same connection, as another request would have.</summary>
    public static AppDbContext OtherContext(AppDbContext db) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(db.Database.GetDbConnection()).Options);

    /// <summary>A context on the same database as <paramref name="db"/> that runs <paramref name="interceptor"/>.</summary>
    public static AppDbContext OtherContext(AppDbContext db, IInterceptor interceptor) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(db.Database.GetDbConnection())
            .AddInterceptors(interceptor)
            .Options);

    /// <summary>A context on <paramref name="connection"/>: another instance or request, inside an interceptor.</summary>
    public static AppDbContext ContextOn(DbConnection connection) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);

    public static ICurrentUser CurrentUser(Guid? userId, bool isAdmin = false)
    {
        var mock = new Mock<ICurrentUser>();
        mock.Setup(u => u.UserId).Returns(userId ?? Guid.Empty);
        mock.Setup(u => u.IsAuthenticated).Returns(userId is not null);
        mock.Setup(u => u.IsAdmin).Returns(isAdmin);
        return mock.Object;
    }

    public static AppUser SeedUser(AppDbContext db, string displayName, string? avatarUrl = null)
    {
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            UserName = $"{displayName}@example.com",
            Email = $"{displayName}@example.com",
            DisplayName = displayName,
            AvatarUrl = avatarUrl,
        };
        db.Users.Add(user);
        db.SaveChanges();
        return user;
    }

    public static Bottle SeedBottle(
        AppDbContext db,
        Guid userId,
        string name = "Lagavulin 16",
        int quantity = 1,
        int reservedQuantity = 0,
        int forSaleQuantity = 0,
        Guid? productId = null,
        SpiritCategory category = SpiritCategory.Whisky,
        int? vintageYear = null,
        BottleCondition condition = BottleCondition.Sealed,
        bool isDeleted = false,
        bool withPhoto = false)
    {
        var bottle = new Bottle
        {
            UserId = userId,
            Name = name,
            Category = category,
            Condition = condition,
            VintageYear = vintageYear,
            ProductId = productId,
            Quantity = quantity,
            ReservedQuantity = reservedQuantity,
            IsForSale = forSaleQuantity > 0,
            ForSaleQuantity = forSaleQuantity,
            AskingPrice = forSaleQuantity > 0 ? 150m : null,
            Currency = forSaleQuantity > 0 ? "EUR" : null,
            ForSaleAt = forSaleQuantity > 0 ? Start.UtcDateTime : null,
            IsDeleted = isDeleted,
            DeletedAt = isDeleted ? Start.UtcDateTime : null,
        };
        // A lot needs a photo of every bottle (#237).
        if (withPhoto)
            bottle.Images.Add(new BottleImage { Url = $"/uploads/bottles/{name}.jpg", IsPrimary = true });
        db.Bottles.Add(bottle);
        db.SaveChanges();
        return bottle;
    }

    public static Product SeedProduct(
        AppDbContext db, string name = "Lagavulin 16", string? brand = null, Distillery? distillery = null)
    {
        var product = new Product
        {
            Name = name,
            Brand = brand,
            Distillery = distillery,
            CanonicalKey = $"{name}-{Guid.NewGuid()}",
            Category = SpiritCategory.Whisky,
        };
        db.Products.Add(product);
        db.SaveChanges();
        return product;
    }

    public static void SeedImage(
        AppDbContext db, Guid bottleId, string url, bool isPrimary = true, bool isDeleted = false, int sortOrder = 0)
    {
        db.BottleImages.Add(new BottleImage
        {
            BottleId = bottleId, Url = url, IsPrimary = isPrimary, IsDeleted = isDeleted, SortOrder = sortOrder,
        });
        db.SaveChanges();
    }

    public static void SeedFollow(AppDbContext db, Guid followerId, Guid followedId)
    {
        db.UserFollows.Add(new UserFollow { FollowerId = followerId, FollowedId = followedId });
        db.SaveChanges();
    }

    /// <summary>
    /// An auction holding <paramref name="items"/> (bottle, quantity), in that order. It reserves nothing: a test that
    /// needs the bottles reserved seeds them with their <c>ReservedQuantity</c>.
    /// </summary>
    public static Auction SeedAuction(
        AppDbContext db,
        Guid sellerId,
        IEnumerable<(Guid BottleId, int Quantity)> items,
        string title = "Lagavulin 16",
        decimal startingPrice = 100m,
        decimal? currentPrice = null,
        Guid? leadingBidderId = null,
        int bidsCount = 0,
        decimal? minIncrement = null,
        decimal? reservePrice = null,
        DateTime? endsAt = null,
        AuctionStatus status = AuctionStatus.Active,
        DateTime? createdAt = null,
        DateTime? endingSoonSentAt = null,
        string currency = "EUR",
        bool isDeleted = false)
    {
        var auction = new Auction
        {
            SellerId = sellerId,
            Title = title,
            Currency = currency,
            StartingPrice = startingPrice,
            CurrentPrice = currentPrice,
            LeadingBidderId = leadingBidderId,
            BidsCount = bidsCount,
            MinIncrement = minIncrement,
            ReservePrice = reservePrice,
            StartsAt = Start.UtcDateTime.AddDays(-1),
            EndsAt = endsAt ?? Start.UtcDateTime.AddDays(1),
            Status = status,
            EndedAt = status is AuctionStatus.Sold or AuctionStatus.Unsold ? Start.UtcDateTime : null,
            EndingSoonSentAt = endingSoonSentAt,
            TermsAcceptedAt = Start.UtcDateTime.AddDays(-1),
            CreatedAt = createdAt ?? Start.UtcDateTime.AddDays(-1),
            IsDeleted = isDeleted,
            DeletedAt = isDeleted ? Start.UtcDateTime : null,
            Items = items.Select((item, position) => new AuctionItem
            {
                BottleId = item.BottleId,
                Quantity = item.Quantity,
                Position = position,
            }).ToList(),
        };
        db.Auctions.Add(auction);
        db.SaveChanges();
        return auction;
    }

    public static AuctionBid SeedBid(AppDbContext db, Guid auctionId, Guid bidderId, decimal amount, DateTime? placedAt = null)
    {
        var bid = new AuctionBid
        {
            AuctionId = auctionId,
            BidderId = bidderId,
            Amount = amount,
            PlacedAt = placedAt ?? Start.UtcDateTime.AddHours(-1),
        };
        db.AuctionBids.Add(bid);
        db.SaveChanges();
        return bid;
    }

    public static void SeedWatch(AppDbContext db, Guid auctionId, Guid userId)
    {
        db.AuctionWatches.Add(new AuctionWatch { AuctionId = auctionId, UserId = userId });
        db.SaveChanges();
    }

    public static AuctionDeal SeedDeal(
        AppDbContext db,
        Guid auctionId,
        Guid buyerId,
        decimal price,
        AuctionDealStatus status,
        DateTime? createdAt = null,
        bool cancelledByBuyer = false,
        DateTime? sellerDecisionDueAt = null,
        DateTime? sellerDecidedAt = null,
        DateTime? answerDueAt = null,
        DateTime? completedAt = null,
        DateTime? cancelledAt = null,
        OfferBarChoice barChoice = OfferBarChoice.Added)
    {
        var deal = new AuctionDeal
        {
            AuctionId = auctionId,
            BuyerId = buyerId,
            Price = price,
            Status = status,
            CreatedAt = createdAt ?? Start.UtcDateTime,
            AcceptedAt = status is AuctionDealStatus.AwaitingReceipt or AuctionDealStatus.Completed ? Start.UtcDateTime : null,
            OfferedAt = answerDueAt is null ? null : answerDueAt.Value.AddHours(-48),
            AnswerDueAt = answerDueAt,
            CompletedAt = completedAt,
            CancelledAt = cancelledAt,
            CancelledByBuyer = cancelledByBuyer,
            SellerDecisionDueAt = sellerDecisionDueAt,
            SellerDecidedAt = sellerDecidedAt,
            BarChoice = barChoice,
        };
        db.AuctionDeals.Add(deal);
        db.SaveChanges();
        return deal;
    }

    /// <summary>Whether a fan-out reached exactly these collectors, in any order.</summary>
    public static bool Same(IEnumerable<Guid> ids, params Guid[] expected) =>
        ids.Order().SequenceEqual(expected.Order());
}

/// <summary>
/// Runs an action once, just before the first command whose SQL contains <paramref name="fragment"/>: what another
/// request or instance does between a method's read and its update (or, if the action throws, a failing command).
/// </summary>
internal sealed class BeforeCommandInterceptor(string fragment, Func<DbConnection, Task> action) : DbCommandInterceptor
{
    private bool done;

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        await RunAsync(command);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await RunAsync(command);
        return result;
    }

    private async Task RunAsync(DbCommand command)
    {
        if (done || !command.CommandText.Contains(fragment, StringComparison.Ordinal))
            return;

        done = true;
        await action(command.Connection!);
    }
}

/// <summary>
/// Runs an action once, just before the first transaction starts: another instance that does the same work first, on
/// the same connection, while no transaction is open on it yet.
/// </summary>
internal sealed class BeforeTransactionInterceptor(Func<DbConnection, Task> action) : DbTransactionInterceptor
{
    private bool done;

    public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
        DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default)
    {
        if (!done)
        {
            done = true;
            await action(connection);
        }

        return result;
    }
}

/// <summary>A logger that keeps what was logged, so a test can see that a failure was logged and not thrown.</summary>
internal sealed class ListLogger<T> : ILogger<T>
{
    public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Entries.Add((logLevel, formatter(state, exception), exception));
}

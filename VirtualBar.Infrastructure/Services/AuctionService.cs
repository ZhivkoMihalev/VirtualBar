using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Auctions;
using VirtualBar.Application.Interfaces;
using VirtualBar.Application.Options;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Persistence;

namespace VirtualBar.Infrastructure.Services;

/// <summary>
/// Auctions (#215): start, edit, cancel, bid, watch and read. Every guard is in <c>AuctionValidationDecorator</c>; every
/// state change here is a conditional update, so a request that lost a race to another changes nothing and answers
/// <c>409</c>.
/// </summary>
public sealed class AuctionService(
    AppDbContext db,
    ICurrentUser currentUser,
    INotificationService notificationService,
    IOptions<AuctionOptions> auctionOptions,
    IOptions<DealRatingOptions> dealRatingOptions,
    TimeProvider timeProvider) : IAuctionService
{
    public const string NoBottleLeftMessage = "A bottle of the lot is no longer free.";

    public const string AuctionEndedMessage = "This auction has ended.";

    public const string HasBidsMessage = "This auction already has a bid.";

    private AuctionOptions Options => auctionOptions.Value;

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<Result<AuctionDetailDto>> StartAsync(StartAuctionRequest request, CancellationToken cancellationToken)
    {
        var now = Now;
        var title = await TitleAsync(request.Title, request.Items[0].BottleId, cancellationToken);

        var auction = new Auction
        {
            SellerId = currentUser.UserId,
            Title = title,
            Description = Trimmed(request.Description),
            Currency = SupportedCurrencies.ToCode(request.Currency),
            StartingPrice = request.StartingPrice,
            MinIncrement = request.MinIncrement,
            ReservePrice = request.ReservePrice,
            StartsAt = now,
            EndsAt = now.AddDays(request.DurationDays ?? Options.DefaultDurationDays),
            Status = AuctionStatus.Active,
            TermsAcceptedAt = now,
            CreatedAt = now,
            UpdatedAt = now,
            Items = request.Items
                .Select((item, position) => new AuctionItem { BottleId = item.BottleId, Quantity = item.Quantity, Position = position })
                .ToList(),
        };

        // The reservations and the auction stand or fall together; leaving early rolls them back.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // In bottle order, so two starts sharing bottles lock their rows in the same order and never deadlock.
        foreach (var item in request.Items.OrderBy(i => i.BottleId))
        {
            if (!await BottleReservations.ReserveAsync(db, item.BottleId, item.Quantity, now, cancellationToken))
                return Result<AuctionDetailDto>.Conflict(NoBottleLeftMessage, AuctionErrorReasons.NoBottleLeft);
        }

        db.Auctions.Add(auction);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var followerIds = await db.UserFollows
            .Where(f => f.FollowedId == currentUser.UserId)
            .Select(f => f.FollowerId)
            .ToListAsync(cancellationToken);

        await notificationService.CreateBulkAsync(followerIds, NotificationType.AuctionStarted, auction.Id, auction.Title, cancellationToken);

        // One notice per collector whose wish any bottle of the lot fulfils, by the rule a listing uses.
        var bottleIds = request.Items.Select(i => i.BottleId).ToList();
        var kinds = await db.Bottles
            .Where(b => bottleIds.Contains(b.Id))
            .Select(b => new { b.Category, b.DistilleryId, b.ProductId })
            .Distinct()
            .ToListAsync(cancellationToken);

        var wishing = new HashSet<Guid>();
        foreach (var kind in kinds)
            wishing.UnionWith(await WishListMatching.CollectorsWishingForAsync(
                db, currentUser.UserId, kind.Category, kind.DistilleryId, kind.ProductId, cancellationToken));

        await notificationService.CreateBulkAsync(wishing, NotificationType.AuctionWishListMatch, auction.Id, auction.Title, cancellationToken);

        return await DetailAsync(auction.Id, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> EditAsync(Guid auctionId, EditAuctionRequest request, CancellationToken cancellationToken)
    {
        var now = Now;
        var firstBottleId = await db.AuctionItems
            .Where(i => i.AuctionId == auctionId)
            .OrderBy(i => i.Position)
            .Select(i => i.BottleId)
            .FirstAsync(cancellationToken);

        var title = await TitleAsync(request.Title, firstBottleId, cancellationToken);
        var description = Trimmed(request.Description);

        // Only while it runs without a bid: a bid placed in between wins, and this edit changes nothing.
        var edited = await RunningWithoutBids(auctionId, now)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(a => a.Title, title)
                .SetProperty(a => a.Description, description)
                .SetProperty(a => a.StartingPrice, request.StartingPrice)
                .SetProperty(a => a.MinIncrement, request.MinIncrement)
                .SetProperty(a => a.ReservePrice, request.ReservePrice)
                .SetProperty(a => a.UpdatedAt, now), cancellationToken);

        if (edited == 0)
            return await RunningWithoutBidsConflictAsync(auctionId, now, cancellationToken);

        return await DetailAsync(auctionId, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> CancelAsync(Guid auctionId, CancellationToken cancellationToken)
    {
        var now = Now;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var cancelled = await RunningWithoutBids(auctionId, now)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(a => a.Status, AuctionStatus.Cancelled)
                .SetProperty(a => a.CancelledAt, now)
                .SetProperty(a => a.UpdatedAt, now), cancellationToken);

        if (cancelled == 0)
            return await RunningWithoutBidsConflictAsync(auctionId, now, cancellationToken);

        await FreeBottlesAsync(db, auctionId, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await DetailAsync(auctionId, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> AdminCancelAsync(Guid auctionId, CancellationToken cancellationToken)
    {
        var now = Now;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Bids or not, as long as the job has not closed it.
        var cancelled = await db.Auctions
            .Where(a => a.Id == auctionId && !a.IsDeleted && a.Status == AuctionStatus.Active)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(a => a.Status, AuctionStatus.Cancelled)
                .SetProperty(a => a.CancelledAt, now)
                .SetProperty(a => a.CancelledByAdmin, true)
                .SetProperty(a => a.UpdatedAt, now), cancellationToken);

        if (cancelled == 0)
            return Result<AuctionDetailDto>.Conflict(AuctionEndedMessage, AuctionErrorReasons.AuctionEnded);

        await FreeBottlesAsync(db, auctionId, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var auction = await db.Auctions
            .Where(a => a.Id == auctionId)
            .Select(a => new { a.SellerId, a.Title })
            .FirstAsync(cancellationToken);

        var told = await BiddersAndWatchersAsync(db, auctionId, cancellationToken);
        told.Add(auction.SellerId);

        await notificationService.CreateBulkAsync(told.Distinct(), NotificationType.AuctionCancelled, auctionId, auction.Title, cancellationToken);

        return await DetailAsync(auctionId, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> PlaceBidAsync(Guid auctionId, PlaceBidRequest request, CancellationToken cancellationToken)
    {
        var now = Now;
        var endsNoSoonerThan = now + Options.ExtendWindow;
        var amount = request.Amount;
        var bidderId = currentUser.UserId;

        // An auction without an increment of its own takes a percentage of its current price, rounded up: a price this
        // amount clears is at most this bound, so the update below compares the row's own price with it.
        var highestCleared = AuctionPricing.HighestPriceClearedAutomatically(amount, Options.DefaultIncrementPercent);

        // The bid and its history row stand or fall together; leaving early rolls them back.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // One conditional update decides the bid against the price the row holds when it runs, not the one the page or
        // the decorator saw. It locks the row, so a parallel bid waits for this one and is then decided against the new
        // price: two bids can never pass the same minimum, and a higher bid that still clears it is never refused.
        var placed = await db.Auctions
            .Where(a => a.Id == auctionId && !a.IsDeleted && a.Status == AuctionStatus.Active && a.EndsAt > now
                && ((a.CurrentPrice == null && amount >= a.StartingPrice)
                    || (a.CurrentPrice != null && a.MinIncrement != null && amount >= a.CurrentPrice + a.MinIncrement)
                    || (a.CurrentPrice != null && a.MinIncrement == null && a.CurrentPrice <= highestCleared)))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(a => a.CurrentPrice, amount)
                .SetProperty(a => a.LeadingBidderId, bidderId)
                .SetProperty(a => a.BidsCount, a => a.BidsCount + 1)
                .SetProperty(a => a.EndsAt, a => a.EndsAt < endsNoSoonerThan ? endsNoSoonerThan : a.EndsAt)
                .SetProperty(a => a.UpdatedAt, now), cancellationToken);

        if (placed == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return await BidRefusedAsync(auctionId, now, cancellationToken);
        }

        // Still under the row's lock, so the highest bid so far is exactly the leader this bid replaced: every accepted
        // bid is higher than the one before it.
        var previousLeaderId = await db.AuctionBids
            .Where(b => b.AuctionId == auctionId && !b.IsDeleted
                && !db.AuctionBids.Any(o => o.AuctionId == auctionId && !o.IsDeleted && o.Amount > b.Amount))
            .Select(b => (Guid?)b.BidderId)
            .FirstOrDefaultAsync(cancellationToken);

        db.AuctionBids.Add(new AuctionBid
        {
            AuctionId = auctionId,
            BidderId = bidderId,
            Amount = amount,
            PlacedAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        });

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var auction = await db.Auctions
            .Where(a => a.Id == auctionId)
            .Select(a => new { a.SellerId, a.Title })
            .FirstAsync(cancellationToken);

        if (previousLeaderId is not Guid previousLeader)
            await notificationService.CreateAsync(auction.SellerId, NotificationType.AuctionFirstBid, auctionId, auction.Title, cancellationToken);
        else if (previousLeader != bidderId)
            await notificationService.CreateAsync(previousLeader, NotificationType.AuctionOutbid, auctionId, auction.Title, cancellationToken);

        return await DetailAsync(auctionId, cancellationToken);
    }

    public async Task<Result<bool>> WatchAsync(Guid auctionId, CancellationToken cancellationToken)
    {
        var watching = await db.AuctionWatches
            .AnyAsync(w => w.AuctionId == auctionId && w.UserId == currentUser.UserId, cancellationToken);

        if (watching)
            return Result<bool>.Ok(true);

        db.AuctionWatches.Add(new AuctionWatch { AuctionId = auctionId, UserId = currentUser.UserId, CreatedAt = Now });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // A second request of the same collector saved the row first: they watch it either way.
            db.ChangeTracker.Clear();
        }

        return Result<bool>.Ok(true);
    }

    public async Task<Result<bool>> UnwatchAsync(Guid auctionId, CancellationToken cancellationToken)
    {
        var watch = await db.AuctionWatches
            .FirstOrDefaultAsync(w => w.AuctionId == auctionId && w.UserId == currentUser.UserId, cancellationToken);

        if (watch is not null)
        {
            db.AuctionWatches.Remove(watch);
            await db.SaveChangesAsync(cancellationToken);
        }

        return Result<bool>.Ok(true);
    }

    public Task<Result<AuctionDetailDto>> GetAsync(Guid auctionId, CancellationToken cancellationToken) =>
        DetailAsync(auctionId, cancellationToken);

    public async Task<Result<PagedResult<AuctionCardDto>>> ListActiveAsync(AuctionListQuery query, CancellationToken cancellationToken)
    {
        var viewer = Viewer();
        var auctions = db.Auctions
            .AsNoTracking()
            .Where(a => !a.IsDeleted && a.Status == AuctionStatus.Active && a.EndsAt > viewer.Now);

        if (query.Category is SpiritCategory category)
            auctions = auctions.Where(a => a.Items.Any(i => i.Bottle.Category == category));

        var cards = await AuctionQueries.CardsAsync(
            db,
            auctions
                .OrderBy(a => a.EndsAt)
                .ThenBy(a => a.Id)
                .Skip((query.Page - 1) * query.PageSize)
                .Take(query.PageSize + 1),
            viewer,
            withDeals: false,
            cancellationToken);

        return Result<PagedResult<AuctionCardDto>>.Ok(new PagedResult<AuctionCardDto>
        {
            Items = cards.Take(query.PageSize).ToList(),
            HasMore = cards.Count > query.PageSize,
        });
    }

    public async Task<Result<List<AuctionCardDto>>> ListSellingAsync(CancellationToken cancellationToken)
    {
        var cards = await AuctionQueries.CardsAsync(
            db,
            db.Auctions
                .AsNoTracking()
                .Where(a => !a.IsDeleted && a.SellerId == currentUser.UserId)
                .OrderByDescending(a => a.CreatedAt)
                .ThenBy(a => a.Id),
            Viewer(),
            withDeals: true,
            cancellationToken);

        return Result<List<AuctionCardDto>>.Ok(cards);
    }

    public async Task<Result<List<AuctionCardDto>>> ListBiddingAsync(CancellationToken cancellationToken)
    {
        var me = currentUser.UserId;
        var cards = await AuctionQueries.CardsAsync(
            db,
            db.Auctions
                .AsNoTracking()
                .Where(a => !a.IsDeleted
                    && (a.Bids.Any(b => b.BidderId == me && !b.IsDeleted)
                        || db.AuctionWatches.Any(w => w.AuctionId == a.Id && w.UserId == me)))
                .OrderBy(a => a.EndsAt)
                .ThenBy(a => a.Id),
            Viewer(),
            withDeals: true,
            cancellationToken);

        // The running ones first, the soonest to end on top; then the ended ones, the latest first.
        var ordered = cards
            .Where(c => c.Status == AuctionStatus.Active)
            .Concat(cards.Where(c => c.Status != AuctionStatus.Active).OrderByDescending(c => c.EndsAt))
            .ToList();

        return Result<List<AuctionCardDto>>.Ok(ordered);
    }

    /// <summary>
    /// Frees the reserved bottles of every item of the lot, in bottle order. In the caller's transaction, after its own
    /// conditional update decided that the bottles go back, so they are freed once.
    /// </summary>
    internal static async Task FreeBottlesAsync(AppDbContext db, Guid auctionId, DateTime now, CancellationToken cancellationToken)
    {
        var items = await db.AuctionItems
            .Where(i => i.AuctionId == auctionId)
            .OrderBy(i => i.BottleId)
            .Select(i => new { i.BottleId, i.Quantity })
            .ToListAsync(cancellationToken);

        foreach (var item in items)
            await BottleReservations.ReleaseAsync(db, item.BottleId, item.Quantity, now, cancellationToken);
    }

    /// <summary>The distinct bidders and watchers of an auction.</summary>
    internal static async Task<List<Guid>> BiddersAndWatchersAsync(AppDbContext db, Guid auctionId, CancellationToken cancellationToken)
    {
        var bidders = await db.AuctionBids
            .Where(b => b.AuctionId == auctionId && !b.IsDeleted)
            .Select(b => b.BidderId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var watchers = await db.AuctionWatches
            .Where(w => w.AuctionId == auctionId)
            .Select(w => w.UserId)
            .ToListAsync(cancellationToken);

        return bidders.Union(watchers).ToList();
    }

    private IQueryable<Auction> RunningWithoutBids(Guid auctionId, DateTime now) =>
        db.Auctions.Where(a => a.Id == auctionId && !a.IsDeleted && a.Status == AuctionStatus.Active
            && a.EndsAt > now && a.BidsCount == 0);

    /// <summary>Why an edit or a cancel changed nothing: a bid came first, or the auction is no longer running.</summary>
    private async Task<Result<AuctionDetailDto>> RunningWithoutBidsConflictAsync(Guid auctionId, DateTime now, CancellationToken cancellationToken)
    {
        var running = await db.Auctions
            .AnyAsync(a => a.Id == auctionId && a.Status == AuctionStatus.Active && a.EndsAt > now, cancellationToken);

        return running
            ? Result<AuctionDetailDto>.Conflict(HasBidsMessage, AuctionErrorReasons.HasBids)
            : Result<AuctionDetailDto>.Conflict(AuctionEndedMessage, AuctionErrorReasons.AuctionEnded);
    }

    /// <summary>Why the database refused a bid: the auction ended, or another bid raised the minimum above it.</summary>
    private async Task<Result<AuctionDetailDto>> BidRefusedAsync(Guid auctionId, DateTime now, CancellationToken cancellationToken)
    {
        var auction = await db.Auctions
            .Where(a => a.Id == auctionId)
            .Select(a => new { a.Status, a.EndsAt, a.StartingPrice, a.CurrentPrice, a.MinIncrement })
            .FirstAsync(cancellationToken);

        if (auction.Status != AuctionStatus.Active || auction.EndsAt <= now)
            return Result<AuctionDetailDto>.Conflict(AuctionEndedMessage, AuctionErrorReasons.AuctionEnded);

        var minimum = AuctionPricing.NextMinimumBid(auction.StartingPrice, auction.CurrentPrice, auction.MinIncrement, Options.DefaultIncrementPercent);
        return Result<AuctionDetailDto>.Conflict($"Another bid came first: bid at least {minimum:0.##}.", AuctionErrorReasons.BidTooLow);
    }

    /// <summary>
    /// The title given, or without one its first bottle's name, with the brand when the bottle comes from the catalog
    /// (#259): the decorator lets a lot go without a title only when it holds one entry.
    /// </summary>
    private async Task<string> TitleAsync(string? title, Guid firstBottleId, CancellationToken cancellationToken)
    {
        var trimmed = Trimmed(title);
        if (trimmed is not null)
            return trimmed;

        var bottle = await db.Bottles
            .Where(b => b.Id == firstBottleId)
            .Select(b => new { b.Name, b.ProductId })
            .FirstAsync(cancellationToken);
        var name = await BottleNotificationName.OfAsync(db, bottle.Name.Trim(), bottle.ProductId, cancellationToken);

        // A bottle's name has no limit of its own, and the title has.
        return name.Length > AuctionLimits.MaxTitleLength ? name[..AuctionLimits.MaxTitleLength] : name;
    }

    private async Task<Result<AuctionDetailDto>> DetailAsync(Guid auctionId, CancellationToken cancellationToken) =>
        Result<AuctionDetailDto>.Ok((await AuctionQueries.DetailAsync(db, auctionId, Viewer(), cancellationToken))!);

    private AuctionQueries.Viewer Viewer() =>
        AuctionQueries.Viewer.Of(currentUser, Options, dealRatingOptions.Value, Now);

    private static string? Trimmed(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

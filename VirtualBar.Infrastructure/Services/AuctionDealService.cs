using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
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
/// The sale of an auction's lot (#215), from the closed auction to the bottles in the buyer's bar. Every guard is in
/// <c>AuctionDealValidationDecorator</c>; every step here is a conditional update, so a request that lost a race changes
/// nothing, sends nothing and answers <c>409</c>.
/// </summary>
public sealed class AuctionDealService(
    AppDbContext db,
    ICurrentUser currentUser,
    INotificationService notificationService,
    IBadgeService badgeService,
    IWebHostEnvironment env,
    ILogger<AuctionDealService> logger,
    IOptions<AuctionOptions> auctionOptions,
    IOptions<DealRatingOptions> dealRatingOptions,
    TimeProvider timeProvider) : IAuctionDealService
{
    public const string NotAwaitingReceiptMessage = "Only a deal awaiting receipt can be confirmed or cancelled.";

    public const string NotAwaitingBarChoiceMessage = "This lot is not waiting to be added to your bar.";

    public const string NoDecisionPendingMessage = "This lot does not wait for your decision.";

    public const string NoNextBidderMessage = "No other bidder is left.";

    public const string NotOfferedMessage = "This lot is no longer offered to you.";

    public const string LotGoneMessage = "A bottle of the lot is no longer in the seller's bar.";

    public const string BoughtGoneMessage = "The bought bottles are no longer there.";

    private sealed record DealFacts(Guid AuctionId, Guid BuyerId, Guid SellerId, string Title);

    private AuctionOptions Options => auctionOptions.Value;

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<Result<AuctionDetailDto>> ConfirmReceiptAsync(Guid dealId, CancellationToken cancellationToken)
    {
        var now = Now;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var claimed = await db.AuctionDeals
            .Where(d => d.Id == dealId && !d.IsDeleted && d.Status == AuctionDealStatus.AwaitingReceipt)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(d => d.Status, AuctionDealStatus.Completed)
                .SetProperty(d => d.CompletedAt, now)
                .SetProperty(d => d.BarChoice, OfferBarChoice.Pending)
                .SetProperty(d => d.UpdatedAt, now), cancellationToken);

        if (claimed == 0)
            return Result<AuctionDetailDto>.Conflict(NotAwaitingReceiptMessage);

        var deal = await DealAsync(dealId, cancellationToken);

        // In bottle order, so two deals sharing an entry lock its row in the same order and never deadlock.
        var items = await db.AuctionItems
            .Where(i => i.AuctionId == deal.AuctionId)
            .OrderBy(i => i.BottleId)
            .Select(i => new { i.BottleId, i.Quantity, i.Position })
            .ToListAsync(cancellationToken);

        var moved = new List<(Bottle Sold, Bottle Bought)>();

        foreach (var item in items)
        {
            // Each entry of the lot leaves the seller's bar, the entry itself with its last bottle; the buyer's copy is
            // made now, as it was sold, and waits hidden until the buyer adds the lot (#218).
            var pair = await BottleTransfer.MoveReservedAsync(
                db, item.BottleId, item.Quantity, deal.BuyerId,
                b =>
                {
                    b.AcquiredFromAuctionDealId = dealId;
                    b.IsDeleted = true;
                    b.DeletedAt = now;

                    // The lot's order, which the add follows: the first entry is the one the followers hear about.
                    b.CreatedAt = now.AddTicks(item.Position);
                },
                now, cancellationToken);

            if (pair is not { } movedPair)
                return Result<AuctionDetailDto>.Conflict(LotGoneMessage);

            moved.Add(movedPair);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        foreach (var (sold, bought) in moved)
            await BottleTransfer.CopyPrimaryImageAsync(db, env, logger, sold, bought.Id, cancellationToken);

        await notificationService.CreateAsync(deal.SellerId, NotificationType.AuctionSaleCompleted, deal.AuctionId, deal.Title, cancellationToken);

        // The buyer is the one acting here, so the question reaches them through the one method without a self-skip.
        await notificationService.CreateSystemAsync(deal.BuyerId, NotificationType.AuctionAddToBarOffered, deal.AuctionId, deal.Title, cancellationToken);

        // A completed deal is a sale and a purchase, as an offer's is; for the seller it is also a sold auction.
        await badgeService.EvaluateAsync(deal.SellerId, BadgeTrigger.OfferAccepted, cancellationToken);
        await badgeService.EvaluateAsync(deal.BuyerId, BadgeTrigger.OfferAccepted, cancellationToken);
        await badgeService.EvaluateAsync(deal.SellerId, BadgeTrigger.AuctionSold, cancellationToken);

        return await DetailAsync(deal.AuctionId, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> CancelAsync(Guid dealId, CancellationToken cancellationToken)
    {
        var now = Now;
        var deal = await DealAsync(dealId, cancellationToken);
        var byBuyer = deal.BuyerId == currentUser.UserId;

        // A buyer backing out leaves the bottles reserved: the seller may offer the lot to the next bidder.
        DateTime? decisionDueAt = byBuyer ? now + Options.Decision : null;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var cancelled = await db.AuctionDeals
            .Where(d => d.Id == dealId && !d.IsDeleted && d.Status == AuctionDealStatus.AwaitingReceipt)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(d => d.Status, AuctionDealStatus.Cancelled)
                .SetProperty(d => d.CancelledAt, now)
                .SetProperty(d => d.CancelledByBuyer, byBuyer)
                .SetProperty(d => d.SellerDecisionDueAt, decisionDueAt)
                .SetProperty(d => d.UpdatedAt, now), cancellationToken);

        if (cancelled == 0)
            return Result<AuctionDetailDto>.Conflict(NotAwaitingReceiptMessage);

        // The seller's cancel ends the lot: the bottles stay with them, off sale.
        if (!byBuyer)
            await AuctionService.FreeBottlesAsync(db, deal.AuctionId, now, cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        if (byBuyer)
            await notificationService.CreateAsync(deal.SellerId, NotificationType.AuctionBuyerBackedOut, deal.AuctionId, deal.Title, cancellationToken);
        else
            await notificationService.CreateAsync(deal.BuyerId, NotificationType.AuctionDealCancelled, deal.AuctionId, deal.Title, cancellationToken);

        return await DetailAsync(deal.AuctionId, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> OfferNextAsync(Guid auctionId, CancellationToken cancellationToken)
    {
        var now = Now;

        // Read before the transaction, which then holds only the deal rows it changes.
        var bids = await AuctionQueries.BidsAsync(db, auctionId, cancellationToken);
        var buyersWithADeal = await db.AuctionDeals
            .Where(d => d.AuctionId == auctionId && !d.IsDeleted)
            .Select(d => d.BuyerId)
            .ToListAsync(cancellationToken);

        // Another offer to the last bidder may have come between the decorator's check and this read.
        if (AuctionQueries.NextBidder(bids, buyersWithADeal) is not { } next)
            return Result<AuctionDetailDto>.Conflict(NoNextBidderMessage);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The decision is made once: a second offer, a release or the job's expiry at the same moment finds it made.
        if (!await DecideAsync(auctionId, now, cancellationToken))
            return Result<AuctionDetailDto>.Conflict(NoDecisionPendingMessage);

        db.AuctionDeals.Add(new AuctionDeal
        {
            AuctionId = auctionId,
            BuyerId = next.BidderId,
            Price = next.Price,
            Status = AuctionDealStatus.Offered,
            OfferedAt = now,
            AnswerDueAt = now + Options.Decision,
            CreatedAt = now,
            UpdatedAt = now,
        });

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var title = await TitleAsync(auctionId, cancellationToken);
        await notificationService.CreateAsync(next.BidderId, NotificationType.AuctionLotOffered, auctionId, title, cancellationToken);

        return await DetailAsync(auctionId, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> ReleaseAsync(Guid auctionId, CancellationToken cancellationToken)
    {
        var now = Now;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        if (!await DecideAsync(auctionId, now, cancellationToken))
            return Result<AuctionDetailDto>.Conflict(NoDecisionPendingMessage);

        await AuctionService.FreeBottlesAsync(db, auctionId, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await DetailAsync(auctionId, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> AcceptOfferAsync(Guid dealId, CancellationToken cancellationToken)
    {
        var now = Now;

        // Only while the offer is open: one the job is expiring at the same moment has one outcome.
        var accepted = await db.AuctionDeals
            .Where(d => d.Id == dealId && !d.IsDeleted && d.Status == AuctionDealStatus.Offered && d.AnswerDueAt > now)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(d => d.Status, AuctionDealStatus.AwaitingReceipt)
                .SetProperty(d => d.AcceptedAt, now)
                .SetProperty(d => d.UpdatedAt, now), cancellationToken);

        if (accepted == 0)
            return Result<AuctionDetailDto>.Conflict(NotOfferedMessage);

        return await AnsweredAsync(dealId, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> DeclineOfferAsync(Guid dealId, CancellationToken cancellationToken)
    {
        var now = Now;
        DateTime? decisionDueAt = now + Options.Decision;

        var declined = await db.AuctionDeals
            .Where(d => d.Id == dealId && !d.IsDeleted && d.Status == AuctionDealStatus.Offered)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(d => d.Status, AuctionDealStatus.Declined)
                .SetProperty(d => d.SellerDecisionDueAt, decisionDueAt)
                .SetProperty(d => d.UpdatedAt, now), cancellationToken);

        if (declined == 0)
            return Result<AuctionDetailDto>.Conflict(NotOfferedMessage);

        return await AnsweredAsync(dealId, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> AddToBarAsync(Guid dealId, CancellationToken cancellationToken)
    {
        var now = Now;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var claimed = await db.AuctionDeals
            .Where(d => d.Id == dealId && !d.IsDeleted && d.Status == AuctionDealStatus.Completed
                && (d.BarChoice == OfferBarChoice.Pending || d.BarChoice == OfferBarChoice.Skipped))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(d => d.BarChoice, OfferBarChoice.Added)
                .SetProperty(d => d.UpdatedAt, now), cancellationToken);

        if (claimed == 0)
            return Result<AuctionDetailDto>.Conflict(NotAwaitingBarChoiceMessage);

        // In the lot's order, which the confirm kept in the copies' CreatedAt.
        var copyIds = await db.Bottles
            .Where(b => b.AcquiredFromAuctionDealId == dealId && b.IsDeleted)
            .OrderBy(b => b.CreatedAt)
            .ThenBy(b => b.Id)
            .Select(b => b.Id)
            .ToListAsync(cancellationToken);

        if (copyIds.Count == 0)
            return Result<AuctionDetailDto>.Conflict(BoughtGoneMessage);

        Guid? firstEntryId = null;

        foreach (var copyId in copyIds)
        {
            // Each copy joins the buyer's entry of the same bottle or is restored (#220). The claim above lets one add
            // of the deal through, so every copy read here is still hidden and each call puts one into the bar.
            var entryId = await BottleTransfer.AddToBuyersBarAsync(db, b => b.Id == copyId, now, cancellationToken);
            firstEntryId ??= entryId;
        }

        await transaction.CommitAsync(cancellationToken);

        var deal = await DealAsync(dealId, cancellationToken);

        // Once per lot, about the entry its first bottle went into.
        var entry = await db.Bottles
            .AsNoTracking()
            .FirstAsync(b => b.Id == firstEntryId, cancellationToken);

        var followerIds = await db.UserFollows
            .Where(f => f.FollowedId == deal.BuyerId)
            .Select(f => f.FollowerId)
            .ToListAsync(cancellationToken);

        var notificationName = await BottleNotificationName.OfAsync(db, entry, cancellationToken);
        await notificationService.CreateBulkAsync(followerIds, NotificationType.NewBottleFromFollowing, entry.Id, notificationName, cancellationToken);

        await badgeService.EvaluateAsync(deal.BuyerId, BadgeTrigger.BottleAdded, cancellationToken);

        return await DetailAsync(deal.AuctionId, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> SkipAddToBarAsync(Guid dealId, CancellationToken cancellationToken)
    {
        var now = Now;

        var claimed = await db.AuctionDeals
            .Where(d => d.Id == dealId && !d.IsDeleted && d.Status == AuctionDealStatus.Completed
                && d.BarChoice == OfferBarChoice.Pending)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(d => d.BarChoice, OfferBarChoice.Skipped)
                .SetProperty(d => d.UpdatedAt, now), cancellationToken);

        if (claimed == 0)
            return Result<AuctionDetailDto>.Conflict(NotAwaitingBarChoiceMessage);

        var deal = await DealAsync(dealId, cancellationToken);
        return await DetailAsync(deal.AuctionId, cancellationToken);
    }

    /// <summary>Stamps the seller's decision on the deal that waits for it; false when none waits any more.</summary>
    private async Task<bool> DecideAsync(Guid auctionId, DateTime now, CancellationToken cancellationToken)
    {
        var decided = await db.AuctionDeals
            .Where(d => d.AuctionId == auctionId)
            .Where(AuctionQueries.DealAwaitingSeller)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(d => d.SellerDecidedAt, now)
                .SetProperty(d => d.UpdatedAt, now), cancellationToken);

        return decided == 1;
    }

    /// <summary>Tells the seller that the next bidder answered the lot offered to them.</summary>
    private async Task<Result<AuctionDetailDto>> AnsweredAsync(Guid dealId, CancellationToken cancellationToken)
    {
        var deal = await DealAsync(dealId, cancellationToken);
        await notificationService.CreateAsync(deal.SellerId, NotificationType.AuctionLotOfferAnswered, deal.AuctionId, deal.Title, cancellationToken);

        return await DetailAsync(deal.AuctionId, cancellationToken);
    }

    private Task<DealFacts> DealAsync(Guid dealId, CancellationToken cancellationToken) =>
        db.AuctionDeals
            .Where(d => d.Id == dealId)
            .Select(d => new DealFacts(d.AuctionId, d.BuyerId, d.Auction.SellerId, d.Auction.Title))
            .FirstAsync(cancellationToken);

    private Task<string> TitleAsync(Guid auctionId, CancellationToken cancellationToken) =>
        db.Auctions
            .Where(a => a.Id == auctionId)
            .Select(a => a.Title)
            .FirstAsync(cancellationToken);

    private async Task<Result<AuctionDetailDto>> DetailAsync(Guid auctionId, CancellationToken cancellationToken)
    {
        var viewer = AuctionQueries.Viewer.Of(currentUser, Options, dealRatingOptions.Value, Now);
        return Result<AuctionDetailDto>.Ok((await AuctionQueries.DetailAsync(db, auctionId, viewer, cancellationToken))!);
    }
}

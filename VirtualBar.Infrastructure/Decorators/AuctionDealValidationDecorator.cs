using Microsoft.EntityFrameworkCore;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Auctions;
using VirtualBar.Application.Interfaces;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Services;

namespace VirtualBar.Infrastructure.Decorators;

/// <summary>
/// The guards of <c>AuctionDealService</c> (#215): the deal or auction exists, the caller is its buyer or seller, and
/// it is in the state the step needs. The service decides the step again by a conditional update, so a race that slips
/// past these checks still has one winner.
/// </summary>
public sealed class AuctionDealValidationDecorator(
    IAuctionDealService inner,
    AppDbContext db,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : IAuctionDealService
{
    public const string DealNotFoundMessage = "Deal not found.";

    public const string BuyerOnlyMessage = "Only the buyer can do this.";

    public const string PartiesOnlyMessage = "Only the buyer or the seller can do this.";

    private sealed record DealState(
        Guid BuyerId, Guid SellerId, AuctionDealStatus Status, OfferBarChoice BarChoice, bool AnswerOpen);

    public async Task<Result<AuctionDetailDto>> ConfirmReceiptAsync(Guid dealId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var deal = await DealStateAsync(dealId, cancellationToken);

        if (BuyersDealError(deal) is { } error)
            return error;

        if (deal!.Status != AuctionDealStatus.AwaitingReceipt)
            return Result<AuctionDetailDto>.Conflict(AuctionDealService.NotAwaitingReceiptMessage);

        return await inner.ConfirmReceiptAsync(dealId, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> CancelAsync(Guid dealId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var deal = await DealStateAsync(dealId, cancellationToken);

        if (deal is null)
            return Result<AuctionDetailDto>.NotFound(DealNotFoundMessage);

        if (deal.BuyerId != currentUser.UserId && deal.SellerId != currentUser.UserId)
            return Result<AuctionDetailDto>.Forbidden(PartiesOnlyMessage);

        if (deal.Status != AuctionDealStatus.AwaitingReceipt)
            return Result<AuctionDetailDto>.Conflict(AuctionDealService.NotAwaitingReceiptMessage);

        return await inner.CancelAsync(dealId, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> OfferNextAsync(Guid auctionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (await SellersDecisionErrorAsync(auctionId, cancellationToken) is { } error)
            return error;

        var bids = await AuctionQueries.BidsAsync(db, auctionId, cancellationToken);
        var buyersWithADeal = await db.AuctionDeals
            .Where(d => d.AuctionId == auctionId && !d.IsDeleted)
            .Select(d => d.BuyerId)
            .ToListAsync(cancellationToken);

        if (AuctionQueries.NextBidder(bids, buyersWithADeal) is null)
            return Result<AuctionDetailDto>.Conflict(AuctionDealService.NoNextBidderMessage);

        return await inner.OfferNextAsync(auctionId, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> ReleaseAsync(Guid auctionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (await SellersDecisionErrorAsync(auctionId, cancellationToken) is { } error)
            return error;

        return await inner.ReleaseAsync(auctionId, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> AcceptOfferAsync(Guid dealId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var deal = await DealStateAsync(dealId, cancellationToken);

        if (BuyersDealError(deal) is { } error)
            return error;

        if (!deal!.AnswerOpen)
            return Result<AuctionDetailDto>.Conflict(AuctionDealService.NotOfferedMessage);

        return await inner.AcceptOfferAsync(dealId, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> DeclineOfferAsync(Guid dealId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var deal = await DealStateAsync(dealId, cancellationToken);

        if (BuyersDealError(deal) is { } error)
            return error;

        if (deal!.Status != AuctionDealStatus.Offered)
            return Result<AuctionDetailDto>.Conflict(AuctionDealService.NotOfferedMessage);

        return await inner.DeclineOfferAsync(dealId, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> AddToBarAsync(Guid dealId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var deal = await DealStateAsync(dealId, cancellationToken);

        if (BuyersDealError(deal) is { } error)
            return error;

        if (deal!.Status != AuctionDealStatus.Completed || deal.BarChoice is not (OfferBarChoice.Pending or OfferBarChoice.Skipped))
            return Result<AuctionDetailDto>.Conflict(AuctionDealService.NotAwaitingBarChoiceMessage);

        return await inner.AddToBarAsync(dealId, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> SkipAddToBarAsync(Guid dealId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var deal = await DealStateAsync(dealId, cancellationToken);

        if (BuyersDealError(deal) is { } error)
            return error;

        if (deal!.Status != AuctionDealStatus.Completed || deal.BarChoice != OfferBarChoice.Pending)
            return Result<AuctionDetailDto>.Conflict(AuctionDealService.NotAwaitingBarChoiceMessage);

        return await inner.SkipAddToBarAsync(dealId, cancellationToken);
    }

    /// <summary>A deal that is missing, or is someone else's purchase.</summary>
    private Result<AuctionDetailDto>? BuyersDealError(DealState? deal)
    {
        if (deal is null)
            return Result<AuctionDetailDto>.NotFound(DealNotFoundMessage);

        if (deal.BuyerId != currentUser.UserId)
            return Result<AuctionDetailDto>.Forbidden(BuyerOnlyMessage);

        return null;
    }

    /// <summary>An auction that is missing, someone else's, or has no deal waiting for its seller's decision.</summary>
    private async Task<Result<AuctionDetailDto>?> SellersDecisionErrorAsync(Guid auctionId, CancellationToken cancellationToken)
    {
        var sellerId = await db.Auctions
            .Where(a => a.Id == auctionId && !a.IsDeleted)
            .Select(a => (Guid?)a.SellerId)
            .FirstOrDefaultAsync(cancellationToken);

        if (sellerId is not Guid seller)
            return Result<AuctionDetailDto>.NotFound(AuctionValidationDecorator.NotFoundMessage);

        if (seller != currentUser.UserId)
            return Result<AuctionDetailDto>.Forbidden(AuctionValidationDecorator.SellerOnlyMessage);

        var pending = await db.AuctionDeals
            .Where(d => d.AuctionId == auctionId)
            .AnyAsync(AuctionQueries.DealAwaitingSeller, cancellationToken);

        if (!pending)
            return Result<AuctionDetailDto>.Conflict(AuctionDealService.NoDecisionPendingMessage);

        return null;
    }

    private Task<DealState?> DealStateAsync(Guid dealId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;

        return db.AuctionDeals
            .Where(d => d.Id == dealId && !d.IsDeleted)
            .Select(d => new DealState(
                d.BuyerId,
                d.Auction.SellerId,
                d.Status,
                d.BarChoice,
                d.Status == AuctionDealStatus.Offered && d.AnswerDueAt > now))
            .FirstOrDefaultAsync(cancellationToken)!;
    }
}

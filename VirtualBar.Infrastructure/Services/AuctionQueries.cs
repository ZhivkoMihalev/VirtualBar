using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Auctions;
using VirtualBar.Application.DTOs.Ratings;
using VirtualBar.Application.Interfaces;
using VirtualBar.Application.Options;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Persistence;

namespace VirtualBar.Infrastructure.Services;

/// <summary>
/// Reads auctions (#215) for <c>AuctionService</c>, <c>AuctionDealService</c> and the product page, so every page and
/// list shows an auction the same way. Every read projects in SQL; what EF Core cannot translate on SQLite (ordering by a
/// <c>decimal</c>) is done in memory, on the few rows of one auction.
/// </summary>
internal static class AuctionQueries
{
    /// <summary>Who reads an auction: a visitor (no id), a collector, or the seller; and the settings the page depends on.</summary>
    internal sealed record Viewer(Guid? UserId, int IncrementPercent, TimeSpan RatingWindow, DateTime Now)
    {
        /// <summary>The current user as the viewer, a visitor when nobody is logged in.</summary>
        public static Viewer Of(ICurrentUser currentUser, AuctionOptions auctionOptions, DealRatingOptions dealRatingOptions, DateTime now) => new(
            currentUser.IsAuthenticated ? currentUser.UserId : null,
            auctionOptions.DefaultIncrementPercent,
            dealRatingOptions.RatingWindow,
            now);
    }

    /// <summary>A bid as the reads need it.</summary>
    internal sealed record BidRow(Guid BidderId, string BidderDisplayName, decimal Amount, DateTime PlacedAt);

    /// <summary>The bidder the seller may offer the lot to next, and their highest bid.</summary>
    internal sealed record NextBidderRow(Guid BidderId, string DisplayName, int Number, decimal Price);

    /// <summary>
    /// The deal that waits for its seller's decision: its buyer backed out, or a next bidder said no or let the offer
    /// pass, and the seller has not decided since. An auction has at most one: every decision, the seller's or the
    /// job's, stamps <c>SellerDecidedAt</c> before a new deal is made, so it is always the auction's latest deal.
    /// </summary>
    internal static readonly Expression<Func<AuctionDeal, bool>> DealAwaitingSeller = d =>
        !d.IsDeleted && d.SellerDecidedAt == null
        && ((d.Status == AuctionDealStatus.Cancelled && d.CancelledByBuyer)
            || d.Status == AuctionDealStatus.Declined
            || d.Status == AuctionDealStatus.Expired);

    private sealed class CardRow
    {
        public Guid Id { get; init; }

        public Guid SellerId { get; init; }

        public string Title { get; init; } = "";

        public string? CoverImageUrl { get; init; }

        public int BottlesCount { get; init; }

        public string Currency { get; init; } = "";

        public decimal StartingPrice { get; init; }

        public decimal? CurrentPrice { get; init; }

        public int BidsCount { get; init; }

        public DateTime EndsAt { get; init; }

        public AuctionStatus Status { get; init; }

        public DateTime CreatedAt { get; init; }
    }

    private sealed class DealRow
    {
        public Guid Id { get; init; }

        public Guid AuctionId { get; init; }

        public Guid BuyerId { get; init; }

        public string BuyerDisplayName { get; init; } = "";

        public decimal Price { get; init; }

        public AuctionDealStatus Status { get; init; }

        public OfferBarChoice BarChoice { get; init; }

        public DateTime? OfferedAt { get; init; }

        public DateTime? AnswerDueAt { get; init; }

        public DateTime? AcceptedAt { get; init; }

        public DateTime? CompletedAt { get; init; }

        public DateTime? CancelledAt { get; init; }

        public bool CancelledByBuyer { get; init; }

        public DateTime? SellerDecisionDueAt { get; init; }

        public DateTime? SellerDecidedAt { get; init; }

        public DateTime CreatedAt { get; init; }
    }

    /// <summary>The cards of <paramref name="auctions"/>, in the order the query gives them.</summary>
    /// <param name="withDeals">The Selling and Bidding lists: each card carries the deal the viewer sees on its page.</param>
    public static async Task<List<AuctionCardDto>> CardsAsync(
        AppDbContext db, IQueryable<Auction> auctions, Viewer viewer, bool withDeals, CancellationToken cancellationToken)
    {
        var rows = await ToCardRows(auctions).ToListAsync(cancellationToken);

        var deals = withDeals && viewer.UserId is not null
            ? await DealsAsync(db, rows.Select(r => r.Id).ToList(), cancellationToken)
            : [];
        var myRatings = await MyRatingsAsync(db, deals, viewer, cancellationToken);

        return rows.Select(r => new AuctionCardDto
        {
            Id = r.Id,
            Title = r.Title,
            CoverImageUrl = r.CoverImageUrl,
            BottlesCount = r.BottlesCount,
            Currency = r.Currency,
            CurrentPrice = r.CurrentPrice ?? r.StartingPrice,
            BidsCount = r.BidsCount,
            EndsAt = r.EndsAt,
            Status = r.Status,
            Deal = ViewersDeal(deals.Where(d => d.AuctionId == r.Id).ToList(), r.SellerId, r.Currency, viewer, myRatings),
        }).ToList();
    }

    /// <summary>The running auctions with an item of <paramref name="productId"/>, the soonest to end first.</summary>
    public static Task<List<AuctionCardDto>> ForProductAsync(
        AppDbContext db, Guid productId, int limit, Viewer viewer, CancellationToken cancellationToken) =>
        CardsAsync(
            db,
            db.Auctions
                .Where(a => !a.IsDeleted && a.Status == AuctionStatus.Active && a.EndsAt > viewer.Now
                    && a.Items.Any(i => i.Bottle.ProductId == productId))
                .OrderBy(a => a.EndsAt)
                .ThenBy(a => a.Id)
                .Take(limit),
            viewer,
            withDeals: false,
            cancellationToken);

    /// <summary>An auction's page as <paramref name="viewer"/> may see it; null for an unknown or deleted auction.</summary>
    public static async Task<AuctionDetailDto?> DetailAsync(
        AppDbContext db, Guid auctionId, Viewer viewer, CancellationToken cancellationToken)
    {
        var auction = await db.Auctions
            .AsNoTracking()
            .Where(a => a.Id == auctionId && !a.IsDeleted)
            .Select(a => new
            {
                a.Id,
                a.SellerId,
                SellerDisplayName = a.Seller.DisplayName,
                SellerAvatarUrl = a.Seller.AvatarUrl,
                a.Title,
                a.Description,
                a.Currency,
                a.StartingPrice,
                a.MinIncrement,
                a.ReservePrice,
                a.CurrentPrice,
                a.LeadingBidderId,
                a.BidsCount,
                a.StartsAt,
                a.EndsAt,
                a.Status,
                a.EndedAt,
                a.CancelledAt,
                a.CancelledByAdmin,
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (auction is null)
            return null;

        var items = await db.AuctionItems
            .AsNoTracking()
            .Where(i => i.AuctionId == auctionId)
            .OrderBy(i => i.Position)
            .Select(i => new AuctionItemDto
            {
                BottleId = i.BottleId,
                Name = i.Bottle.Name,
                DistilleryId = i.Bottle.DistilleryId,
                DistilleryName = i.Bottle.Distillery != null && !i.Bottle.Distillery.IsDeleted ? i.Bottle.Distillery.Name : null,
                ProductId = i.Bottle.ProductId,
                // The catalog's names leave the brand out ("16 Year Old"), so the item carries it, falling back to the
                // live distillery as ProductMapping does (#298).
                ProductBrand = i.Bottle.Product != null && !i.Bottle.Product.IsDeleted
                    ? i.Bottle.Product.Brand
                        ?? (i.Bottle.Product.Distillery != null && !i.Bottle.Product.Distillery.IsDeleted
                            ? i.Bottle.Product.Distillery.Name
                            : null)
                    : null,
                Category = i.Bottle.Category,
                Age = i.Bottle.Age,
                VintageYear = i.Bottle.VintageYear,
                VolumeMl = i.Bottle.VolumeMl,
                Condition = i.Bottle.Condition,
                ImageUrls = i.Bottle.Images
                    .Where(img => !img.IsDeleted)
                    .OrderByDescending(img => img.IsPrimary)
                    .ThenBy(img => img.SortOrder)
                    .ThenBy(img => img.CreatedAt)
                    .Select(img => img.Url)
                    .ToList(),
                Quantity = i.Quantity,
            })
            .ToListAsync(cancellationToken);

        // The cover is the primary photo, else the first one, as the bar and the marketplace choose it (#237).
        foreach (var item in items)
            item.CoverImageUrl = item.ImageUrls.FirstOrDefault();

        var bids = await BidsAsync(db, auctionId, cancellationToken);
        var numbers = BidderNumbers(bids);

        var isSeller = viewer.UserId == auction.SellerId;
        var deals = viewer.UserId is null ? [] : await DealsAsync(db, [auctionId], cancellationToken);
        var myRatings = await MyRatingsAsync(db, deals, viewer, cancellationToken);

        var isWatching = viewer.UserId is Guid watcherId
            && await db.AuctionWatches.AnyAsync(w => w.AuctionId == auctionId && w.UserId == watcherId, cancellationToken);

        RatingSummaryDto? sellerRating = null;
        if (viewer.UserId is not null)
        {
            var summaries = await DealRatingQueries.SummariesAsync(db, [auction.SellerId], viewer.Now, viewer.RatingWindow, cancellationToken);
            sellerRating = summaries.GetValueOrDefault(auction.SellerId);
        }

        var running = auction.Status == AuctionStatus.Active && auction.EndsAt > viewer.Now;

        return new AuctionDetailDto
        {
            Id = auction.Id,
            Title = auction.Title,
            Description = auction.Description,
            CoverImageUrl = items.Select(i => i.CoverImageUrl).FirstOrDefault(url => url is not null),
            BottlesCount = items.Sum(i => i.Quantity),
            Seller = new AuctionSellerDto
            {
                Id = auction.SellerId,
                DisplayName = auction.SellerDisplayName,
                AvatarUrl = auction.SellerAvatarUrl,
                Rating = sellerRating,
            },
            Items = items,
            Currency = auction.Currency,
            StartingPrice = auction.StartingPrice,
            CurrentPrice = auction.CurrentPrice ?? auction.StartingPrice,
            MinIncrement = AuctionPricing.Increment(auction.StartingPrice, auction.CurrentPrice, auction.MinIncrement, viewer.IncrementPercent),
            IncrementIsAutomatic = auction.MinIncrement is null,
            NextMinimumBid = AuctionPricing.NextMinimumBid(auction.StartingPrice, auction.CurrentPrice, auction.MinIncrement, viewer.IncrementPercent),
            ReserveMet = auction.ReservePrice is decimal reserve ? auction.CurrentPrice >= reserve : null,
            ReservePrice = isSeller ? auction.ReservePrice : null,
            BidsCount = auction.BidsCount,
            Bids = bids
                .OrderByDescending(b => b.Amount)
                .Select(b => new AuctionBidDto
                {
                    Amount = b.Amount,
                    PlacedAt = b.PlacedAt,
                    BidderNumber = numbers[b.BidderId],
                    BidderDisplayName = isSeller ? b.BidderDisplayName : null,
                    IsMine = b.BidderId == viewer.UserId,
                })
                .ToList(),
            StartsAt = auction.StartsAt,
            EndsAt = auction.EndsAt,
            Status = auction.Status,
            EndedAt = auction.EndedAt,
            CancelledAt = auction.CancelledAt,
            CancelledByAdmin = auction.CancelledByAdmin,
            IsLeading = viewer.UserId is Guid viewerId && auction.LeadingBidderId is Guid leaderId && leaderId == viewerId,
            IsWatching = isWatching,
            CanEdit = isSeller && running && auction.BidsCount == 0,
            ServerNow = viewer.Now,
            Deal = ViewersDeal(deals, auction.SellerId, auction.Currency, viewer, myRatings),
            Deals = isSeller
                ? deals.OrderByDescending(d => d.CreatedAt).Select(d => ToDto(d, auction.Currency, viewer, myRatings)).ToList()
                : [],
            PendingSellerDecision = isSeller ? PendingDecision(auction.Status, deals, bids, numbers) : null,
        };
    }

    /// <summary>Every bid of an auction, in no particular order: the database cannot order a <c>decimal</c> on SQLite.</summary>
    public static Task<List<BidRow>> BidsAsync(AppDbContext db, Guid auctionId, CancellationToken cancellationToken) =>
        db.AuctionBids
            .AsNoTracking()
            .Where(b => b.AuctionId == auctionId && !b.IsDeleted)
            .Select(b => new BidRow(b.BidderId, b.Bidder.DisplayName, b.Amount, b.PlacedAt))
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Each bidder's pseudonym number, "Наддаващ N": the order of their first bid. Every accepted bid is higher than the
    /// one before it, so the order of the amounts is the order the bids were accepted in.
    /// </summary>
    public static Dictionary<Guid, int> BidderNumbers(IEnumerable<BidRow> bids) =>
        bids
            .GroupBy(b => b.BidderId)
            .OrderBy(g => g.Min(b => b.Amount))
            .Select((g, index) => (g.Key, Number: index + 1))
            .ToDictionary(x => x.Key, x => x.Number);

    /// <summary>
    /// The highest bidder, by their highest bid, who has had no deal on the auction yet; null when none is left. Bids only
    /// rise, so two bidders never share a highest bid.
    /// </summary>
    public static NextBidderRow? NextBidder(IReadOnlyCollection<BidRow> bids, IReadOnlyCollection<Guid> buyersWithADeal)
    {
        var numbers = BidderNumbers(bids);

        return bids
            .Where(b => !buyersWithADeal.Contains(b.BidderId))
            .GroupBy(b => b.BidderId)
            .Select(g => new NextBidderRow(g.Key, g.First().BidderDisplayName, numbers[g.Key], g.Max(b => b.Amount)))
            .OrderByDescending(n => n.Price)
            .FirstOrDefault();
    }

    /// <summary>
    /// The deal whose state asks the seller to decide: the latest deal, when its buyer backed out or a next bidder said no
    /// or let the offer pass, and the seller has not decided since. Null otherwise.
    /// </summary>
    private static AuctionSellerDecisionDto? PendingDecision(
        AuctionStatus status, List<DealRow> deals, List<BidRow> bids, Dictionary<Guid, int> numbers)
    {
        var latest = deals.OrderByDescending(d => d.CreatedAt).FirstOrDefault();

        if (status != AuctionStatus.Sold || latest is null || !AwaitsSellerDecision(latest))
            return null;

        var next = NextBidder(bids, deals.Select(d => d.BuyerId).ToList());

        return new AuctionSellerDecisionDto
        {
            DueAt = latest.SellerDecisionDueAt!.Value,
            NextBidderId = next?.BidderId,
            NextBidderNumber = next is null ? null : numbers[next.BidderId],
            NextBidderDisplayName = next?.DisplayName,
            NextPrice = next?.Price,
        };
    }

    private static bool AwaitsSellerDecision(DealRow deal) =>
        deal.SellerDecidedAt is null
        && ((deal.Status == AuctionDealStatus.Cancelled && deal.CancelledByBuyer)
            || deal.Status is AuctionDealStatus.Declined or AuctionDealStatus.Expired);

    /// <summary>The viewer's deal: their own as a buyer, the latest as the seller; null for anyone else.</summary>
    private static AuctionDealDto? ViewersDeal(
        List<DealRow> deals, Guid sellerId, string currency, Viewer viewer, Dictionary<Guid, DealRatingDto> myRatings)
    {
        if (viewer.UserId is not Guid viewerId)
            return null;

        var deal = viewerId == sellerId
            ? deals.OrderByDescending(d => d.CreatedAt).FirstOrDefault()
            : deals.FirstOrDefault(d => d.BuyerId == viewerId);

        return deal is null ? null : ToDto(deal, currency, viewer, myRatings);
    }

    /// <summary>The viewer's own ratings of <paramref name="deals"/>, by deal; none for a visitor.</summary>
    private static async Task<Dictionary<Guid, DealRatingDto>> MyRatingsAsync(
        AppDbContext db, List<DealRow> deals, Viewer viewer, CancellationToken cancellationToken) =>
        viewer.UserId is Guid viewerId && deals.Count > 0
            ? await DealRatingQueries.OwnAuctionRatingsAsync(db, viewerId, deals.Select(d => d.Id).ToList(), viewer.Now, viewer.RatingWindow, cancellationToken)
            : [];

    private static AuctionDealDto ToDto(DealRow deal, string currency, Viewer viewer, Dictionary<Guid, DealRatingDto> myRatings) => new()
    {
        Id = deal.Id,
        AuctionId = deal.AuctionId,
        BuyerId = deal.BuyerId,
        BuyerDisplayName = deal.BuyerDisplayName,
        Price = deal.Price,
        Currency = currency,
        Status = deal.Status,
        BarChoice = deal.BarChoice,
        OfferedAt = deal.OfferedAt,
        AnswerDueAt = deal.AnswerDueAt,
        AcceptedAt = deal.AcceptedAt,
        CompletedAt = deal.CompletedAt,
        CancelledAt = deal.CancelledAt,
        CancelledByBuyer = deal.CancelledByBuyer,
        SellerDecisionDueAt = deal.SellerDecidedAt is null ? deal.SellerDecisionDueAt : null,
        RatingClosesAt = DealRatingLimits.RatingClosesAt(deal.Status, deal.CompletedAt, deal.CancelledAt, viewer.RatingWindow),
        MyRating = myRatings.GetValueOrDefault(deal.Id),
    };

    private static Task<List<DealRow>> DealsAsync(AppDbContext db, List<Guid> auctionIds, CancellationToken cancellationToken) =>
        db.AuctionDeals
            .AsNoTracking()
            .Where(d => auctionIds.Contains(d.AuctionId) && !d.IsDeleted)
            .Select(d => new DealRow
            {
                Id = d.Id,
                AuctionId = d.AuctionId,
                BuyerId = d.BuyerId,
                BuyerDisplayName = d.Buyer.DisplayName,
                Price = d.Price,
                Status = d.Status,
                BarChoice = d.BarChoice,
                OfferedAt = d.OfferedAt,
                AnswerDueAt = d.AnswerDueAt,
                AcceptedAt = d.AcceptedAt,
                CompletedAt = d.CompletedAt,
                CancelledAt = d.CancelledAt,
                CancelledByBuyer = d.CancelledByBuyer,
                SellerDecisionDueAt = d.SellerDecisionDueAt,
                SellerDecidedAt = d.SellerDecidedAt,
                CreatedAt = d.CreatedAt,
            })
            .ToListAsync(cancellationToken);

    private static IQueryable<CardRow> ToCardRows(IQueryable<Auction> auctions) =>
        auctions.Select(a => new CardRow
        {
            Id = a.Id,
            SellerId = a.SellerId,
            Title = a.Title,
            // The first bottle of the lot that has a photo, its primary one, else its first one (#237).
            CoverImageUrl = a.Items
                .OrderBy(i => i.Position)
                .Select(i => i.Bottle.Images
                    .Where(img => !img.IsDeleted)
                    .OrderByDescending(img => img.IsPrimary)
                    .ThenBy(img => img.SortOrder)
                    .ThenBy(img => img.CreatedAt)
                    .Select(img => img.Url)
                    .FirstOrDefault())
                .Where(url => url != null)
                .FirstOrDefault(),
            BottlesCount = a.Items.Sum(i => i.Quantity),
            Currency = a.Currency,
            StartingPrice = a.StartingPrice,
            CurrentPrice = a.CurrentPrice,
            BidsCount = a.BidsCount,
            EndsAt = a.EndsAt,
            Status = a.Status,
            CreatedAt = a.CreatedAt,
        });
}

using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Ratings;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Persistence;

namespace VirtualBar.Infrastructure.Services;

/// <summary>
/// Reads the deal ratings (#128) for the ratings themselves, the offers lists, the auction pages and the listings, so all
/// of them agree on when a rating shows: once the other side has rated the deal too, or once its rating window has
/// closed. A deal is an offer or an auction's lot (#215); a summary counts both. The caller says what time it is, so a
/// page never decides by two clocks (#265).
/// </summary>
public static class DealRatingQueries
{
    /// <summary>A live rating, with what decides whether it shows.</summary>
    public sealed class Row
    {
        public Guid Id { get; set; }

        public DealKind Kind { get; set; }

        public Guid? OfferId { get; set; }

        public Guid? AuctionDealId { get; set; }

        public Guid? AuctionId { get; set; }

        public string DealTitle { get; set; } = string.Empty;

        public Guid RaterId { get; set; }

        public string RaterDisplayName { get; set; } = string.Empty;

        public string? RaterAvatarUrl { get; set; }

        public Guid RatedUserId { get; set; }

        public DealRole RatedAs { get; set; }

        public int Stars { get; set; }

        public string? Comment { get; set; }

        public bool DealCompleted { get; set; }

        public DateTime? DealEndedAt { get; set; }

        public bool OtherSideRated { get; set; }

        public DateTime CreatedAt { get; set; }
    }

    /// <summary>Every live rating as a <see cref="Row"/>, still a query.</summary>
    public static IQueryable<Row> Rows(AppDbContext db) =>
        db.DealRatings
            .Where(r => !r.IsDeleted)
            .Select(r => new Row
            {
                Id = r.Id,
                Kind = r.AuctionDealId != null ? DealKind.Auction : DealKind.Offer,
                OfferId = r.OfferId,
                AuctionDealId = r.AuctionDealId,
                AuctionId = r.AuctionDealId != null ? r.AuctionDeal!.AuctionId : null,
                DealTitle = r.AuctionDealId != null ? r.AuctionDeal!.Auction.Title : r.Offer!.Bottle.Name,
                RaterId = r.RaterId,
                RaterDisplayName = r.Rater.DisplayName,
                RaterAvatarUrl = r.Rater.AvatarUrl,
                RatedUserId = r.RatedUserId,
                RatedAs = r.RatedAs,
                Stars = r.Stars,
                Comment = r.Comment,
                DealCompleted = r.AuctionDealId != null
                    ? r.AuctionDeal!.Status == AuctionDealStatus.Completed
                    : r.Offer!.Status == OfferStatus.Accepted,
                DealEndedAt = r.AuctionDealId != null
                    ? (r.AuctionDeal!.Status == AuctionDealStatus.Completed ? r.AuctionDeal.CompletedAt : r.AuctionDeal.CancelledAt)
                    : (r.Offer!.Status == OfferStatus.Accepted ? r.Offer.CompletedAt : r.Offer.CancelledAt),
                // The other side of the same deal; a rating of the other kind has no id of this one's kind, so a null
                // id never pairs two deals.
                OtherSideRated = db.DealRatings.Any(o => o.RaterId != r.RaterId && !o.IsDeleted
                    && ((r.OfferId != null && o.OfferId == r.OfferId)
                        || (r.AuctionDealId != null && o.AuctionDealId == r.AuctionDealId))),
                CreatedAt = r.CreatedAt,
            });

    /// <summary>
    /// Whether a rating shows at <paramref name="now"/>, with the deals' rating <paramref name="window"/>. An expression,
    /// so the database filters by it, and the same rule decides in memory once compiled.
    /// </summary>
    public static Expression<Func<Row, bool>> IsShown(DateTime now, TimeSpan window)
    {
        var closedFrom = now - window;
        return r => r.OtherSideRated || r.DealEndedAt <= closedFrom;
    }

    /// <summary>The shown ratings' summary of each collector who has any; a collector with none is left out.</summary>
    public static async Task<Dictionary<Guid, RatingSummaryDto>> SummariesAsync(
        AppDbContext db, List<Guid> userIds, DateTime now, TimeSpan window, CancellationToken cancellationToken)
    {
        var stars = await Rows(db)
            .Where(r => userIds.Contains(r.RatedUserId))
            .Where(IsShown(now, window))
            .Select(r => new { r.RatedUserId, r.Stars })
            .ToListAsync(cancellationToken);

        return stars
            .GroupBy(s => s.RatedUserId)
            .ToDictionary(
                g => g.Key,
                g => new RatingSummaryDto { Average = Math.Round(g.Average(s => s.Stars), 1), Count = g.Count() });
    }

    /// <summary>The ratings <paramref name="raterId"/> gave the deals of <paramref name="offerIds"/>, by offer.</summary>
    public static async Task<Dictionary<Guid, DealRatingDto>> OwnRatingsAsync(
        AppDbContext db, Guid raterId, List<Guid> offerIds, DateTime now, TimeSpan window, CancellationToken cancellationToken)
    {
        var rows = await Rows(db)
            .Where(r => r.RaterId == raterId && r.OfferId != null && offerIds.Contains(r.OfferId.Value))
            .ToListAsync(cancellationToken);

        return ToDtos(rows, r => r.OfferId!.Value, now, window);
    }

    /// <summary>The ratings <paramref name="raterId"/> gave the auction deals of <paramref name="dealIds"/>, by deal (#215).</summary>
    public static async Task<Dictionary<Guid, DealRatingDto>> OwnAuctionRatingsAsync(
        AppDbContext db, Guid raterId, List<Guid> dealIds, DateTime now, TimeSpan window, CancellationToken cancellationToken)
    {
        var rows = await Rows(db)
            .Where(r => r.RaterId == raterId && r.AuctionDealId != null && dealIds.Contains(r.AuctionDealId.Value))
            .ToListAsync(cancellationToken);

        return ToDtos(rows, r => r.AuctionDealId!.Value, now, window);
    }

    public static DealRatingDto ToDto(Row row, bool isShown) => new()
    {
        Id = row.Id,
        Kind = row.Kind,
        OfferId = row.OfferId,
        AuctionDealId = row.AuctionDealId,
        AuctionId = row.AuctionId,
        DealTitle = row.DealTitle,
        RaterId = row.RaterId,
        RaterDisplayName = row.RaterDisplayName,
        RaterAvatarUrl = row.RaterAvatarUrl,
        RatedUserId = row.RatedUserId,
        RatedAs = row.RatedAs,
        Stars = row.Stars,
        Comment = row.Comment,
        DealCompleted = row.DealCompleted,
        IsShown = isShown,
        CreatedAt = row.CreatedAt,
    };

    private static Dictionary<Guid, DealRatingDto> ToDtos(List<Row> rows, Func<Row, Guid> dealIdOf, DateTime now, TimeSpan window)
    {
        var isShown = IsShown(now, window).Compile();
        return rows.ToDictionary(dealIdOf, r => ToDto(r, isShown(r)));
    }
}

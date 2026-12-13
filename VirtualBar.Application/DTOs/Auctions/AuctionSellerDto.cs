using VirtualBar.Application.DTOs.Ratings;

namespace VirtualBar.Application.DTOs.Auctions;

/// <summary>The seller of an auction, as its page names them.</summary>
public sealed class AuctionSellerDto
{
    public Guid Id { get; set; }

    public string DisplayName { get; set; } = "";

    public string? AvatarUrl { get; set; }

    /// <summary>The seller's shown deal ratings in short, for a logged-in caller only; null without any.</summary>
    public RatingSummaryDto? Rating { get; set; }
}

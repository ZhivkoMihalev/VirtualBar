using VirtualBar.Domain.Enums;

namespace VirtualBar.Application.DTOs.Auctions;

/// <summary>One page of the running auctions, ordered by their end (#215).</summary>
public sealed class AuctionListQuery
{
    public const int DefaultPageSize = 24;

    public const int MaxPageSize = 48;

    /// <summary>A deeper page is an expensive OFFSET and never a real reader.</summary>
    public const int MaxPage = 1000;

    /// <summary>Only auctions with a bottle of this category; null for every category.</summary>
    public SpiritCategory? Category { get; set; }

    public int Page { get; set; } = 1;

    /// <summary>Clamped to 1–<see cref="MaxPageSize"/>.</summary>
    public int PageSize { get; set; } = DefaultPageSize;
}

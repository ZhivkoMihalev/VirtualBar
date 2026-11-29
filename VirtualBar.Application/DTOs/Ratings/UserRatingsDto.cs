namespace VirtualBar.Application.DTOs.Ratings;

/// <summary>
/// A collector's shown ratings (#128): the summary over all of them, and one page of the ratings, newest first. A
/// hidden rating counts nowhere.
/// </summary>
public sealed class UserRatingsDto
{
    /// <summary>The average stars, rounded to one decimal; null with no shown rating.</summary>
    public double? Average { get; set; }

    public int Count { get; set; }

    /// <summary>The ratings the collector got as a seller.</summary>
    public int AsSellerCount { get; set; }

    /// <summary>The ratings the collector got as a buyer.</summary>
    public int AsBuyerCount { get; set; }

    public List<DealRatingDto> Items { get; set; } = [];

    public bool HasMore { get; set; }
}

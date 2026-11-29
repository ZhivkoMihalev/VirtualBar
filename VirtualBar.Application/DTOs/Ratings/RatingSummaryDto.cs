namespace VirtualBar.Application.DTOs.Ratings;

/// <summary>A collector's shown ratings in short, as a listing names its seller (#128).</summary>
public sealed class RatingSummaryDto
{
    /// <summary>The average stars, rounded to one decimal.</summary>
    public double Average { get; set; }

    public int Count { get; set; }
}

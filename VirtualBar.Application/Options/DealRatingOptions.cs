namespace VirtualBar.Application.Options;

/// <summary>
/// The deal ratings' settings (#128), section <c>DealRatings</c>. <c>Program.cs</c> refuses to start with a window outside
/// <see cref="MinRatingWindowDays"/>–<see cref="MaxRatingWindowDays"/> days.
/// </summary>
public sealed class DealRatingOptions
{
    public const string SectionName = "DealRatings";

    /// <summary>The owner's decision in #128.</summary>
    public const int DefaultRatingWindowDays = 14;

    public const int MinRatingWindowDays = 1;

    public const int MaxRatingWindowDays = 90;

    /// <summary>
    /// How many days after a deal ends each side may rate it. A rating shows at the latest when this closes, so a
    /// change reaches the deals that ended before it too.
    /// </summary>
    public int RatingWindowDays { get; set; } = DefaultRatingWindowDays;

    public TimeSpan RatingWindow => TimeSpan.FromDays(RatingWindowDays);
}

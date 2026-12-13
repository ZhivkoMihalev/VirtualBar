using Microsoft.Extensions.Configuration;

namespace VirtualBar.Application.Options;

/// <summary>
/// The auctions' settings (#215), section <c>Auctions</c>. <c>Program.cs</c> refuses to start when <see cref="Validate"/>
/// finds a value outside its bounds, so a mistyped setting never reaches a running auction.
/// </summary>
public sealed class AuctionOptions
{
    public const string SectionName = "Auctions";

    public const int MinRunningPerSeller = 1;

    public const int MaxRunningPerSellerLimit = 100;

    public const int MinBottlesPerLot = 1;

    public const int MaxBottlesPerLotLimit = 200;

    public const int MinDurationDays = 1;

    public const int MaxDurationDays = 30;

    public const int MinExtendWindowMinutes = 1;

    public const int MaxExtendWindowMinutes = 30;

    public const int MinEndingSoonMinutes = 5;

    public const int MaxEndingSoonMinutes = 1440;

    public const int MinDecisionHours = 1;

    public const int MaxDecisionHours = 168;

    public const int MinIncrementPercent = 1;

    public const int MaxIncrementPercent = 50;

    public const int MinJobIntervalSeconds = 10;

    public const int MaxJobIntervalSeconds = 600;

    /// <summary>How many auctions one seller may have running at once.</summary>
    public int MaxRunningPerSeller { get; set; } = 10;

    /// <summary>How many bottles one lot may hold in all, counting each entry's quantity.</summary>
    public int MaxBottlesPerLot { get; set; } = 50;

    /// <summary>The highest starting price, reserve price or bid.</summary>
    public decimal MaxAmount { get; set; } = 1_000_000m;

    /// <summary>The durations a seller may choose when the settings list none, in days.</summary>
    public static readonly int[] DefaultAllowedDurationsDays = [1, 3, 5, 7, 10, 14];

    /// <summary>
    /// The durations the settings list, in days; null for <see cref="DefaultAllowedDurationsDays"/>. Read
    /// <see cref="Durations"/>. It starts null because the configuration binder appends a configured list to the one a
    /// property starts with: a default here would stay allowed whatever the settings say.
    /// </summary>
    public int[]? AllowedDurationsDays { get; set; }

    /// <summary>The durations a seller may choose, in days.</summary>
    public int[] Durations => AllowedDurationsDays ?? DefaultAllowedDurationsDays;

    /// <summary>The duration of a start request that names none; one of <see cref="Durations"/>.</summary>
    public int DefaultDurationDays { get; set; } = 7;

    /// <summary>A bid this close to the end moves the end to this long after the bid.</summary>
    public int ExtendWindowMinutes { get; set; } = 2;

    /// <summary>How long before the end the bidders and watchers are told it ends soon.</summary>
    public int EndingSoonMinutes { get; set; } = 60;

    /// <summary>The seller's deadline after a buyer backed out, and the next bidder's deadline to answer.</summary>
    public int DecisionHours { get; set; } = 48;

    /// <summary>The increment of an auction without one of its own, as a percentage of the current price.</summary>
    public int DefaultIncrementPercent { get; set; } = 5;

    /// <summary>How often <c>AuctionCloseJob</c> closes ended auctions and sends the deadlines' notices.</summary>
    public int JobIntervalSeconds { get; set; } = 60;

    public TimeSpan ExtendWindow => TimeSpan.FromMinutes(ExtendWindowMinutes);

    public TimeSpan EndingSoon => TimeSpan.FromMinutes(EndingSoonMinutes);

    public TimeSpan Decision => TimeSpan.FromHours(DecisionHours);

    public TimeSpan JobInterval => TimeSpan.FromSeconds(JobIntervalSeconds);

    /// <summary>The first setting outside its bounds, as a message naming it, or null when every setting is valid.</summary>
    public string? Validate()
    {
        if (MaxRunningPerSeller is < MinRunningPerSeller or > MaxRunningPerSellerLimit)
            return OutOfRange(nameof(MaxRunningPerSeller), MinRunningPerSeller, MaxRunningPerSellerLimit);

        if (MaxBottlesPerLot is < MinBottlesPerLot or > MaxBottlesPerLotLimit)
            return OutOfRange(nameof(MaxBottlesPerLot), MinBottlesPerLot, MaxBottlesPerLotLimit);

        if (MaxAmount <= 0)
            return $"{SectionName}:{nameof(MaxAmount)} must be greater than 0.";

        if (Durations.Length == 0 || Durations.Any(d => d is < MinDurationDays or > MaxDurationDays))
            return $"{SectionName}:{nameof(AllowedDurationsDays)} must list at least one duration, each between {MinDurationDays} and {MaxDurationDays} days.";

        if (!Durations.Contains(DefaultDurationDays))
            return $"{SectionName}:{nameof(DefaultDurationDays)} must be one of {nameof(AllowedDurationsDays)}.";

        if (ExtendWindowMinutes is < MinExtendWindowMinutes or > MaxExtendWindowMinutes)
            return OutOfRange(nameof(ExtendWindowMinutes), MinExtendWindowMinutes, MaxExtendWindowMinutes);

        if (EndingSoonMinutes is < MinEndingSoonMinutes or > MaxEndingSoonMinutes)
            return OutOfRange(nameof(EndingSoonMinutes), MinEndingSoonMinutes, MaxEndingSoonMinutes);

        if (DecisionHours is < MinDecisionHours or > MaxDecisionHours)
            return OutOfRange(nameof(DecisionHours), MinDecisionHours, MaxDecisionHours);

        if (DefaultIncrementPercent is < MinIncrementPercent or > MaxIncrementPercent)
            return OutOfRange(nameof(DefaultIncrementPercent), MinIncrementPercent, MaxIncrementPercent);

        if (JobIntervalSeconds is < MinJobIntervalSeconds or > MaxJobIntervalSeconds)
            return OutOfRange(nameof(JobIntervalSeconds), MinJobIntervalSeconds, MaxJobIntervalSeconds);

        return null;
    }

    /// <summary>The <c>Auctions</c> section of <paramref name="configuration"/>, bound as the options are; the defaults without one.</summary>
    public static AuctionOptions From(IConfiguration configuration) =>
        configuration.GetSection(SectionName).Get<AuctionOptions>() ?? new AuctionOptions();

    private static string OutOfRange(string name, int min, int max) =>
        $"{SectionName}:{name} must be between {min} and {max}.";
}

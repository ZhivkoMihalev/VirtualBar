using VirtualBar.Application.Options;

namespace VirtualBar.Tests.Services;

/// <summary>The bounds <c>Program.cs</c> holds the <c>Auctions</c> settings to at startup (#215).</summary>
public sealed class AuctionOptionsTests
{
    [Fact]
    public void Validate_WhenEverySettingIsTheDefault_ReturnsNull()
    {
        Assert.Null(new AuctionOptions().Validate());
    }

    [Fact]
    public void Validate_WhenEverySettingIsAtItsBounds_ReturnsNull()
    {
        var low = new AuctionOptions
        {
            MaxRunningPerSeller = AuctionOptions.MinRunningPerSeller,
            MaxBottlesPerLot = AuctionOptions.MinBottlesPerLot,
            MaxAmount = 0.01m,
            AllowedDurationsDays = [AuctionOptions.MinDurationDays],
            DefaultDurationDays = AuctionOptions.MinDurationDays,
            ExtendWindowMinutes = AuctionOptions.MinExtendWindowMinutes,
            EndingSoonMinutes = AuctionOptions.MinEndingSoonMinutes,
            DecisionHours = AuctionOptions.MinDecisionHours,
            DefaultIncrementPercent = AuctionOptions.MinIncrementPercent,
            JobIntervalSeconds = AuctionOptions.MinJobIntervalSeconds,
        };
        var high = new AuctionOptions
        {
            MaxRunningPerSeller = AuctionOptions.MaxRunningPerSellerLimit,
            MaxBottlesPerLot = AuctionOptions.MaxBottlesPerLotLimit,
            AllowedDurationsDays = [AuctionOptions.MaxDurationDays],
            DefaultDurationDays = AuctionOptions.MaxDurationDays,
            ExtendWindowMinutes = AuctionOptions.MaxExtendWindowMinutes,
            EndingSoonMinutes = AuctionOptions.MaxEndingSoonMinutes,
            DecisionHours = AuctionOptions.MaxDecisionHours,
            DefaultIncrementPercent = AuctionOptions.MaxIncrementPercent,
            JobIntervalSeconds = AuctionOptions.MaxJobIntervalSeconds,
        };

        Assert.Null(low.Validate());
        Assert.Null(high.Validate());
    }

    public static TheoryData<string, Action<AuctionOptions>> OutOfBounds => new()
    {
        { "MaxRunningPerSeller", o => o.MaxRunningPerSeller = 0 },
        { "MaxRunningPerSeller", o => o.MaxRunningPerSeller = 101 },
        { "MaxBottlesPerLot", o => o.MaxBottlesPerLot = 0 },
        { "MaxBottlesPerLot", o => o.MaxBottlesPerLot = 201 },
        { "MaxAmount", o => o.MaxAmount = 0 },
        { "AllowedDurationsDays", o => o.AllowedDurationsDays = [] },
        { "AllowedDurationsDays", o => o.AllowedDurationsDays = null! },
        { "AllowedDurationsDays", o => o.AllowedDurationsDays = [0, 7] },
        { "AllowedDurationsDays", o => o.AllowedDurationsDays = [7, 31] },
        { "DefaultDurationDays", o => o.DefaultDurationDays = 2 },
        { "ExtendWindowMinutes", o => o.ExtendWindowMinutes = 0 },
        { "ExtendWindowMinutes", o => o.ExtendWindowMinutes = 31 },
        { "EndingSoonMinutes", o => o.EndingSoonMinutes = 4 },
        { "EndingSoonMinutes", o => o.EndingSoonMinutes = 1441 },
        { "DecisionHours", o => o.DecisionHours = 0 },
        { "DecisionHours", o => o.DecisionHours = 169 },
        { "DefaultIncrementPercent", o => o.DefaultIncrementPercent = 0 },
        { "DefaultIncrementPercent", o => o.DefaultIncrementPercent = 51 },
        { "JobIntervalSeconds", o => o.JobIntervalSeconds = 9 },
        { "JobIntervalSeconds", o => o.JobIntervalSeconds = 601 },
    };

    [Theory]
    [MemberData(nameof(OutOfBounds))]
    public void Validate_WhenASettingIsOutOfBounds_NamesIt(string setting, Action<AuctionOptions> change)
    {
        var options = new AuctionOptions();
        change(options);

        var error = options.Validate();

        Assert.NotNull(error);
        Assert.StartsWith($"Auctions:{setting} ", error);
    }

    [Fact]
    public void TimeSpans_FollowTheirSettings()
    {
        var options = new AuctionOptions { ExtendWindowMinutes = 3, EndingSoonMinutes = 30, DecisionHours = 24, JobIntervalSeconds = 15 };

        Assert.Equal(TimeSpan.FromMinutes(3), options.ExtendWindow);
        Assert.Equal(TimeSpan.FromMinutes(30), options.EndingSoon);
        Assert.Equal(TimeSpan.FromHours(24), options.Decision);
        Assert.Equal(TimeSpan.FromSeconds(15), options.JobInterval);
    }
}

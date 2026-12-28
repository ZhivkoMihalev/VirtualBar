using VirtualBar.HttpTests.Support;

namespace VirtualBar.HttpTests.Startup;

/// <summary>
/// Configuration Program.cs refuses to start with. Both checks run before the app touches the database, so these
/// tests need no SQL Server and run everywhere.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class StartupGuardTests
{
    private const string UnusedConnectionString = "Server=unused;Database=unused";

    [Theory]
    [InlineData("too-short-key")]
    [InlineData("CHANGE_THIS_to_a_long_random_secret_of_at_least_32_bytes")]
    public void Startup_WhenTheJwtKeyIsWeak_Refuses(string jwtKey)
    {
        using var factory = new ApiFactory(UnusedConnectionString, new Dictionary<string, string>
        {
            ["Jwt:Key"] = jwtKey,
        });

        var exception = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains("Jwt:Key", exception.Message);
    }

    /// <summary>
    /// The deal ratings' window is a setting (#128): 0 days would show every rating at once, and years would keep them
    /// hidden, so a value outside 1–90 days, or one that is not a number, stops the app.
    /// </summary>
    [Theory]
    [InlineData("0")]
    [InlineData("91")]
    [InlineData("-14")]
    [InlineData("two weeks")]
    public void Startup_WhenTheRatingWindowIsOutOfRange_Refuses(string days)
    {
        using var factory = new ApiFactory(UnusedConnectionString, new Dictionary<string, string>
        {
            ["DealRatings:RatingWindowDays"] = days,
        });

        var exception = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains("DealRatings:RatingWindowDays", exception.Message);
    }

    /// <summary>
    /// Every auction setting has bounds (#215): a value outside them, a default duration that is not an allowed one, or
    /// one that is not a number stops the app, naming the setting.
    /// </summary>
    [Theory]
    [InlineData("MaxRunningPerSeller", "0", "MaxRunningPerSeller")]
    [InlineData("MaxRunningPerSeller", "ten", "MaxRunningPerSeller")]
    [InlineData("MaxBottlesPerLot", "201", "MaxBottlesPerLot")]
    [InlineData("MaxAmount", "0", "MaxAmount")]
    [InlineData("AllowedDurationsDays:0", "45", "AllowedDurationsDays")]
    [InlineData("DefaultDurationDays", "2", "DefaultDurationDays")]
    [InlineData("ExtendWindowMinutes", "0", "ExtendWindowMinutes")]
    [InlineData("EndingSoonMinutes", "4", "EndingSoonMinutes")]
    [InlineData("DecisionHours", "169", "DecisionHours")]
    [InlineData("DefaultIncrementPercent", "51", "DefaultIncrementPercent")]
    [InlineData("JobIntervalSeconds", "5", "JobIntervalSeconds")]
    public void Startup_WhenAnAuctionSettingIsOutOfRange_Refuses(string key, string value, string named)
    {
        using var factory = new ApiFactory(UnusedConnectionString, new Dictionary<string, string>
        {
            [$"Auctions:{key}"] = value,
        });

        var exception = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains($"Auctions:{named}", exception.Message);
    }

    /// <summary>
    /// The auth rate limit must let a request through (#292): with 0 or less the app started, and then every login and
    /// registration answered 500. Such a value, or one that is not a number, stops the app, naming the setting.
    /// </summary>
    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("ten")]
    public void Startup_WhenTheAuthRateLimitIsNotAboveZero_Refuses(string permitLimit)
    {
        using var factory = new ApiFactory(UnusedConnectionString, new Dictionary<string, string>
        {
            ["RateLimiting:AuthPermitLimit"] = permitLimit,
        });

        var exception = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains("RateLimiting:AuthPermitLimit", exception.Message);
    }

    [Fact]
    public void Startup_WhenThePickupDirectoryIsSetOutsideDevelopment_Refuses()
    {
        // ApiFactory always sets a pickup directory; outside Development that alone must stop the app,
        // or nobody would get their confirmation or reset emails.
        using var factory = new ApiFactory(UnusedConnectionString, new Dictionary<string, string>(), environment: "Production");

        var exception = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains("Email:PickupDirectory", exception.Message);
    }

    /// <summary>
    /// The E2E suite's endpoints end any auction at once (#215): outside Development the setting that maps them stops the
    /// app, so production can never have them.
    /// </summary>
    [Fact]
    public void Startup_WhenE2eIsEnabledOutsideDevelopment_Refuses()
    {
        // No pickup directory, so its own guard does not stop the app first.
        using var factory = new ApiFactory(UnusedConnectionString, new Dictionary<string, string>
        {
            ["Email:PickupDirectory"] = "",
            ["E2E:Enabled"] = "true",
        }, environment: "Production");

        var exception = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains("E2E:Enabled", exception.Message);
    }
}

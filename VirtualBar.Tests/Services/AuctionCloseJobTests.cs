using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VirtualBar.Application.Interfaces;
using VirtualBar.Application.Options;
using VirtualBar.Infrastructure.Services;

namespace VirtualBar.Tests.Services;

/// <summary>
/// <see cref="AuctionCloseJob"/> (#215): the three steps in order, each in its own scope, a failed step logged without
/// stopping the others, a first run at start, a run on every tick, and a clean stop.
/// </summary>
public sealed class AuctionCloseJobTests
{
    private static AuctionCloseJob CreateJob(RecordingCloser closer, ListLogger<AuctionCloseJob> logger, TimeProvider? timeProvider = null) =>
        new(new FakeScopeFactory(closer), Options.Create(new AuctionOptions()), timeProvider ?? TimeProvider.System, logger);

    [Fact]
    public async Task RunOnceAsync_RunsTheThreeStepsInOrderEachInItsOwnScope()
    {
        var closer = new RecordingCloser();
        var logger = new ListLogger<AuctionCloseJob>();

        await CreateJob(closer, logger).RunOnceAsync(CancellationToken.None);

        Assert.Equal(["close", "ending-soon", "expire"], closer.Calls);
        Assert.Equal(3, closer.ScopesCreated);
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task RunOnceAsync_WhenAStepFails_LogsItAndRunsTheOthers()
    {
        var closer = new RecordingCloser { Failing = "close", Failure = new InvalidOperationException("The database is gone.") };
        var logger = new ListLogger<AuctionCloseJob>();

        await CreateJob(closer, logger).RunOnceAsync(CancellationToken.None);

        Assert.Equal(["close", "ending-soon", "expire"], closer.Calls);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Contains("close the ended auctions", entry.Message);
        Assert.Same(closer.Failure, entry.Exception);
    }

    [Fact]
    public async Task RunOnceAsync_WhenAStepIsCancelledWithoutAShutdown_LogsIt()
    {
        var closer = new RecordingCloser { Failing = "expire", Failure = new OperationCanceledException() };
        var logger = new ListLogger<AuctionCloseJob>();

        await CreateJob(closer, logger).RunOnceAsync(CancellationToken.None);

        Assert.IsType<OperationCanceledException>(Assert.Single(logger.Entries).Exception);
    }

    [Fact]
    public async Task RunOnceAsync_WhenTheAppStopsMidStep_EndsQuietly()
    {
        using var stopping = new CancellationTokenSource();
        await stopping.CancelAsync();
        var closer = new RecordingCloser { Failing = "ending-soon", Failure = new OperationCanceledException(stopping.Token) };
        var logger = new ListLogger<AuctionCloseJob>();

        await CreateJob(closer, logger).RunOnceAsync(stopping.Token);

        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task StartAsync_RunsAtOnceAndStopsCleanlyBeforeTheNextTick()
    {
        var closer = new RecordingCloser();
        var job = CreateJob(closer, new ListLogger<AuctionCloseJob>());

        await job.StartAsync(CancellationToken.None);
        await closer.WaitForRunsAsync(1);
        await job.StopAsync(CancellationToken.None);

        Assert.Equal(["close", "ending-soon", "expire"], closer.Calls);
    }

    [Fact]
    public async Task StartAsync_RunsAgainOnEveryTick()
    {
        var closer = new RecordingCloser();
        var job = CreateJob(closer, new ListLogger<AuctionCloseJob>(), new FastTimeProvider());

        await job.StartAsync(CancellationToken.None);
        await closer.WaitForRunsAsync(3);
        await job.StopAsync(CancellationToken.None);

        Assert.True(closer.Calls.Count(c => c == "close") >= 3);
    }

    /// <summary>An <see cref="IAuctionCloser"/> that records its calls, and fails one step when told to.</summary>
    private sealed class RecordingCloser : IAuctionCloser
    {
        private readonly object gate = new();

        private readonly List<string> calls = [];

        public string? Failing { get; init; }

        public Exception? Failure { get; init; }

        public int ScopesCreated { get; set; }

        public List<string> Calls
        {
            get
            {
                lock (gate)
                    return [.. calls];
            }
        }

        public Task<int> CloseEndedAsync(CancellationToken cancellationToken) => Record("close");

        public Task<int> SendEndingSoonAsync(CancellationToken cancellationToken) => Record("ending-soon");

        public Task<int> ExpireDecisionsAsync(CancellationToken cancellationToken) => Record("expire");

        public async Task WaitForRunsAsync(int runs)
        {
            for (var i = 0; i < 500 && Calls.Count(c => c == "expire") < runs; i++)
                await Task.Delay(10);
        }

        private Task<int> Record(string step)
        {
            lock (gate)
                calls.Add(step);

            return step == Failing ? Task.FromException<int>(Failure!) : Task.FromResult(0);
        }
    }

    private sealed class FakeScopeFactory(RecordingCloser closer) : IServiceScopeFactory, IServiceScope, IServiceProvider
    {
        public IServiceScope CreateScope()
        {
            closer.ScopesCreated++;
            return this;
        }

        public IServiceProvider ServiceProvider => this;

        public object? GetService(Type serviceType) => serviceType == typeof(IAuctionCloser) ? closer : null;

        public void Dispose()
        {
        }
    }

    /// <summary>The system clock, with every timer ticking every 10 ms whatever period it asks for.</summary>
    private sealed class FastTimeProvider : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            System.CreateTimer(callback, state, TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(10));
    }
}

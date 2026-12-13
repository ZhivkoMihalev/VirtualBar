using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VirtualBar.Application.Interfaces;
using VirtualBar.Application.Options;

namespace VirtualBar.Infrastructure.Services;

/// <summary>
/// Runs <see cref="IAuctionCloser"/> on startup and then every <c>Auctions:JobIntervalSeconds</c> (#215): closes the
/// ended auctions, sends the ending-soon notices and expires the deadlines of a deal, in that order, each in a fresh scope.
/// A failed step is logged and the next one still runs; the loop never dies, and it stops cleanly on shutdown.
/// </summary>
public sealed class AuctionCloseJob(
    IServiceScopeFactory scopeFactory,
    IOptions<AuctionOptions> auctionOptions,
    TimeProvider timeProvider,
    ILogger<AuctionCloseJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(auctionOptions.Value.JobInterval, timeProvider);

        do
        {
            await RunOnceAsync(stoppingToken);
        }
        while (await WaitForNextTickAsync(timer, stoppingToken));
    }

    /// <summary>One run of the three steps.</summary>
    internal async Task RunOnceAsync(CancellationToken stoppingToken)
    {
        await RunStepAsync("close the ended auctions", closer => closer.CloseEndedAsync(stoppingToken), stoppingToken);
        await RunStepAsync("send the ending-soon notices", closer => closer.SendEndingSoonAsync(stoppingToken), stoppingToken);
        await RunStepAsync("expire the deal deadlines", closer => closer.ExpireDecisionsAsync(stoppingToken), stoppingToken);
    }

    private async Task RunStepAsync(string step, Func<IAuctionCloser, Task<int>> run, CancellationToken stoppingToken)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            await run(scope.ServiceProvider.GetRequiredService<IAuctionCloser>());
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown mid-run: the loop ends at the next wait.
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The auction job could not {Step}; it tries again on the next run.", step);
        }
    }

    private static async Task<bool> WaitForNextTickAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try
        {
            return await timer.WaitForNextTickAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}

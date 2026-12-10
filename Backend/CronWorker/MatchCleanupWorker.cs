using Service;
using Service.MatchmakingModule.Services;

namespace CronWorker;

// Ends in-progress matches whose game server is gone, aged out or silent, so their players are released.
// Runs independently of GameServerCleanupWorker; neither depends on the other running first.
internal sealed class MatchCleanupWorker(
    IServiceScopeFactory scopes,
    TimeoutOptions timeouts,
    ILogger<MatchCleanupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(timeouts.ScanIntervalFor(TimeoutOptions.MatchCleanupWorker));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var cancelled = await scope.ServiceProvider.GetRequiredService<MatchLifecycleService>()
                    .CancelMatchesOfLostServersAsync(stoppingToken);
                if (cancelled > 0)
                    logger.LogWarning("Cancelled {Count} in-progress matches whose game server was lost", cancelled);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Could not cancel matches of lost game servers");
            }
        }
    }
}

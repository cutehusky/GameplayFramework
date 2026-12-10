using Service;
using Service.GameServerModule.Services;

namespace CronWorker;

// Removes stale server rows and their containers. Matches of removed servers are ended by MatchCleanupWorker;
// containers without a live row are removed by OrphanCleanupWorker.

internal sealed class GameServerStaleCleanupWorker(
    IServiceScopeFactory scopes,
    TimeoutOptions timeouts,
    ILogger<GameServerStaleCleanupWorker> logger) : BackgroundService
{

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(timeouts.ScanIntervalFor(TimeoutOptions.ServerCleanupWorker));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<GameServerManager>()
                    .CleanupStaleServersAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Could not clean up completed game servers");
            }
        }
    }
}

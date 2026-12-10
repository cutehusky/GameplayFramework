using Service;
using Service.GameServerModule.Services;

namespace CronWorker;

// Removes managed containers that no live server row owns (no row, or a Removed row).
// Listing containers calls Docker, so by default this runs less often than the other workers.
// Safe to run alongside GameServerCleanupWorker: container removal is idempotent and the two never pick the same row.
internal sealed class GameServerOrphanCleanupWorker(
    IServiceScopeFactory scopes,
    TimeoutOptions timeouts,
    ILogger<GameServerOrphanCleanupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(
            timeouts.ScanIntervalFor(TimeoutOptions.OrphanCleanupWorker, timeouts.OrphanScanIntervalSeconds));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var removed = await scope.ServiceProvider.GetRequiredService<GameServerManager>()
                    .RemoveOrphanServersAsync(stoppingToken);
                if (removed > 0)
                    logger.LogWarning("Removed {Count} orphaned game server containers", removed);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Could not reconcile orphaned game server containers");
            }
        }
    }
}

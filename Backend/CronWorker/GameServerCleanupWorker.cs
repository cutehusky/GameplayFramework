using Service.GameServerModule.Services;
using Service.MatchmakingModule.Services;

namespace CronWorker;

internal sealed class GameServerCleanupWorker(
    IServiceScopeFactory scopes,
    MatchmakingServiceOptions options,
    ILogger<GameServerCleanupWorker> logger) : BackgroundService
{
    // Listing containers calls Docker, so orphan reconciliation runs less often than row cleanup.
    private static readonly TimeSpan OrphanScanInterval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.ScanIntervalSeconds));
        var nextOrphanScan = DateTime.UtcNow;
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

            if (DateTime.UtcNow < nextOrphanScan)
                continue;
            nextOrphanScan = DateTime.UtcNow + OrphanScanInterval;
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

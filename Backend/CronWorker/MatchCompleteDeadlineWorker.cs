using Service;
using Service.MatchmakingModule.Services;

namespace CronWorker;

// Cancels in-progress matches whose CompleteDeadlineAt passed without the game server reporting completion.
internal sealed class MatchCompleteDeadlineWorker(
    IServiceScopeFactory scopes,
    TimeoutOptions timeouts,
    MatchmakingServiceOptions options,
    ILogger<MatchCompleteDeadlineWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(timeouts.ScanIntervalFor(TimeoutOptions.CompleteDeadlineWorker));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var cancelled = await scope.ServiceProvider.GetRequiredService<MatchLifecycleService>()
                    .CancelMatchesPastCompleteDeadlineAsync(options.StartBatchSize, stoppingToken);
                if (cancelled > 0)
                    logger.LogWarning("Cancelled {Count} matches past their complete deadline", cancelled);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Could not cancel matches past their complete deadline");
            }
        }
    }
}

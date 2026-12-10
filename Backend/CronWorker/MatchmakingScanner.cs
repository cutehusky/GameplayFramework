using Service;
using Service.MatchmakingModule.Services;

namespace CronWorker;

internal sealed class MatchmakingScanner(
    IServiceScopeFactory scopes,
    TimeoutOptions timeouts,
    ILogger<MatchmakingScanner> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(timeouts.ScanIntervalFor(TimeoutOptions.MatchmakingWorker));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                // MatchmakingService is scoped (it uses AppDbContext): a fresh scope per tick.
                await using var scope = scopes.CreateAsyncScope();
                var matchmaking = scope.ServiceProvider.GetRequiredService<MatchmakingService>();
                await matchmaking.ScanConfirmationDeadlinesAsync(stoppingToken);
                await matchmaking.ScanQueueAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Matchmaking scan failed");
            }
        }
    }
}

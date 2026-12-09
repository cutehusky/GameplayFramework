using Service.MatchmakingModule.Services;

namespace CronWorker;

internal sealed class MatchmakingScanner(MatchmakingService matchmaking, MatchmakingServiceOptions options)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.ScanIntervalSeconds));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await matchmaking.ScanConfirmationDeadlinesAsync(stoppingToken);
            await matchmaking.ScanQueueAsync(stoppingToken);
        }
    }
}

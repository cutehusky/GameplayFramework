using Service;
using Service.MatchmakingModule.Services;

namespace CronWorker;

internal sealed class MatchmakingScanner(MatchmakingService matchmaking, TimeoutOptions timeouts)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(timeouts.ScanIntervalFor(TimeoutOptions.MatchmakingWorker));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await matchmaking.ScanConfirmationDeadlinesAsync(stoppingToken);
            await matchmaking.ScanQueueAsync(stoppingToken);
        }
    }
}

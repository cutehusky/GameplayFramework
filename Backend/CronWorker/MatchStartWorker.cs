using Service;
using Service.MatchmakingModule.Services;

namespace CronWorker;

internal sealed class MatchStartWorker(
    IMatchmakingStore tickets,
    IServiceScopeFactory scopes,
    MatchmakingServiceOptions options,
    TimeoutOptions timeouts,
    ILogger<MatchStartWorker> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(
            ScanAsync(tickets.PeekStartingMatchesAsync,
                (service, matchId, token) => service.ProcessAsync(matchId, token), "start queue", stoppingToken),
            ScanAsync(tickets.PeekDueStartDeadlinesAsync,
                (service, matchId, token) => service.ProcessTimeoutAsync(matchId, token), "start deadlines", stoppingToken),
            ScanAsync(PeekPersistedStartTimeoutsAsync,
                (service, matchId, token) => service.ProcessTimeoutAsync(matchId, token), "persisted start timeouts", stoppingToken));

    private async Task<IReadOnlyList<Guid>> PeekPersistedStartTimeoutsAsync(int count, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<MatchStartService>()
            .PeekPersistedStartTimeoutsAsync(count, cancellationToken);
    }

    private async Task ScanAsync(
        Func<int, CancellationToken, Task<IReadOnlyList<Guid>>> peek,
        Func<MatchStartService, Guid, CancellationToken, Task> process,
        string queue,
        CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(timeouts.ScanIntervalFor(TimeoutOptions.MatchStartWorker));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            IReadOnlyList<Guid> matches;
            try
            {
                matches = await peek(options.StartBatchSize, stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Could not read matchmaking {Queue}", queue);
                continue;
            }

            foreach (var matchId in matches)
            {
                stoppingToken.ThrowIfCancellationRequested();
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await process(scope.ServiceProvider.GetRequiredService<MatchStartService>(), matchId, stoppingToken);
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning(exception, "Could not process match {MatchId} from {Queue}; will retry", matchId, queue);
                }
            }
        }
    }
}

namespace Service.MatchmakingModule.Policies;

public sealed class DefaultQueueSelector : IQueueSelector
{
    public Task<string> SelectQueueAsync(Dictionary<string, string> matchData, CancellationToken cancellationToken) =>
        Task.FromResult("default");
}
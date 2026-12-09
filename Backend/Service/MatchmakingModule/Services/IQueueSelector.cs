namespace Service.MatchmakingModule.Services;

public interface IQueueSelector
{
    Task<string> SelectQueueAsync(
        Dictionary<string, string> matchData,
        CancellationToken cancellationToken
    );
}

public sealed class DefaultQueueSelector : IQueueSelector
{
    public Task<string> SelectQueueAsync(Dictionary<string, string> matchData, CancellationToken cancellationToken) =>
        Task.FromResult("default");
}

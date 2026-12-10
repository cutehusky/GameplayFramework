namespace Service.MatchmakingModule.Policies;

public interface IQueueSelector
{
    Task<string> SelectQueueAsync(
        Dictionary<string, string> matchData,
        CancellationToken cancellationToken
    );
}
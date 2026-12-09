using Service.MatchmakingModule.Models;

namespace Service.MatchmakingModule.Services;

public interface IMatchStart
{
    bool Decision(Match match, IReadOnlySet<Guid> joined);
}

public sealed class MinimumPlayersMatchStart : IMatchStart
{
    public bool Decision(Match match, IReadOnlySet<Guid> joined) => joined.Count > match.MinPlayers;
}

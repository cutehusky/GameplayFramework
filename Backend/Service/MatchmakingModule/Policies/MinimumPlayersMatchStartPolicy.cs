using Service.MatchmakingModule.Models;

namespace Service.MatchmakingModule.Policies;

public sealed class MinimumPlayersMatchStartPolicy : IMatchStartPolicy
{
    public bool Decision(Match match, IReadOnlySet<Guid> joined) => joined.Count > match.MinPlayers;
}
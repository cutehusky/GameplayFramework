using Service.MatchmakingModule.Models;

namespace Service.MatchmakingModule.Policies;

public interface IMatchStartPolicy
{
    bool Decision(Match match, IReadOnlySet<Guid> joined);
}
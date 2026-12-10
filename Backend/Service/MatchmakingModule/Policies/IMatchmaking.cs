using Service.MatchmakingModule.Types;

namespace Service.MatchmakingModule.Policies;

public interface IMatchmaking
{
    IReadOnlyList<TicketRecord[]> Match(IReadOnlyList<TicketRecord> tickets, int groupSize);
}
namespace Service.MatchmakingModule.Types;

public sealed record MatchmakingTicket : TicketRecord
{
    public MatchmakingTicket(TicketRecord ticket, MatchInfo? matchInfo) : base(ticket)
    {
        MatchInfo = matchInfo;
    }

    public MatchInfo? MatchInfo { get; }
}
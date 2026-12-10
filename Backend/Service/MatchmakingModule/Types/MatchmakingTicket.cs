namespace Service.MatchmakingModule.Types;

public sealed record MatchmakingTicket : TicketRecord
{
    public MatchmakingTicket(TicketRecord ticket, MatchInfo? matchInfo) : base(ticket)
    {
        MatchInfo = matchInfo;
    }

    public MatchInfo? MatchInfo { get; }

    // The client should keep polling: no connection yet and nothing final (REST answers 202 Accepted).
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Pending => Status != "cancel" && MatchInfo?.ConnectToken is null &&
        MatchInfo?.Status is not (RedisMatchStatus.InProgress or RedisMatchStatus.Completed or RedisMatchStatus.Cancelled);
}
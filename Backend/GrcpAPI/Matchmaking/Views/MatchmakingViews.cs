using GrcpAPI.Matchmaking.Dtos;
using Service.MatchmakingModule.Types;
using MatchInfo = GrcpAPI.Matchmaking.Dtos.MatchInfo;

namespace GrcpAPI.Matchmaking.Views;

// Maps matchmaking tickets to the messages of matchmaking.proto (Dtos/matchmaking.proto).
internal static class MatchmakingViews
{
    public static Ticket ToTicket(this MatchmakingTicket view)
    {
        var ticket = new Ticket
        {
            Id = view.Id.ToString("D"),
            PlayerId = view.PlayerId.ToString("D"),
            QueueId = view.QueueId,
            Status = view.Status,
            EnqueuedAt = view.EnqueuedAt,
            Pending = view.Pending
        };
        ticket.MatchData.Add(view.MatchData);
        if (view.MatchId is { } matchId) ticket.MatchId = matchId.ToString("D");
        if (view.MatchedAt is { } matchedAt) ticket.MatchedAt = matchedAt;
        if (view.ConfirmedAt is { } confirmedAt) ticket.ConfirmedAt = confirmedAt;
        if (view.CancelledAt is { } cancelledAt) ticket.CancelledAt = cancelledAt;
        if (view.CancelReason is { } cancelReason) ticket.CancelReason = cancelReason;
        if (view.MatchInfo is { } match) ticket.MatchInfo = match.ToMatchInfo();
        return ticket;
    }

    public static MatchInfo ToMatchInfo(this Service.MatchmakingModule.Types.MatchInfo match)
    {
        var info = new MatchInfo
        {
            Id = match.Id.ToString("D"),
            QueueId = match.QueueId,
            CreatedAt = match.CreatedAt,
            Status = match.Status switch
            {
                RedisMatchStatus.Waiting => MatchStatus.Waiting,
                RedisMatchStatus.Ready => MatchStatus.Ready,
                RedisMatchStatus.Starting => MatchStatus.Starting,
                RedisMatchStatus.InProgress => MatchStatus.InProgress,
                RedisMatchStatus.Completed => MatchStatus.Completed,
                RedisMatchStatus.Cancelled => MatchStatus.Cancelled,
                _ => MatchStatus.Unspecified
            }
        };
        if (match.ConfirmDeadlineAt is { } confirmDeadline) info.ConfirmDeadline = confirmDeadline;
        if (match.ReadyAt is { } readyAt) info.ReadyAt = readyAt;
        if (match.StartDeadlineAt is { } startDeadline) info.StartDeadlineAt = startDeadline;
        if (match.StartedAt is { } startedAt) info.StartedAt = startedAt;
        if (match.CompleteDeadlineAt is { } completeDeadline) info.CompleteDeadlineAt = completeDeadline;
        if (match.CompletedAt is { } completedAt) info.CompletedAt = completedAt;
        if (match.CancelledAt is { } cancelledAt) info.CancelledAt = cancelledAt;
        if (match.CancelReason is { } cancelReason) info.CancelReason = cancelReason;
        if (match.JoinDeadlineAt is { } joinDeadline) info.JoinDeadlineAt = joinDeadline;
        if (match.GameServerIp is { } ip) info.GameServerIp = ip;
        if (match.GameServerPort is { } port) info.GameServerPort = port;
        if (match.ConnectToken is { } token) info.ConnectToken = token;
        return info;
    }
}

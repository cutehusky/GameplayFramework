using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Service;
using Service.MatchmakingModule.Services;
using Service.MatchmakingModule.Types;
using Service.PlayerModule.Services;

namespace GrcpAPI.Services;

// gRPC version of REST /matchmaking and /matchmake. Same services and checks; see MatchmakingEndpoints.
[Authorize]
public sealed class MatchmakingGrpcService(
    MatchmakingService service,
    PlayerService players,
    ConnectionTokenService tokens) : Matchmaking.MatchmakingBase
{
    public override async Task<EnqueueReply> Enqueue(EnqueueRequest request, ServerCallContext context)
    {
        var playerId = await PlayerIdAsync(context);
        var ticketId = await service.EnqueueAsync(playerId, new Dictionary<string, string>(request.MatchData),
            context.CancellationToken);
        return new EnqueueReply { TicketId = ticketId.ToString("D") };
    }

    public override async Task<Ticket> GetTicket(TicketRequest request, ServerCallContext context)
    {
        var ticketId = GrpcCalls.ParseId(request.TicketId, "ticket_id");
        var playerId = await PlayerIdAsync(context);
        return ToTicket(await service.PollTicketAsync(playerId, ticketId, tokens, context.CancellationToken));
    }

    public override async Task<Ticket> ConfirmTicket(TicketRequest request, ServerCallContext context)
    {
        var ticketId = GrpcCalls.ParseId(request.TicketId, "ticket_id");
        var playerId = await PlayerIdAsync(context);
        await service.ConfirmTicketAsync(playerId, ticketId, context.CancellationToken);
        return ToTicket(await service.PollTicketAsync(playerId, ticketId, tokens, context.CancellationToken));
    }

    public override async Task<Ticket> CancelTicket(TicketRequest request, ServerCallContext context)
    {
        var ticketId = GrpcCalls.ParseId(request.TicketId, "ticket_id");
        var playerId = await PlayerIdAsync(context);
        await service.CancelTicketAsync(playerId, ticketId, context.CancellationToken);
        return ToTicket(await service.PollTicketAsync(playerId, ticketId, tokens, context.CancellationToken));
    }

    private Task<Guid> PlayerIdAsync(ServerCallContext context) =>
        players.GetRequiredPlayerIdAsync(GrpcCalls.AuthId(context), context.CancellationToken);

    private static Ticket ToTicket(MatchmakingTicket view)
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
        if (view.MatchInfo is { } match) ticket.MatchInfo = ToMatchInfo(match);
        return ticket;
    }

    private static MatchInfo ToMatchInfo(Service.MatchmakingModule.Types.MatchInfo match)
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

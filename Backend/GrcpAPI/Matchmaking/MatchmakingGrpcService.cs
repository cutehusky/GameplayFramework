using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Service;
using Service.MatchmakingModule.Services;
using GrcpAPI.Matchmaking.Dtos;
using GrcpAPI.Matchmaking.Views;
using GrcpAPI.Services;
using Service.PlayerModule.Services;

namespace GrcpAPI.Matchmaking;

// gRPC version of REST /matchmaking and /matchmake. Same services and checks; see MatchmakingEndpoints.
[Authorize]
public sealed class MatchmakingGrpcService(
    MatchmakingService service,
    PlayerService players,
    ConnectionTokenService tokens) : Dtos.Matchmaking.MatchmakingBase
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
        return (await service.PollTicketAsync(playerId, ticketId, tokens, context.CancellationToken)).ToTicket();
    }

    public override async Task<Ticket> ConfirmTicket(TicketRequest request, ServerCallContext context)
    {
        var ticketId = GrpcCalls.ParseId(request.TicketId, "ticket_id");
        var playerId = await PlayerIdAsync(context);
        await service.ConfirmTicketAsync(playerId, ticketId, context.CancellationToken);
        return (await service.PollTicketAsync(playerId, ticketId, tokens, context.CancellationToken)).ToTicket();
    }

    public override async Task<Ticket> CancelTicket(TicketRequest request, ServerCallContext context)
    {
        var ticketId = GrpcCalls.ParseId(request.TicketId, "ticket_id");
        var playerId = await PlayerIdAsync(context);
        await service.CancelTicketAsync(playerId, ticketId, context.CancellationToken);
        return (await service.PollTicketAsync(playerId, ticketId, tokens, context.CancellationToken)).ToTicket();
    }

    private Task<Guid> PlayerIdAsync(ServerCallContext context) =>
        players.GetRequiredActivePlayerIdAsync(GrpcCalls.AuthId(context), context.CancellationToken);
}

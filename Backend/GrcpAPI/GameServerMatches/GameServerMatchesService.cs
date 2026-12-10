using System.Text.Json;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using GrcpAPI.GameServerMatches.Dtos;
using GrcpAPI.Services;
using Service.GameServerModule.Services;
using Service.MatchmakingModule.Services;

namespace GrcpAPI.GameServerMatches;

// gRPC version of the REST /matches/{matchId}/... game server callbacks; see GameServerMatchEndpoints.
// Authenticated per call with the match's server key ("authorization: Bearer <MATCH_SERVER_KEY>"), not a player JWT.
public sealed class GameServerMatchesService(
    MatchLifecycleService service,
    GameServerHeartbeatStore heartbeats) : Dtos.GameServerMatches.GameServerMatchesBase
{
    public override async Task<FinalizeReply> Finalize(FinalizeRequest request, ServerCallContext context)
    {
        var callbackKey = GrpcCalls.CallbackKey(context);
        var matchId = GrpcCalls.ParseId(request.MatchId, "match_id");
        var joined = request.JoinedPlayerIds.Select(id => GrpcCalls.ParseId(id, "joined_player_ids")).ToArray();
        var status = await service.FinalizeAsync(matchId, callbackKey, joined, context.CancellationToken);
        return new FinalizeReply { Status = status.ToString().ToLowerInvariant() };
    }

    public override async Task<Empty> JoinPlayer(JoinPlayerRequest request, ServerCallContext context)
    {
        var callbackKey = GrpcCalls.CallbackKey(context);
        await service.JoinAsync(GrpcCalls.ParseId(request.MatchId, "match_id"),
            GrpcCalls.ParseId(request.PlayerId, "player_id"), callbackKey, context.CancellationToken);
        return new Empty();
    }

    public override async Task<Empty> LeavePlayer(LeavePlayerRequest request, ServerCallContext context)
    {
        var callbackKey = GrpcCalls.CallbackKey(context);
        await service.LeaveAsync(GrpcCalls.ParseId(request.MatchId, "match_id"),
            GrpcCalls.ParseId(request.PlayerId, "player_id"), callbackKey,
            string.IsNullOrEmpty(request.Reason) ? null : request.Reason, context.CancellationToken);
        return new Empty();
    }

    public override async Task<Empty> Complete(CompleteRequest request, ServerCallContext context)
    {
        var callbackKey = GrpcCalls.CallbackKey(context);
        var matchId = GrpcCalls.ParseId(request.MatchId, "match_id");
        // Like REST, results must be present but may be null.
        if (request.Results is null)
            throw new RpcException(new Status(StatusCode.InvalidArgument, "results is required (it may be a null value)."));
        using var results = JsonDocument.Parse(JsonFormatter.Default.Format(request.Results));
        await service.CompleteAsync(matchId, callbackKey, results.RootElement, context.CancellationToken);
        return new Empty();
    }

    // Force-cancel from the Unity server before it exits on a crash path, unexpected shutdown or unrecoverable error.
    public override async Task<Empty> Cancel(CancelRequest request, ServerCallContext context)
    {
        var callbackKey = GrpcCalls.CallbackKey(context);
        await service.CancelAsync(GrpcCalls.ParseId(request.MatchId, "match_id"), callbackKey,
            request.Reason, context.CancellationToken);
        return new Empty();
    }

    public override async Task<Empty> Heartbeat(HeartbeatRequest request, ServerCallContext context)
    {
        var callbackKey = GrpcCalls.CallbackKey(context);
        var matchId = GrpcCalls.ParseId(request.MatchId, "match_id");
        var serverId = GrpcCalls.ParseId(request.ServerId, "server_id");
        if (!await heartbeats.RecordAsync(matchId, serverId, callbackKey, context.CancellationToken))
            throw new RpcException(new Status(StatusCode.Unauthenticated, "Invalid game server credential for this match."));
        return new Empty();
    }
}

using System.Security.Claims;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using GrcpAPI.Players.Dtos;
using GrcpAPI.Players.Views;
using GrcpAPI.Services;
using Service.PlayerModule.Services;

namespace GrcpAPI.Players;

// gRPC version of REST /players.
[Authorize]
public sealed class PlayersService(PlayerService playerService) : Dtos.Players.PlayersBase
{
    public override async Task<PlayerReply> InitializePlayer(
        InitializePlayerRequest request, 
        ServerCallContext context)
    {
        var name = context.GetHttpContext().User.FindFirstValue("name")?.Trim();
        var player = await playerService.InitializePlayerAsync(GrpcCalls.AuthId(context), name, context.CancellationToken);
        return player.ToReply();
    }

    public override async Task<PlayerReply> GetMe(GetMeRequest request, ServerCallContext context)
    {
        // The JWT subject is the auth id; Player.Id is the gameplay id used by matchmaking.
        var player = await playerService.GetRequiredPlayerAsync(GrpcCalls.AuthId(context), context.CancellationToken)
            ?? throw new RpcException(new Status(StatusCode.NotFound, "The player profile is not initialized."));
        return player.ToReply();
    }
}

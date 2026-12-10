using System.Security.Claims;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Service.PlayerModule.Repositories;

namespace GrcpAPI.Services;

// gRPC version of REST /players.
[Authorize]
public sealed class PlayersService(IPlayerRepository players) : Players.PlayersBase
{
    public override async Task<PlayerReply> InitializePlayer(InitializePlayerRequest request, ServerCallContext context)
    {
        var name = context.GetHttpContext().User.FindFirstValue("name")?.Trim();
        var player = await players.InitializeAsync(GrpcCalls.AuthId(context), name, context.CancellationToken);
        return new PlayerReply { Id = player.Id.ToString("D"), Name = player.Name };
    }

    public override async Task<PlayerReply> GetMe(GetMeRequest request, ServerCallContext context)
    {
        // The JWT subject is the auth id; Player.Id is the gameplay id used by matchmaking.
        var player = await players.FindByAuthIdAsync(GrpcCalls.AuthId(context), context.CancellationToken)
            ?? throw new RpcException(new Status(StatusCode.NotFound, "The player profile is not initialized."));
        return new PlayerReply { Id = player.Id.ToString("D"), Name = player.Name };
    }
}

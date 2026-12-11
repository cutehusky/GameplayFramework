using System.Security.Claims;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using GrcpAPI.Players.Dtos;
using GrcpAPI.Players.Views;
using GrcpAPI.Services;
using Service.PlayerModule.Models;
using Service.PlayerModule.Policies;
using Service.PlayerModule.Services;

namespace GrcpAPI.Players;

// gRPC version of REST /players.
[Authorize]
public sealed class PlayersService(PlayerService playerService, IUserProfilePolicy profilePolicy)
    : Dtos.Players.PlayersBase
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

    public override async Task<PlayerReply> UpdateMe(UpdateMeRequest request, ServerCallContext context)
    {
        var player = await playerService.UpdateProfileAsync(GrpcCalls.AuthId(context),
            request.HasName ? request.Name : null,
            request.HasAvatarId ? request.AvatarId : null,
            request.HasBackgroundId ? request.BackgroundId : null,
            context.CancellationToken);
        return player.ToReply();
    }

    public override async Task<AppearancesReply> GetAppearances(GetAppearancesRequest request, ServerCallContext context)
    {
        var player = await playerService.GetRequiredPlayerAsync(GrpcCalls.AuthId(context), context.CancellationToken);
        var reply = new AppearancesReply
        {
            DefaultAvatar = profilePolicy.DefaultAvatar,
            DefaultBackground = profilePolicy.DefaultBackground,
            NameMinLength = PlayerModelLimits.NameMinLength,
            NameMaxLength = PlayerModelLimits.NameMaxLength
        };
        reply.Avatars.AddRange(profilePolicy.GetAllAvatars(player.Id));
        reply.Backgrounds.AddRange(profilePolicy.GetAllBackgrounds(player.Id));
        return reply;
    }

    public override async Task<PlayerReply> GetPlayer(GetPlayerRequest request, ServerCallContext context)
    {
        var playerId = GrpcCalls.ParseId(request.PlayerId, "player_id");
        var player = await playerService.GetRequiredPlayerAsync(playerId, context.CancellationToken);
        return player.ToReply();
    }

    public override async Task<PlayerSearchList> SearchPlayers(SearchPlayersRequest request, ServerCallContext context)
    {
        var page = await playerService.SearchPlayersAsync(GrpcCalls.AuthId(context), request.Query,
            request.Cursor, request.Limit, context.CancellationToken);
        var reply = new PlayerSearchList { NextCursor = page.NextCursor ?? string.Empty };
        reply.Players.AddRange(page.Items.Select(item =>
            new PlayerSearchResult { Player = item.Player.ToReply(), IsFriend = item.IsFriend }));
        return reply;
    }
}

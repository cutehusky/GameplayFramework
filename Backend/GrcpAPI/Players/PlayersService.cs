using System.Security.Claims;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using GrcpAPI.Players.Dtos;
using GrcpAPI.Players.Views;
using GrcpAPI.Services;
using Service.PlayerModule.Dtos;
using Service.PlayerModule.Models;
using Service.PlayerModule.Policies;
using Service.PlayerModule.Services;
using Service.PlayerModule.Views;

namespace GrcpAPI.Players;

// gRPC version of REST /players.
[Authorize]
public sealed class PlayersService(PlayerService playerService, IUserProfilePolicy profilePolicy)
    : Dtos.Players.PlayersBase
{
    public override async Task<PlayerProfileReply> InitializePlayer(
        InitializePlayerRequest request, 
        ServerCallContext context)
    {
        var name = context.GetHttpContext().User.FindFirstValue("name")?.Trim();
        var player = await playerService.InitializePlayerAsync(GrpcCalls.AuthId(context), name, context.CancellationToken);
        return player.ToReply();
    }

    public override async Task<PlayerProfileReply> GetMyProfile(GetMyProfileRequest request, ServerCallContext context)
    {
        // The JWT subject is the auth id; Player.Id is the gameplay id used by matchmaking.
        var player = await playerService.GetRequiredPlayerAsync(GrpcCalls.AuthId(context), context.CancellationToken);
        return player.ToReply();
    }

    public override async Task<Empty> UpdateMyProfile(UpdateMyProfileRequest request, ServerCallContext context)
    {
        var update = new UpdatePlayerProfiles(
            request.HasName ? request.Name : null,
            request.HasAvatarId ? request.AvatarId : null,
            request.HasBackgroundId ? request.BackgroundId : null);
        await playerService.UpdateProfileAsync(GrpcCalls.AuthId(context), update, context.CancellationToken);
        return new Empty();
    }

    public override async Task<PlayerSettingsReply> GetMySettings(GetMySettingsRequest request, ServerCallContext context)
    {
        var settings = await playerService.GetSettingsAsync(GrpcCalls.AuthId(context), context.CancellationToken);
        return settings.ToReply();
    }

    public override async Task<Empty> UpdateMySettings(UpdateMySettingsRequest request,
        ServerCallContext context)
    {
        var update = new UpdatePlayerSettings(
            request.HasCanReceiveFriendRequests ? request.CanReceiveFriendRequests : null,
            request.HasCanReceiveMessagesFromNonFriends ? request.CanReceiveMessagesFromNonFriends : null,
            request.HasCanJoinToIndividualGroupChatRooms ? request.CanJoinToIndividualGroupChatRooms : null,
            request.HasCanReceiveGroupInvites ? request.CanReceiveGroupInvites : null,
            request.HasCanOtherPlayersSeeFriends ? request.CanOtherPlayersSeeFriends : null);
        await playerService.UpdateSettingsAsync(GrpcCalls.AuthId(context), update, context.CancellationToken);
        return new Empty();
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

    public override async Task<PlayerProfileReply> GetPlayerProfile(GetPlayerProfileRequest request, ServerCallContext context)
    {
        var playerId = GrpcCalls.ParseId(request.PlayerId, "player_id");
        var player = await playerService.GetRequiredPlayerAsync(playerId, context.CancellationToken);
        return player.ToReply();
    }

    public override async Task<GetPlayersReply> GetPlayers(GetPlayersRequest request, ServerCallContext context)
    {
        var ids = request.PlayerIds.Select(id => GrpcCalls.ParseId(id, "player_ids")).ToArray();
        var players = await playerService.GetPlayersAsync(GrpcCalls.AuthId(context), ids, context.CancellationToken);
        var reply = new GetPlayersReply();
        reply.Players.AddRange(players.Select(item => item.ToSearchResult()));
        return reply;
    }

    public override async Task<PlayerSearchList> SearchPlayers(SearchPlayersRequest request, ServerCallContext context)
    {
        var status = request.Status switch
        {
            PlayerStatusFilter.Active => PlayerStatus.Active,
            PlayerStatusFilter.Banned => PlayerStatus.Banned,
            _ => throw new RpcException(new Status(StatusCode.InvalidArgument, "Invalid player status."))
        };
        var page = await playerService.SearchPlayersAsync(GrpcCalls.AuthId(context), request.Query,
            request.Cursor, request.Limit, context.CancellationToken, status);
        var reply = new PlayerSearchList { NextCursor = page.NextCursor ?? string.Empty };
        reply.Players.AddRange(page.Items.Select(item => item.ToSearchResult()));
        return reply;
    }
}

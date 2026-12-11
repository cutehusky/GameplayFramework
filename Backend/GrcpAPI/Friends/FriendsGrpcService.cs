using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Service.PlayerModule.Services;
using GrcpAPI.Friends.Dtos;
using GrcpAPI.Friends.Views;
using GrcpAPI.Services;
using Service.Shared;
using Service.SocialModule.Services;

namespace GrcpAPI.Friends;

// gRPC version of REST /friends, /blocks and /players/{id}/friends. Same services and checks; see FriendEndpoints.
[Authorize]
public sealed class FriendsGrpcService(FriendService friends, PlayerService players) : Dtos.Friends.FriendsBase
{
    private static readonly Empty Done = new();

    public override async Task<SendFriendRequestReply> SendFriendRequest(SendFriendRequestRequest request,
        ServerCallContext context)
    {
        var receiverId = GrpcCalls.ParseId(request.ReceiverId, "receiver_id");
        var playerId = await PlayerIdAsync(context);
        var requestId = await friends.CreateFriendRequestAsync(playerId, receiverId,
            request.HasMessage ? request.Message : null, context.CancellationToken);
        return new SendFriendRequestReply { RequestId = requestId.ToString("D") };
    }

    public override async Task<ListFriendRequestsReply> ListFriendRequests(ListFriendRequestsRequest request,
        ServerCallContext context)
    {
        var filter = FriendQuery.ParseFilter(request.Status);
        var direction = FriendQuery.ParseDirection(request.Direction);
        var playerId = await PlayerIdAsync(context);
        var page = await friends.GetSelfFriendRequestsAsync(playerId, filter, direction,
            SortOrder.Parse<FriendRequestSort>(request.Sort), request.Cursor,
            request.Limit, context.CancellationToken);
        var reply = new ListFriendRequestsReply { NextCursor = page.NextCursor ?? string.Empty };
        reply.Requests.AddRange(page.Items.Select(item => item.ToInfo()));
        return reply;
    }

    public override async Task<Empty> AcceptFriendRequest(FriendRequestIdRequest request, ServerCallContext context)
    {
        var requestId = GrpcCalls.ParseId(request.RequestId, "request_id");
        await friends.AcceptFriendRequestAsync(await PlayerIdAsync(context), requestId, context.CancellationToken);
        return Done;
    }

    public override async Task<Empty> RejectFriendRequest(FriendRequestIdRequest request, ServerCallContext context)
    {
        var requestId = GrpcCalls.ParseId(request.RequestId, "request_id");
        await friends.RejectFriendRequestAsync(await PlayerIdAsync(context), requestId, context.CancellationToken);
        return Done;
    }

    public override async Task<Empty> CancelFriendRequest(FriendRequestIdRequest request, ServerCallContext context)
    {
        var requestId = GrpcCalls.ParseId(request.RequestId, "request_id");
        await friends.CancelFriendRequestAsync(await PlayerIdAsync(context), requestId, context.CancellationToken);
        return Done;
    }

    public override async Task<ListFriendsReply> ListFriends(ListFriendsRequest request, ServerCallContext context)
    {
        Guid? targetId = string.IsNullOrEmpty(request.PlayerId) ? null : GrpcCalls.ParseId(request.PlayerId, "player_id");
        var sort = SortOrder.Parse<FriendSort>(request.Sort);
        var playerId = await PlayerIdAsync(context);
        var owner = targetId ?? playerId;
        // Notes are private: only the caller's own list carries them.
        var ownList = targetId is null;
        var page = targetId is { } target
            ? await friends.GetFriendsByPlayerIdAsync(playerId, target, sort, request.Cursor, request.Limit,
                context.CancellationToken)
            : await friends.GetSelfFriendsAsync(playerId, sort, request.Cursor, request.Limit,
                context.CancellationToken);

        var reply = new ListFriendsReply { NextCursor = page.NextCursor ?? string.Empty };
        reply.Friends.AddRange(page.Items.Select(friend => friend.ToInfo(owner, ownList)));
        return reply;
    }

    public override async Task<Empty> RemoveFriend(RemoveFriendRequest request, ServerCallContext context)
    {
        var friendId = GrpcCalls.ParseId(request.FriendId, "friend_id");
        await friends.RemoveFriendAsync(await PlayerIdAsync(context), friendId, context.CancellationToken);
        return Done;
    }

    public override async Task<Empty> SetFriendNote(SetFriendNoteRequest request, ServerCallContext context)
    {
        var friendId = GrpcCalls.ParseId(request.FriendId, "friend_id");
        await friends.SetFriendNoteAsync(await PlayerIdAsync(context), friendId, request.Note,
            context.CancellationToken);
        return Done;
    }

    public override async Task<ListBlockedPlayersReply> ListBlockedPlayers(ListBlockedPlayersRequest request,
        ServerCallContext context)
    {
        var sort = SortOrder.Parse<BlockSort>(request.Sort);
        var page = await friends.GetBlacklistAsync(await PlayerIdAsync(context), sort, request.Cursor, request.Limit,
            context.CancellationToken);
        var reply = new ListBlockedPlayersReply { NextCursor = page.NextCursor ?? string.Empty };
        reply.Players.AddRange(page.Items.Select(entry => entry.ToInfo()));
        return reply;
    }

    public override async Task<Empty> BlockPlayer(BlockPlayerRequest request, ServerCallContext context)
    {
        var blockedId = GrpcCalls.ParseId(request.PlayerId, "player_id");
        await friends.AddBlacklistEntryAsync(await PlayerIdAsync(context), blockedId, context.CancellationToken);
        return Done;
    }

    public override async Task<Empty> UnblockPlayer(UnblockPlayerRequest request, ServerCallContext context)
    {
        var blockedId = GrpcCalls.ParseId(request.PlayerId, "player_id");
        await friends.RemoveBlacklistEntryAsync(await PlayerIdAsync(context), blockedId, context.CancellationToken);
        return Done;
    }

    // Player.Id of the caller; NOT_FOUND before InitializePlayer, PERMISSION_DENIED when banned.
    private Task<Guid> PlayerIdAsync(ServerCallContext context) =>
        players.GetRequiredActivePlayerIdAsync(GrpcCalls.AuthId(context), context.CancellationToken);
}

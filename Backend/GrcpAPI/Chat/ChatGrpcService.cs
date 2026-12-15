using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using GrcpAPI.Chat.Dtos;
using GrcpAPI.Chat.Views;
using GrcpAPI.Services;
using Microsoft.AspNetCore.Authorization;
using Service;
using Service.ChatModule.Models;
using Service.ChatModule.Services;
using Service.PlayerModule.Services;

namespace GrcpAPI.Chat;

// gRPC version of REST /chat. Same service and checks; see ChatEndpoints.
[Authorize]
public sealed class ChatGrpcService(ChatService chat, PlayerService players) : Dtos.Chat.ChatBase
{
    private static readonly Empty Done = new();

    public override async Task<RoomList> ListRooms(ListRoomsRequest request, ServerCallContext context)
    {
        var playerId = await PlayerIdAsync(context);
        var page = await chat.GetJoinedChatRoomsAsync(playerId, request.Cursor, request.Limit,
            context.CancellationToken);
        var reply = new RoomList { NextCursor = page.NextCursor ?? string.Empty };
        reply.Rooms.AddRange(page.Items.Select(room => room.ToInfo(playerId)));
        return reply;
    }

    public override async Task<RoomInfo> GetRoom(RoomIdRequest request, ServerCallContext context)
    {
        var roomId = GrpcCalls.ParseId(request.RoomId, "room_id");
        var playerId = await PlayerIdAsync(context);
        var room = await chat.GetChatRoomAsync(playerId, roomId, context.CancellationToken);
        return room.ToInfo(playerId);
    }

    public override async Task<RoomInfo> GetDirectRoom(GetDirectRoomRequest request, ServerCallContext context)
    {
        var targetId = GrpcCalls.ParseId(request.PlayerId, "player_id");
        var playerId = await PlayerIdAsync(context);
        var room = await chat.GetDirectMessageRoomAsync(playerId, targetId, context.CancellationToken);
        return room.ToInfo(playerId);
    }

    public override async Task<RoomInfo> GetGroupRoom(GetGroupRoomRequest request, ServerCallContext context)
    {
        var groupId = GrpcCalls.ParseId(request.GroupId, "group_id");
        var playerId = await PlayerIdAsync(context);
        var room = await chat.GetGroupRoomAsync(playerId, groupId, context.CancellationToken);
        return room.ToInfo(playerId);
    }

    public override async Task<OpenDirectRoomReply> OpenDirectRoom(OpenDirectRoomRequest request,
        ServerCallContext context)
    {
        var targetId = GrpcCalls.ParseId(request.PlayerId, "player_id");
        var (roomId, created) = await chat.CreateDirectMessageRoomAsync(await PlayerIdAsync(context), targetId,
            context.CancellationToken);
        return new OpenDirectRoomReply { RoomId = roomId.ToString("D"), Created = created };
    }

    public override async Task<MessageList> ListMessages(ListMessagesRequest request, ServerCallContext context)
    {
        var roomId = GrpcCalls.ParseId(request.RoomId, "room_id");
        var page = await chat.GetChatMessagesAsync(await PlayerIdAsync(context), roomId, request.Cursor,
            request.Limit, context.CancellationToken, request.Forward);
        var reply = new MessageList { NextCursor = page.NextCursor ?? string.Empty };
        reply.Messages.AddRange(page.Items.Select(message => message.ToInfo()));
        return reply;
    }

    public override async Task<Empty> SetSeen(SetSeenRequest request, ServerCallContext context)
    {
        var roomId = GrpcCalls.ParseId(request.RoomId, "room_id");
        await chat.SetSeenAsync(await PlayerIdAsync(context), roomId, request.SeqId, context.CancellationToken);
        return Done;
    }

    public override async Task<MessageList> GetMessages(GetMessagesRequest request, ServerCallContext context)
    {
        var messages = await chat.BatchGetChatMessagesByIdsAsync(await PlayerIdAsync(context),
            GrpcCalls.ParseId(request.RoomId, "room_id"),
            request.MessageIds.Select(id => GrpcCalls.ParseId(id, "message_ids")).ToList(), context.CancellationToken);
        var reply = new MessageList();
        reply.Messages.AddRange(messages.Select(message => message.ToInfo()));
        return reply;
    }

    public override async Task<ReactionList> GetReactions(GetMessagesRequest request, ServerCallContext context)
    {
        var groups = await chat.GetReactionsAsync(await PlayerIdAsync(context),
            GrpcCalls.ParseId(request.RoomId, "room_id"),
            request.MessageIds.Select(id => GrpcCalls.ParseId(id, "message_ids")).ToList(), context.CancellationToken);
        var reply = new ReactionList();
        foreach (var group in groups)
        {
            var item = new ReactionGroup { MessageId = group.MessageId.ToString("D") };
            item.Reactions.AddRange(group.Reactions.Select(r => new PlayerReaction
            {
                PlayerId = r.PlayerId.ToString("D"), Reaction = r.Reaction, Timestamp = Timestamps.UnixMs(r.Timestamp),
            }));
            reply.Items.Add(item);
        }
        return reply;
    }

    public override async Task<Empty> AddReaction(ReactionRequest request, ServerCallContext context)
    {
        await chat.AddReactionAsync(await PlayerIdAsync(context), GrpcCalls.ParseId(request.RoomId, "room_id"),
            GrpcCalls.ParseId(request.MessageId, "message_id"), request.Reaction, context.CancellationToken);
        return Done;
    }

    public override async Task<Empty> RemoveReaction(ReactionRequest request, ServerCallContext context)
    {
        await chat.RemoveReactionAsync(await PlayerIdAsync(context), GrpcCalls.ParseId(request.RoomId, "room_id"),
            GrpcCalls.ParseId(request.MessageId, "message_id"), request.Reaction, context.CancellationToken);
        return Done;
    }

    public override async Task Listen(Empty request, IServerStreamWriter<RoomEvent> stream,
        ServerCallContext context)
    {
        var playerId = await PlayerIdAsync(context);
        await foreach (var update in chat.ListenAsync(playerId, context.CancellationToken))
        {
            var roomEvent = new RoomEvent
            {
                Kind = update.Kind,
                RoomId = update.RoomId?.ToString("D") ?? string.Empty,
                MessageId = update.MessageId?.ToString("D") ?? string.Empty,
                Message = update.Message?.ToInfo(update.SenderName),
                LastSeqId = update.LastSeqId ?? 0,
                GroupId = update.GroupId?.ToString("D") ?? string.Empty,
            };
            if (update.ReactionSeqId is { } seq) roomEvent.ReactionSeqId = seq;
            if (update.LastReactionMutationSeqId is { } latest) roomEvent.LastReactionMutationSeqId = latest;
            if (update.LastMessageMutationSeqId is { } mutations) roomEvent.LastMessageMutationSeqId = mutations;
            await stream.WriteAsync(roomEvent);
        }
    }

    public override async Task<SendMessageReply> SendMessage(SendMessageRequest request, ServerCallContext context)
    {
        var roomId = GrpcCalls.ParseId(request.RoomId, "room_id");
        var contentType = ParseContentType(request.ContentType);
        var sent = await chat.SendMessageAsync(await PlayerIdAsync(context), roomId, contentType,
            request.Content, request.HasReplyToMsgId ? GrpcCalls.ParseId(request.ReplyToMsgId, "reply_to_msg_id") : null,
            context.CancellationToken);
        var reply = new SendMessageReply { Id = sent.Id.ToString("D"), SentAt = Timestamps.UnixMs(sent.Timestamp), SeqId = sent.SeqId };
        if (sent.ReplyToMsgId is { } id) reply.ReplyToMsgId = id.ToString("D");
        return reply;
    }

    public override async Task<EditMessageReply> EditMessage(EditMessageRequest request, ServerCallContext context)
    {
        var roomId = GrpcCalls.ParseId(request.RoomId, "room_id");
        var messageId = GrpcCalls.ParseId(request.MessageId, "message_id");
        var edited = await chat.EditMessageAsync(await PlayerIdAsync(context), roomId, messageId,
            MessageContentType.Text, request.Content, context.CancellationToken);
        return new EditMessageReply
        {
            Id = edited.Id.ToString("D"), EditedAt = Timestamps.UnixMs(edited.EditedAt), MutationSeqId = edited.MutationSeqId
        };
    }

    public override async Task<Empty> ReportMessage(ReportMessageRequest request, ServerCallContext context)
    {
        await chat.ReportMessageAsync(GrpcCalls.AuthId(context), GrpcCalls.ParseId(request.RoomId, "room_id"),
            GrpcCalls.ParseId(request.MessageId, "message_id"), request.Reason, context.CancellationToken);
        return Done;
    }

    public override async Task<Empty> DeleteMessage(MessageIdRequest request, ServerCallContext context)
    {
        var roomId = GrpcCalls.ParseId(request.RoomId, "room_id");
        var messageId = GrpcCalls.ParseId(request.MessageId, "message_id");
        await chat.DeleteMessageAsync(await PlayerIdAsync(context), roomId, messageId, context.CancellationToken);
        return Done;
    }

    // Empty means text; INVALID_ARGUMENT otherwise.
    private static MessageContentType ParseContentType(string value) =>
        string.IsNullOrWhiteSpace(value)
            ? MessageContentType.Text
            : System.Enum.TryParse<MessageContentType>(value, ignoreCase: true, out var type) && System.Enum.IsDefined(type)
                ? type
                : throw new ServiceException(400, "content_type must be: text.");

    // Player.Id of the caller; NOT_FOUND before InitializePlayer, PERMISSION_DENIED when banned.
    private Task<Guid> PlayerIdAsync(ServerCallContext context) =>
        players.GetRequiredActivePlayerIdAsync(GrpcCalls.AuthId(context), context.CancellationToken);
}

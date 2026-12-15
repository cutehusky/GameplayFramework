using Service.ChatModule.Models;
using Service.ChatModule.Services;
using static RestfulAPI.Timestamps;

namespace RestfulAPI.Chat.Views;

// Response shapes of the chat endpoints. Timestamps are Unix milliseconds.

// Type: user or system (system messages have no sender). ContentType: text.
// A deleted message keeps its place in the history with Deleted = true and Content = null.
public sealed record ChatMessageView(
    Guid Id,
    Guid RoomId,
    long SeqId,
    long MutationSeqId,
    string Type,
    string ContentType,
    string? Content,
    Guid? SenderId,
    string? SenderName,
    long SentAt,
    long? EditedAt,
    long EditVersion,
    bool Deleted,
    Guid? ReplyToMsgId);

// Type: direct or group. Name: the other player's name (direct) or the group's name (group).
// PeerId: the other player of a direct room. Active is false while the two players of a direct room block
// each other: the history stays readable but nobody can post.
public sealed record ChatRoomView(
    Guid Id,
    string Type,
    string Name,
    Guid? PeerId,
    Guid? GroupId,
    bool Active,
    long CreatedAt,
    long LastActivityAt,
    ChatMessageView? LastMessage,
    long LastMessageSeqId,
    long LastSeenMessageSeqId);

internal static class ChatViews
{
    public static ChatMessageView ToView(this Message message, string? senderName = null) => new(
        message.Id,
        message.RoomId,
        message.SeqId,
        message.MutationSeqId,
        message.Type == MessageType.System ? "system" : "user",
        message.ContentType.ToString().ToLowerInvariant(),
        message.DeletedAt is null ? message.Content : null,
        message.SenderId,
        message.Sender?.Name ?? senderName,
        UnixMs(message.Timestamp),
        UnixMs(message.EditedAt),
        (message.EditedAt?.Ticks - DateTime.UnixEpoch.Ticks) / 10 ?? 0,
        message.DeletedAt is not null,
        message.ReplyToMessageId);

    // viewer: the caller, so a direct room is named after the other player.
    public static ChatRoomView ToView(this ChatRoomSummary summary, Guid viewer)
    {
        var room = summary.Room;
        if (room.Type == ChatRoomType.Group)
            return new ChatRoomView(room.Id, "group", room.Group?.Name ?? string.Empty, null, room.GroupId,
                room.DeactivatedAt is null, UnixMs(room.CreatedAt), UnixMs(room.LastActivityAt),
                summary.LastMessage?.ToView(), room.LastMessageSeqId, summary.LastSeenMessageSeqId);

        var peerIsSecond = room.PlayerId1 == viewer;
        var peer = peerIsSecond ? room.Player2 : room.Player1;
        // The last message of a direct room is from one of its two players.
        var lastSender = summary.LastMessage?.SenderId == room.PlayerId1 ? room.Player1 : room.Player2;
        return new ChatRoomView(room.Id, "direct", peer?.Name ?? string.Empty,
            peerIsSecond ? room.PlayerId2 : room.PlayerId1, null,
            room.DeactivatedAt is null, UnixMs(room.CreatedAt), UnixMs(room.LastActivityAt),
            summary.LastMessage?.ToView(lastSender?.Name), room.LastMessageSeqId, summary.LastSeenMessageSeqId);
    }
}

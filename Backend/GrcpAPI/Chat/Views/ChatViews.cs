using GrcpAPI.Chat.Dtos;
using Service.ChatModule.Models;
using Service.ChatModule.Services;
using static GrcpAPI.Timestamps;

namespace GrcpAPI.Chat.Views;

// Maps chat models to the reply messages of chat.proto (Dtos/chat.proto).
internal static class ChatViews
{
    public static MessageInfo ToInfo(this Message message, string? senderName = null)
    {
        var info = new MessageInfo
        {
            Id = message.Id.ToString("D"),
            RoomId = message.RoomId.ToString("D"),
            SeqId = message.SeqId,
            MutationSeqId = message.MutationSeqId,
            Type = message.Type == MessageType.System ? "system" : "user",
            ContentType = message.ContentType.ToString().ToLowerInvariant(),
            SentAt = UnixMs(message.Timestamp),
            Deleted = message.DeletedAt is not null,
            EditVersion = (message.EditedAt?.Ticks - DateTime.UnixEpoch.Ticks) / 10 ?? 0,
        };
        if (message.ReplyToMessageId is { } replyId) info.ReplyToMsgId = replyId.ToString("D");
        if (message.DeletedAt is null) info.Content = message.Content;
        if (message.SenderId is { } senderId) info.SenderId = senderId.ToString("D");
        if ((message.Sender?.Name ?? senderName) is { } name) info.SenderName = name;
        if (message.EditedAt is { } editedAt) info.EditedAt = UnixMs(editedAt);
        return info;
    }

    // viewer: the caller, so a direct room is named after the other player.
    public static RoomInfo ToInfo(this ChatRoomSummary summary, Guid viewer)
    {
        var room = summary.Room;
        var info = new RoomInfo
        {
            Id = room.Id.ToString("D"),
            Active = room.DeactivatedAt is null,
            CreatedAt = UnixMs(room.CreatedAt),
            LastActivityAt = UnixMs(room.LastActivityAt),
            LastSeenMessageSeqId = summary.LastSeenMessageSeqId,
            LastMessageSeqId = room.LastMessageSeqId,
        };
        if (room.Type == ChatRoomType.Group)
        {
            info.Type = "group";
            info.Name = room.Group?.Name ?? string.Empty;
            if (room.GroupId is { } groupId) info.GroupId = groupId.ToString("D");
            if (summary.LastMessage is { } last) info.LastMessage = last.ToInfo();
            return info;
        }

        var peerIsSecond = room.PlayerId1 == viewer;
        info.Type = "direct";
        info.Name = (peerIsSecond ? room.Player2 : room.Player1)?.Name ?? string.Empty;
        if ((peerIsSecond ? room.PlayerId2 : room.PlayerId1) is { } peerId) info.PeerId = peerId.ToString("D");
        if (summary.LastMessage is { } message)
        {
            // The last message of a direct room is from one of its two players.
            var sender = message.SenderId == room.PlayerId1 ? room.Player1 : room.Player2;
            info.LastMessage = message.ToInfo(sender?.Name);
        }
        return info;
    }
}

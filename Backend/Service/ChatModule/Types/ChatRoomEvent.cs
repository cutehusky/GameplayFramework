using System.Globalization;
using Service.ChatModule.Models;

namespace Service.ChatModule.Types;

public sealed record ChatRoomEvent(string Kind, Message? Message = null, int? LastSeqId = null,
    string? SenderName = null, Guid? PlayerId = null, Guid? GroupId = null);

internal sealed record ChatRoomSignal(string Kind, ChatMessageSnapshot? Message, int LastSeqId,
    Guid? PlayerId = null, Guid? GroupId = null)
{
    public const string MemberJoined = "member_joined";
    public const string MemberLeft = "member_left";
}

internal sealed record ChatMessageSnapshot(Guid Id, Guid RoomId, int SeqId, MessageType Type,
    MessageContentType ContentType, string? Content, Guid? SenderId, DateTime Timestamp,
    string? EditedAt, string? DeletedAt)
{
    public static ChatMessageSnapshot From(Guid roomId, Message message) => new(message.Id, roomId, message.SeqId,
        message.Type, message.ContentType, message.DeletedAt is null ? message.Content : null, message.SenderId,
        message.Timestamp, FormatTime(message.EditedAt), FormatTime(message.DeletedAt));

    public Message ToMessage() => new()
    {
        Id = Id, RoomId = RoomId, SeqId = SeqId, Type = Type, ContentType = ContentType,
        Content = Content ?? string.Empty, SenderId = SenderId, Timestamp = Timestamp,
        EditedAt = ParseTime(EditedAt), DeletedAt = ParseTime(DeletedAt),
    };

    // A fixed-width UTC format preserves edit order when compared in Lua.
    private static string? FormatTime(DateTime? value) => value?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static DateTime? ParseTime(string? value) => value is null ? null :
        DateTime.ParseExact(value, "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}

using Service;
using Service.ChatModule.Models;

namespace RestfulAPI.Chat.Dtos;

// Request bodies and parsing of the chat endpoints.

public record CreateDirectRoomBody(Guid PlayerId);

// ContentType: text (default). Content: 1-1024 characters.
public record SendMessageBody(string Content, string? ContentType, Guid? ReplyToMsgId = null);

public record SetSeenBody(long SeqId);
public record GetMessagesBody(List<Guid>? MessageIds);

public record ReactionBody(string Reaction);

public record EditMessageBody(string Content);

public record ReportMessageBody(string Reason);

internal static class ChatQuery
{
    // Null or empty means text. Throws 400 otherwise.
    public static MessageContentType ParseContentType(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? MessageContentType.Text
            : Enum.TryParse<MessageContentType>(value, ignoreCase: true, out var type) && Enum.IsDefined(type)
                ? type
                : throw new ServiceException(400, "contentType must be: text.");
}

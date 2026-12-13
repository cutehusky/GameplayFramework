using System.Globalization;
using System.Text;
using Service.ChatModule.Services;
using Service.ChatModule.Models;

namespace Service.ChatModule.Policies;

public class DefaultChatPolicy : IChatPolicy
{
    public Task CheckCreateDirectMessageChatRoomAsync(Guid userId, ChatRoomType type, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task CheckSendMessageAsync(Guid userId, Guid chatRoomId, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task ValidateReactionAsync(Guid playerId, Guid roomId, string reaction)
    {
        if (string.IsNullOrWhiteSpace(reaction) || reaction.Length > 64 ||
            StringInfo.GetNextTextElementLength(reaction) != reaction.Length ||
            !Rune.TryGetRuneAt(reaction, 0, out var first) ||
            (Rune.GetUnicodeCategory(first) != UnicodeCategory.OtherSymbol && !reaction.EndsWith('\u20e3')))
            throw new ChatException(400, "Choose a single reaction emoji.");
        return Task.CompletedTask;
    }

    public bool ValidateMessageContent(string content, MessageContentType contentType, out string? errorMessage)
    {
        errorMessage = !string.IsNullOrWhiteSpace(content) && content.Length <= ChatModelLimits.MessageMaxLength
            ? null
            : $"Message content must be non-empty and at most {ChatModelLimits.MessageMaxLength} characters long.";
        return errorMessage is null;
    }
}
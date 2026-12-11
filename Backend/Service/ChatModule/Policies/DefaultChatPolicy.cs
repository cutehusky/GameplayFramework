using Service.ChatModule.Models;

namespace Service.ChatModule.Policies;

public class DefaultChatPolicy : IChatPolicy
{
    public Task CheckCreateDirectMessageChatRoomAsync(Guid userId, ChatRoomType type, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task CheckSendMessageAsync(Guid userId, Guid chatRoomId, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public bool ValidateMessageContent(string content, MessageContentType contentType, out string? errorMessage)
    {
        errorMessage = !string.IsNullOrWhiteSpace(content) && content.Length <= ChatModelLimits.MessageMaxLength
            ? null
            : $"Message content must be non-empty and at most {ChatModelLimits.MessageMaxLength} characters long.";
        return errorMessage is null;
    }
}
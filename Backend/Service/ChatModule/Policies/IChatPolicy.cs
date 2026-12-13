using Service.ChatModule.Models;

namespace Service.ChatModule.Policies;

public interface IChatPolicy
{
    Task CheckCreateDirectMessageChatRoomAsync(Guid userId, ChatRoomType type, CancellationToken cancellationToken);
    
    Task CheckSendMessageAsync(Guid userId, Guid chatRoomId, CancellationToken cancellationToken);
    
    Task ValidateReactionAsync(Guid playerId, Guid roomId, string reaction);

    bool ValidateMessageContent(string content, MessageContentType contentType, out string? errorMessage);
}
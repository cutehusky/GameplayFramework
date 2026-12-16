using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Utils;

namespace Frameworks.Scripts.Core.Chat
{
    public interface IChatApi
    {
        UniTask<PageResult<ChatRoomInfo>> ListRoomsAsync(string cursor = null, int limit = 0,
            CancellationToken cancellationToken = default);

        UniTask<ChatRoomInfo> GetRoomAsync(string roomId,
            CancellationToken cancellationToken = default);

        UniTask<string> OpenDirectRoomAsync(string playerId,
            CancellationToken cancellationToken = default);

        UniTask<ChatRoomInfo> GetDirectRoomAsync(string playerId,
            CancellationToken cancellationToken = default);

        UniTask<ChatRoomInfo> GetGroupRoomAsync(string groupId,
            CancellationToken cancellationToken = default);

        UniTask<PageResult<ChatMessageInfo>> ListMessagesAsync(string roomId,
            string cursor = null, int limit = 0, CancellationToken cancellationToken = default);

        UniTask<PageResult<ChatMessageInfo>> CatchUpMessagesAsync(string roomId, long seqId,
            CancellationToken token);

        UniTask ListenAsync(Action<ChatRoomEventInfo> onEvent, CancellationToken token);

        UniTask<MessageReactions[]> GetReactionsAsync(string roomId, string[] messageIds,
            CancellationToken token);

        UniTask SetSeenAsync(string roomId, long seqId, CancellationToken token);

        UniTask ReportMessageAsync(string roomId, string messageId, string reason, CancellationToken token);

        UniTask AddReactionAsync(string roomId, string messageId, string reaction, CancellationToken token);

        UniTask RemoveReactionAsync(string roomId, string messageId, string reaction, CancellationToken token);

        UniTask<ChatMessageInfo[]> GetMessagesAsync(string roomId, string[] messageIds,
            CancellationToken token);

        UniTask<ChatMessageSendResult> SendMessageAsync(string roomId, string content,
            CancellationToken cancellationToken = default, string replyToMsgId = null);

        UniTask<ChatMessageEditResult> EditMessageAsync(string roomId, string messageId,
            string content, CancellationToken cancellationToken = default);

        UniTask DeleteMessageAsync(string roomId, string messageId,
            CancellationToken cancellationToken = default);
    }
}

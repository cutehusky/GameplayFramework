using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Auth.Services;
using Frameworks.Scripts.Core.Profile;
using Frameworks.Scripts.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Frameworks.Scripts.Core.Chat
{
    // A chat message as returned by /chat. Timestamps are Unix milliseconds.
    public sealed class ChatMessageInfo
    {
        public string Id { get; set; }
        public string RoomId { get; set; }
        public long SeqId { get; set; }
        public string ReplyToMsgId { get; set; }
        // user or system (system messages have no sender).
        public string Type { get; set; }
        // text.
        public string ContentType { get; set; }
        // Null for deleted messages.
        public string Content { get; set; }
        public string SenderId { get; set; }
        [JsonIgnore] public string NoticePlayerId { get; set; }
        [JsonIgnore] internal string NoticeSuffix { get; set; }
        [JsonIgnore] public PlayerSearchResult Player { get; set; }
        [JsonIgnore] public string PlayerId => Type == "system" ? NoticePlayerId : SenderId;
        public string SenderName { get; set; }
        public long SentAt { get; set; }
        public long? EditedAt { get; set; }
        public long EditVersion { get; set; }
        public long MutationSeqId { get; set; }
        public bool Deleted { get; set; }
    }

    public sealed class PlayerReaction
    {
        public string PlayerId { get; set; }
        public string Reaction { get; set; }
        public long Timestamp { get; set; }
    }

    public sealed class MessageReactions
    {
        public string MessageId { get; set; }
        public PlayerReaction[] Reactions { get; set; }
    }

    public sealed class ChatRoomEventInfo
    {
        public string Kind { get; set; }
        public string RoomId { get; set; }
        public string GroupId { get; set; }
        public string MessageId { get; set; }
        public ChatMessageInfo Message { get; set; }
        public long? LastSeqId { get; set; }
        public long? ReactionSeqId { get; set; }
        public long? LastReactionMutationSeqId { get; set; }
        public long? LastMessageMutationSeqId { get; set; }
    }

    public sealed class ChatMessageSendResult
    {
        public string Id { get; set; }
        public long SentAt { get; set; }
        public long SeqId { get; set; }
        public string ReplyToMsgId { get; set; }
    }

    public sealed class ChatMessageEditResult
    {
        public string Id { get; set; }
        public long EditedAt { get; set; }
        public long MutationSeqId { get; set; }
    }

    // A chat room as seen by the signed-in player.
    public sealed class ChatRoomInfo
    {
        public string Id { get; set; }
        // direct or group.
        public string Type { get; set; }
        // The other player's name (direct) or the group's name (group).
        public string Name { get; set; }
        // The other player of a direct room.
        public string PeerId { get; set; }
        // The group of a group room.
        public string GroupId { get; set; }
        // False for a blocked direct chat or a group deleted while the chat was open.
        public bool Active { get; set; }
        public long CreatedAt { get; set; }
        public long LastActivityAt { get; set; }
        public long LastMessageSeqId { get; set; }
        [JsonIgnore] internal long PreviewMutationSeqId;
        public long LastSeenMessageSeqId { get; set; }
        // Null when the room has no messages yet.
        public ChatMessageInfo LastMessage { get; set; }

        public bool IsDirect => Type == "direct";
    }

    // Client for the backend chat API. Errors are RestApiException; use FriendApi.DescribeError.
    // List calls return one page: cursor is null for the first page, then the previous page's NextCursor;
    // limit 0 means the server default (20).
    public static class ChatApi
    {
        // Limit of a message, as enforced by the backend.
        public const int MessageMaxLength = 1024;
        public const int ReportReasonMaxLength = 1024;

        public static IChatApi Service => AuthService.Instance.ApiClient?.Chat
            ?? throw new InvalidOperationException("Sign in before using chat.");

        // Parse before displaying live events, even while their player lookup is queued.
        internal static void PrepareNotice(ChatMessageInfo message)
        {
            const string prefix = "<player id=\"";
            const string end = "\"/>";
            if (message.Type != "system" || message.Deleted || message.NoticePlayerId != null ||
                message.Content is not { } text || !text.StartsWith(prefix, StringComparison.Ordinal) ||
                text.IndexOf(end, prefix.Length, StringComparison.Ordinal) != prefix.Length + 36 ||
                !Guid.TryParseExact(text.Substring(prefix.Length, 36), "D", out var embedded))
                return;
            message.NoticePlayerId = embedded.ToString("D");
            message.NoticeSuffix = text.Substring(prefix.Length + 36 + end.Length);
            message.Content = "A player" + message.NoticeSuffix;
        }

        internal static async UniTask ResolvePlayersAsync(IEnumerable<ChatMessageInfo> messages, CancellationToken token,
            IPlayerProfileApi profiles = null)
        {
            var pending = new Dictionary<Guid, List<ChatMessageInfo>>();
            foreach (var message in messages)
            {
                if (message == null)
                    continue;
                PrepareNotice(message);
                if (!Guid.TryParse(message.PlayerId, out var id))
                    continue;
                if (!pending.TryGetValue(id, out var items))
                    pending[id] = items = new();
                items.Add(message);
            }

            var ids = pending.Keys.ToList();
            for (var i = 0; i < ids.Count; i += 100)
            {
                var batch = ids.GetRange(i, Math.Min(100, ids.Count - i)).ToArray();
                try
                {
                    var players = await (profiles ?? PlayerProfileApi.Service).GetPlayersAsync(batch, token);
                    foreach (var player in players)
                    {
                        if (!Guid.TryParse(player.Id, out var id) || !pending.TryGetValue(id, out var items))
                            continue;
                        foreach (var message in items)
                        {
                            message.Player = player;
                            if (message.NoticePlayerId != null)
                                message.Content = player.Name + message.NoticeSuffix;
                        }
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception e) { UnityEngine.Debug.LogWarning($"Chat player lookup failed: {e.Message}"); }
            }
        }

        // The player's direct and group rooms, most recently active first.
        public static UniTask<PageResult<ChatRoomInfo>> ListRoomsAsync(string cursor = null, int limit = 0,
            CancellationToken cancellationToken = default) =>
            Service.ListRoomsAsync(cursor, limit, cancellationToken);

        public static UniTask<ChatRoomInfo> GetRoomAsync(string roomId,
            CancellationToken cancellationToken = default) =>
            Service.GetRoomAsync(roomId, cancellationToken);

        public static UniTask<string> OpenDirectRoomAsync(string playerId,
            CancellationToken cancellationToken = default) =>
            Service.OpenDirectRoomAsync(playerId, cancellationToken);

        public static UniTask<ChatRoomInfo> GetDirectRoomAsync(string playerId,
            CancellationToken cancellationToken = default) =>
            Service.GetDirectRoomAsync(playerId, cancellationToken);

        public static UniTask<ChatRoomInfo> GetGroupRoomAsync(string groupId,
            CancellationToken cancellationToken = default) =>
            Service.GetGroupRoomAsync(groupId, cancellationToken);

        public static async UniTask<string> OpenDirectChatAsync(string playerId,
            CancellationToken cancellationToken = default)
        {
            var existing = await GetDirectRoomAsync(playerId, cancellationToken);
            return existing?.Id ?? await OpenDirectRoomAsync(playerId, cancellationToken);
        }

        public static UniTask<PageResult<ChatMessageInfo>> ListMessagesAsync(string roomId,
            string cursor = null, int limit = 0, CancellationToken cancellationToken = default) =>
            Service.ListMessagesAsync(roomId, cursor, limit, cancellationToken);

        public static UniTask<PageResult<ChatMessageInfo>> CatchUpMessagesAsync(string roomId, long seqId,
            CancellationToken token) =>
            Service.CatchUpMessagesAsync(roomId, seqId, token);

        public static UniTask ListenAsync(Action<ChatRoomEventInfo> onEvent, CancellationToken token) =>
            Service.ListenAsync(onEvent, token);

        public static UniTask<MessageReactions[]> GetReactionsAsync(string roomId, string[] messageIds,
            CancellationToken token) =>
            Service.GetReactionsAsync(roomId, messageIds, token);

        public static UniTask SetSeenAsync(string roomId, long seqId, CancellationToken token) =>
            Service.SetSeenAsync(roomId, seqId, token);

        public static UniTask ReportMessageAsync(string roomId, string messageId, string reason, CancellationToken token) =>
            Service.ReportMessageAsync(roomId, messageId, reason, token);

        public static UniTask AddReactionAsync(string roomId, string messageId, string reaction, CancellationToken token) =>
            Service.AddReactionAsync(roomId, messageId, reaction, token);

        public static UniTask RemoveReactionAsync(string roomId, string messageId, string reaction, CancellationToken token) =>
            Service.RemoveReactionAsync(roomId, messageId, reaction, token);

        public static UniTask<ChatMessageInfo[]> GetMessagesAsync(string roomId, string[] messageIds,
            CancellationToken token) =>
            Service.GetMessagesAsync(roomId, messageIds, token);

        public static UniTask<ChatMessageSendResult> SendMessageAsync(string roomId, string content,
            CancellationToken cancellationToken = default, string replyToMsgId = null) =>
            Service.SendMessageAsync(roomId, content, cancellationToken, replyToMsgId);

        public static UniTask<ChatMessageEditResult> EditMessageAsync(string roomId, string messageId,
            string content, CancellationToken cancellationToken = default) =>
            Service.EditMessageAsync(roomId, messageId, content, cancellationToken);

        public static UniTask DeleteMessageAsync(string roomId, string messageId,
            CancellationToken cancellationToken = default) =>
            Service.DeleteMessageAsync(roomId, messageId, cancellationToken);
    }
}

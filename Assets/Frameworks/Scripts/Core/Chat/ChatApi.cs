using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Auth.Services;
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
        public int SeqId { get; set; }
        public string ReplyToMsgId { get; set; }
        // user or system (system messages have no sender).
        public string Type { get; set; }
        // text.
        public string ContentType { get; set; }
        // Null for deleted messages.
        public string Content { get; set; }
        public string SenderId { get; set; }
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
        public string MessageId { get; set; }
        public ChatMessageInfo Message { get; set; }
        public int LastSeqId { get; set; }
        public long? ReactionSeqId { get; set; }
        public long? LastReactionMutationSeqId { get; set; }
        public long? LastMessageMutationSeqId { get; set; }
    }

    public sealed class ChatMessageSendResult
    {
        public string Id { get; set; }
        public long SentAt { get; set; }
        public int SeqId { get; set; }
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
        // False while the two players of a direct room block each other: readable, but nobody can post.
        public bool Active { get; set; }
        public long CreatedAt { get; set; }
        public long LastActivityAt { get; set; }
        // Null when the room has no messages yet.
        public ChatMessageInfo LastMessage { get; set; }

        public bool IsDirect => Type == "direct";
    }

    // Client for the backend chat API (REST /chat). Errors are RestApiException; use FriendApi.DescribeError.
    // List calls return one page: cursor is null for the first page, then the previous page's NextCursor;
    // limit 0 means the server default (20).
    public static class ChatApi
    {
        // Limit of a message, as enforced by the backend.
        public const int MessageMaxLength = 1024;
        public const int ReportReasonMaxLength = 1024;

        private static BackendApiClient Api =>
            AuthService.Instance.ApiClient ?? throw new InvalidOperationException("Sign in before using chat.");

        private static string Id(string id) => Uri.EscapeDataString(id);

        // The player's direct and group rooms, most recently active first.
        public static async UniTask<PageResult<ChatRoomInfo>> ListRoomsAsync(string cursor = null, int limit = 0,
            CancellationToken cancellationToken = default) =>
            PageResult<ChatRoomInfo>.Parse(await Api.GetAsync<string>("/chat/rooms",
                queryParams: PageQuery.With(null, cursor, limit), cancellationToken: cancellationToken));

        public static async UniTask<ChatRoomInfo> GetRoomAsync(string roomId,
            CancellationToken cancellationToken = default) =>
            JsonConvert.DeserializeObject<ChatRoomInfo>(await Api.GetAsync<string>($"/chat/rooms/{Id(roomId)}",
                cancellationToken: cancellationToken));

        // Returns the ID of the direct room with playerId, creating the room when there is none.
        public static async UniTask<string> OpenDirectRoomAsync(string playerId,
            CancellationToken cancellationToken = default)
        {
            var json = await Api.PostJsonAsync<string>("/chat/rooms/direct",
                JsonConvert.SerializeObject(new { playerId }), cancellationToken);
            return (string)JObject.Parse(json)["id"];
        }

        // The existing direct room with playerId, or null when the two have none (it is not created). Still
        // returned while either blocks the other (Active false: readable, nobody can post).
        public static async UniTask<ChatRoomInfo> GetDirectRoomAsync(string playerId,
            CancellationToken cancellationToken = default)
        {
            try
            {
                return JsonConvert.DeserializeObject<ChatRoomInfo>(await Api.GetAsync<string>(
                    $"/chat/rooms/direct/{Id(playerId)}", cancellationToken: cancellationToken));
            }
            catch (RestApiException exception) when (exception.StatusCode == 404)
            {
                return null;
            }
        }

        // The chat room of a group the signed-in player is a member of; a 404 RestApiException otherwise.
        public static async UniTask<ChatRoomInfo> GetGroupRoomAsync(string groupId,
            CancellationToken cancellationToken = default) =>
            JsonConvert.DeserializeObject<ChatRoomInfo>(await Api.GetAsync<string>(
                $"/chat/rooms/group/{Id(groupId)}", cancellationToken: cancellationToken));

        // The room ID of the direct chat with playerId: the existing room, else a new one. Creating it fails
        // (403, RestApiException) when either player blocked the other or the player only accepts messages from
        // friends; FriendApi.DescribeError gives the backend's reason.
        public static async UniTask<string> OpenDirectChatAsync(string playerId,
            CancellationToken cancellationToken = default)
        {
            var existing = await GetDirectRoomAsync(playerId, cancellationToken);
            return existing?.Id ?? await OpenDirectRoomAsync(playerId, cancellationToken);
        }

        // Newest first; follow NextCursor for older messages.
        public static async UniTask<PageResult<ChatMessageInfo>> ListMessagesAsync(string roomId,
            string cursor = null, int limit = 0, CancellationToken cancellationToken = default) =>
            PageResult<ChatMessageInfo>.Parse(await Api.GetAsync<string>($"/chat/rooms/{Id(roomId)}/messages",
                queryParams: PageQuery.With(null, cursor, limit), cancellationToken: cancellationToken));

        public static async UniTask<PageResult<ChatMessageInfo>> CatchUpMessagesAsync(string roomId, int seqId,
            CancellationToken token) => PageResult<ChatMessageInfo>.Parse(await Api.GetAsync<string>(
                $"/chat/rooms/{Id(roomId)}/messages", queryParams: new Dictionary<string, string>
                {
                    ["cursor"] = seqId.ToString(CultureInfo.InvariantCulture),
                    ["forward"] = "true",
                    ["limit"] = "100",
                }, cancellationToken: token));

        public static UniTask ListenAsync(string roomId, Action<ChatRoomEventInfo> onEvent, CancellationToken token) =>
            Api.ListenServerEventsAsync($"/chat/rooms/{Id(roomId)}/events",
                json => onEvent(JsonConvert.DeserializeObject<ChatRoomEventInfo>(json)), token);

        public static async UniTask<MessageReactions[]> GetReactionsAsync(string roomId, string[] messageIds,
            CancellationToken token) =>
            JsonConvert.DeserializeObject<MessageReactions[]>(await Api.PostJsonAsync<string>(
                $"/chat/rooms/{Id(roomId)}/reactions/batch", JsonConvert.SerializeObject(new { messageIds }), token));

        public static UniTask ReportMessageAsync(string roomId, string messageId, string reason, CancellationToken token) =>
            Api.PostJsonAsync<string>($"/chat/rooms/{Id(roomId)}/messages/{Id(messageId)}/reports",
                JsonConvert.SerializeObject(new { reason }), token);

        public static UniTask AddReactionAsync(string roomId, string messageId, string reaction, CancellationToken token) =>
            Api.PostJsonAsync<string>($"/chat/rooms/{Id(roomId)}/messages/{Id(messageId)}/reactions",
                JsonConvert.SerializeObject(new { reaction }), token);

        public static UniTask RemoveReactionAsync(string roomId, string messageId, string reaction, CancellationToken token) =>
            Api.DeleteAsync<string>($"/chat/rooms/{Id(roomId)}/messages/{Id(messageId)}/reactions",
                queryParams: new Dictionary<string, string> { ["reaction"] = reaction }, cancellationToken: token);

        public static async UniTask<ChatMessageInfo[]> GetMessagesAsync(string roomId, string[] messageIds,
            CancellationToken token) =>
            JsonConvert.DeserializeObject<ChatMessageInfo[]>(await Api.PostJsonAsync<string>(
                $"/chat/rooms/{Id(roomId)}/messages/batch", JsonConvert.SerializeObject(new { messageIds }), token));

        public static async UniTask<ChatMessageSendResult> SendMessageAsync(string roomId, string content,
            CancellationToken cancellationToken = default, string replyToMsgId = null) =>
            JsonConvert.DeserializeObject<ChatMessageSendResult>(await Api.PostJsonAsync<string>(
                $"/chat/rooms/{Id(roomId)}/messages",
                JsonConvert.SerializeObject(new { content, contentType = "text", replyToMsgId }), cancellationToken));

        // The sender only.
        public static async UniTask<ChatMessageEditResult> EditMessageAsync(string roomId, string messageId,
            string content, CancellationToken cancellationToken = default) =>
            JsonConvert.DeserializeObject<ChatMessageEditResult>(await Api.PatchJsonAsync<string>(
                $"/chat/rooms/{Id(roomId)}/messages/{Id(messageId)}",
                JsonConvert.SerializeObject(new { content }), cancellationToken));

        // The sender only; the message stays in the history as deleted.
        public static UniTask DeleteMessageAsync(string roomId, string messageId,
            CancellationToken cancellationToken = default) =>
            Api.DeleteAsync<string>($"/chat/rooms/{Id(roomId)}/messages/{Id(messageId)}",
                cancellationToken: cancellationToken);
    }
}

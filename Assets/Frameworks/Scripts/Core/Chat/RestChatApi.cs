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
    internal sealed class RestChatApi : IChatApi
    {
        private readonly BackendApiClient Api;

        private readonly IPlayerProfileApi _players;

        internal RestChatApi(BackendApiClient api, IPlayerProfileApi players)
        {
            Api = api;
            _players = players;
        }

        private static string Id(string id) => Uri.EscapeDataString(id);

        public async UniTask<PageResult<ChatRoomInfo>> ListRoomsAsync(string cursor = null, int limit = 0,
            CancellationToken cancellationToken = default)
        {
            var page = PageResult<ChatRoomInfo>.Parse(await Api.GetAsync<string>("/chat/rooms",
                queryParams: PageQuery.With(null, cursor, limit), cancellationToken: cancellationToken));
            await ChatApi.ResolvePlayersAsync(page.Items.Select(room => room.LastMessage), cancellationToken, _players);
            return page;
        }

        public async UniTask<ChatRoomInfo> GetRoomAsync(string roomId,
            CancellationToken cancellationToken = default) =>
            JsonConvert.DeserializeObject<ChatRoomInfo>(await Api.GetAsync<string>($"/chat/rooms/{Id(roomId)}",
                cancellationToken: cancellationToken));

        // Returns the ID of the direct room with playerId, creating the room when there is none.
        public async UniTask<string> OpenDirectRoomAsync(string playerId,
            CancellationToken cancellationToken = default)
        {
            var json = await Api.PostJsonAsync<string>("/chat/rooms/direct",
                JsonConvert.SerializeObject(new { playerId }), cancellationToken);
            return (string)JObject.Parse(json)["id"];
        }

        // The existing direct room with playerId, or null when the two have none (it is not created). Still
        // returned while either blocks the other (Active false: readable, nobody can post).
        public async UniTask<ChatRoomInfo> GetDirectRoomAsync(string playerId,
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
        public async UniTask<ChatRoomInfo> GetGroupRoomAsync(string groupId,
            CancellationToken cancellationToken = default) =>
            JsonConvert.DeserializeObject<ChatRoomInfo>(await Api.GetAsync<string>(
                $"/chat/rooms/group/{Id(groupId)}", cancellationToken: cancellationToken));

        // Newest first; follow NextCursor for older messages.
        public async UniTask<PageResult<ChatMessageInfo>> ListMessagesAsync(string roomId,
            string cursor = null, int limit = 0, CancellationToken cancellationToken = default)
        {
            var page = PageResult<ChatMessageInfo>.Parse(await Api.GetAsync<string>($"/chat/rooms/{Id(roomId)}/messages",
                queryParams: PageQuery.With(null, cursor, limit), cancellationToken: cancellationToken));
            await ChatApi.ResolvePlayersAsync(page.Items, cancellationToken, _players);
            return page;
        }

        public async UniTask<PageResult<ChatMessageInfo>> CatchUpMessagesAsync(string roomId, long seqId,
            CancellationToken token)
        {
            var page = PageResult<ChatMessageInfo>.Parse(await Api.GetAsync<string>(
                $"/chat/rooms/{Id(roomId)}/messages", queryParams: new Dictionary<string, string>
                {
                    ["cursor"] = seqId.ToString(CultureInfo.InvariantCulture),
                    ["forward"] = "true",
                    ["limit"] = "100",
                }, cancellationToken: token));
            await ChatApi.ResolvePlayersAsync(page.Items, token, _players);
            return page;
        }

        public UniTask ListenAsync(Action<ChatRoomEventInfo> onEvent, CancellationToken token) =>
            Api.ListenServerEventsAsync("/chat/events",
                json => onEvent(JsonConvert.DeserializeObject<ChatRoomEventInfo>(json)), token);

        public async UniTask<MessageReactions[]> GetReactionsAsync(string roomId, string[] messageIds,
            CancellationToken token) =>
            JsonConvert.DeserializeObject<MessageReactions[]>(await Api.PostJsonAsync<string>(
                $"/chat/rooms/{Id(roomId)}/reactions/batch", JsonConvert.SerializeObject(new { messageIds }), token));

        public UniTask SetSeenAsync(string roomId, long seqId, CancellationToken token) =>
            Api.PostJsonAsync<string>($"/chat/rooms/{Id(roomId)}/seen",
                JsonConvert.SerializeObject(new { seqId }), token);

        public UniTask ReportMessageAsync(string roomId, string messageId, string reason, CancellationToken token) =>
            Api.PostJsonAsync<string>($"/chat/rooms/{Id(roomId)}/messages/{Id(messageId)}/reports",
                JsonConvert.SerializeObject(new { reason }), token);

        public UniTask AddReactionAsync(string roomId, string messageId, string reaction, CancellationToken token) =>
            Api.PostJsonAsync<string>($"/chat/rooms/{Id(roomId)}/messages/{Id(messageId)}/reactions",
                JsonConvert.SerializeObject(new { reaction }), token);

        public UniTask RemoveReactionAsync(string roomId, string messageId, string reaction, CancellationToken token) =>
            Api.DeleteAsync<string>($"/chat/rooms/{Id(roomId)}/messages/{Id(messageId)}/reactions",
                queryParams: new Dictionary<string, string> { ["reaction"] = reaction }, cancellationToken: token);

        public async UniTask<ChatMessageInfo[]> GetMessagesAsync(string roomId, string[] messageIds,
            CancellationToken token)
        {
            var messages = JsonConvert.DeserializeObject<ChatMessageInfo[]>(await Api.PostJsonAsync<string>(
                $"/chat/rooms/{Id(roomId)}/messages/batch", JsonConvert.SerializeObject(new { messageIds }), token));
            await ChatApi.ResolvePlayersAsync(messages, token, _players);
            return messages;
        }

        public async UniTask<ChatMessageSendResult> SendMessageAsync(string roomId, string content,
            CancellationToken cancellationToken = default, string replyToMsgId = null) =>
            JsonConvert.DeserializeObject<ChatMessageSendResult>(await Api.PostJsonAsync<string>(
                $"/chat/rooms/{Id(roomId)}/messages",
                JsonConvert.SerializeObject(new { content, contentType = "text", replyToMsgId }), cancellationToken));

        // The sender only.
        public async UniTask<ChatMessageEditResult> EditMessageAsync(string roomId, string messageId,
            string content, CancellationToken cancellationToken = default) =>
            JsonConvert.DeserializeObject<ChatMessageEditResult>(await Api.PatchJsonAsync<string>(
                $"/chat/rooms/{Id(roomId)}/messages/{Id(messageId)}",
                JsonConvert.SerializeObject(new { content }), cancellationToken));

        // The sender only; the message stays in the history as deleted.
        public UniTask DeleteMessageAsync(string roomId, string messageId,
            CancellationToken cancellationToken = default) =>
            Api.DeleteAsync<string>($"/chat/rooms/{Id(roomId)}/messages/{Id(messageId)}",
                cancellationToken: cancellationToken);
    }
}

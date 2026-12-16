using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Auth.Services;
using Frameworks.Scripts.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Frameworks.Scripts.Core.Social
{
    internal sealed class RestFriendApi : IFriendApi
    {
        private readonly BackendApiClient Api;

        internal RestFriendApi(BackendApiClient api) => Api = api;

        public async UniTask<string> SendRequestAsync(string receiverId, string message = null,
            CancellationToken cancellationToken = default)
        {
            var json = await Api.PostJsonAsync<string>("/friends/requests",
                JsonConvert.SerializeObject(new { receiverId, message }), cancellationToken);
            return (string)JObject.Parse(json)["id"];
        }

        // One page of requests. status: pending (default), accepted, rejected, cancelled or all.
        // sort: FriendSorts.Newest (default) or Oldest.
        // cursor: null for the first page, then the previous page's NextCursor. limit 0 means the server default.
        public async UniTask<PageResult<FriendRequestInfo>> ListRequestsAsync(FriendRequestDirection direction,
            string status = "pending", string cursor = null, int limit = 0, string sort = null,
            CancellationToken cancellationToken = default)
        {
            var query = new Dictionary<string, string>
            {
                ["direction"] = direction == FriendRequestDirection.Sent ? "sent" : "received",
                ["status"] = status
            };
            var json = await Api.GetAsync<string>("/friends/requests",
                queryParams: PageQuery.With(query, cursor, limit, sort), cancellationToken: cancellationToken);
            return PageResult<FriendRequestInfo>.Parse(json);
        }

        public UniTask AcceptRequestAsync(string requestId, CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>($"/friends/requests/{Uri.EscapeDataString(requestId)}/accept", "{}",
                cancellationToken);

        public UniTask RejectRequestAsync(string requestId, CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>($"/friends/requests/{Uri.EscapeDataString(requestId)}/reject", "{}",
                cancellationToken);

        public UniTask CancelRequestAsync(string requestId, CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>($"/friends/requests/{Uri.EscapeDataString(requestId)}/cancel", "{}",
                cancellationToken);

        // One page of the caller's friends, or another player's when playerId is set.
        // sort: FriendSorts.Name (default) or Recent.
        public async UniTask<PageResult<FriendInfo>> ListFriendsAsync(string playerId = null,
            string cursor = null, int limit = 0, string sort = null, CancellationToken cancellationToken = default)
        {
            var url = string.IsNullOrEmpty(playerId)
                ? "/friends"
                : $"/players/{Uri.EscapeDataString(playerId)}/friends";
            var json = await Api.GetAsync<string>(url, queryParams: PageQuery.With(null, cursor, limit, sort),
                cancellationToken: cancellationToken);
            return PageResult<FriendInfo>.Parse(json);
        }

        // Sets the player's private note about a friend; null or empty clears it.
        public UniTask SetNoteAsync(string friendId, string note, CancellationToken cancellationToken = default) =>
            Api.PutAsync<NoteBody, string>($"/friends/{Uri.EscapeDataString(friendId)}/note",
                new NoteBody { note = note ?? string.Empty }, cancellationToken: cancellationToken);

        [Serializable]
        private struct NoteBody
        {
            public string note;
        }

        public UniTask RemoveFriendAsync(string friendId, CancellationToken cancellationToken = default) =>
            Api.DeleteAsync<string>($"/friends/{Uri.EscapeDataString(friendId)}",
                cancellationToken: cancellationToken);

        // One page of blocked players. sort: FriendSorts.Recent (most recently blocked first, default) or Name.
        public async UniTask<PageResult<BlockedPlayerInfo>> ListBlockedAsync(string cursor = null,
            int limit = 0, string sort = null, CancellationToken cancellationToken = default)
        {
            var json = await Api.GetAsync<string>("/blocks", queryParams: PageQuery.With(null, cursor, limit, sort),
                cancellationToken: cancellationToken);
            return PageResult<BlockedPlayerInfo>.Parse(json);
        }

        // Also removes the friendship and pending requests between the two players.
        public UniTask BlockAsync(string playerId, CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>("/blocks", JsonConvert.SerializeObject(new { playerId }), cancellationToken);

        public UniTask UnblockAsync(string playerId, CancellationToken cancellationToken = default) =>
            Api.DeleteAsync<string>($"/blocks/{Uri.EscapeDataString(playerId)}",
                cancellationToken: cancellationToken);
    }
}

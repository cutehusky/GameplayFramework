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
    // A friend request as returned by /friends/requests. Timestamps are Unix milliseconds.
    public sealed class FriendRequestInfo
    {
        public string Id { get; set; }
        public string RequesterId { get; set; }
        public string RequesterName { get; set; }
        public string ReceiverId { get; set; }
        public string ReceiverName { get; set; }
        // Optional text from the requester; null when none was sent.
        public string Message { get; set; }
        // pending, accepted, rejected or cancelled.
        public string Status { get; set; }
        public long CreatedAt { get; set; }
        public long? AcceptedAt { get; set; }
        public long? RejectedAt { get; set; }
        public long? CancelledAt { get; set; }
    }

    // A friendship seen from the listed player: PlayerId and Name are the other side.
    public sealed class FriendInfo
    {
        public string PlayerId { get; set; }
        public string Name { get; set; }
        public long Since { get; set; }
        // The signed-in player's own private note about this friend; never visible to the friend.
        // Only returned in the player's own friend list.
        public string Note { get; set; }
    }

    public sealed class BlockedPlayerInfo
    {
        public string PlayerId { get; set; }
        public string Name { get; set; }
        public long BlockedAt { get; set; }
    }

    // Sort orders the backend accepts (?sort=); null means each list's default (the first listed).
    public static class FriendSorts
    {
        // Friends: by name, or most recently befriended first.
        public const string Name = "name";
        public const string Recent = "recent";
        // Friend requests.
        public const string Newest = "newest";
        public const string Oldest = "oldest";
    }

    public enum FriendRequestDirection
    {
        Received,
        Sent
    }

    // Client for the backend friend API (REST /friends, /blocks and /players/{id}/friends).
    // Uses the signed-in AuthService client, which refreshes the access token on 401.
    public static class FriendApi
    {
        // Limit of a request message and of a friend note, as enforced by the backend.
        public const int MaxTextLength = 200;

        private static BackendApiClient Api =>
            AuthService.Instance.ApiClient ?? throw new InvalidOperationException("Sign in before using friends.");

        // message is optional (at most MaxTextLength characters).
        // Returns the new request's ID.
        public static async UniTask<string> SendRequestAsync(string receiverId, string message = null,
            CancellationToken cancellationToken = default)
        {
            var json = await Api.PostJsonAsync<string>("/friends/requests",
                JsonConvert.SerializeObject(new { receiverId, message }), cancellationToken);
            return (string)JObject.Parse(json)["id"];
        }

        // One page of requests. status: pending (default), accepted, rejected, cancelled or all.
        // sort: FriendSorts.Newest (default) or Oldest.
        // cursor: null for the first page, then the previous page's NextCursor. limit 0 means the server default.
        public static async UniTask<PageResult<FriendRequestInfo>> ListRequestsAsync(FriendRequestDirection direction,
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

        public static UniTask AcceptRequestAsync(string requestId, CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>($"/friends/requests/{Uri.EscapeDataString(requestId)}/accept", "{}",
                cancellationToken);

        public static UniTask RejectRequestAsync(string requestId, CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>($"/friends/requests/{Uri.EscapeDataString(requestId)}/reject", "{}",
                cancellationToken);

        public static UniTask CancelRequestAsync(string requestId, CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>($"/friends/requests/{Uri.EscapeDataString(requestId)}/cancel", "{}",
                cancellationToken);

        // One page of the caller's friends, or another player's when playerId is set.
        // sort: FriendSorts.Name (default) or Recent.
        public static async UniTask<PageResult<FriendInfo>> ListFriendsAsync(string playerId = null,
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
        public static UniTask SetNoteAsync(string friendId, string note, CancellationToken cancellationToken = default) =>
            Api.PutAsync<NoteBody, string>($"/friends/{Uri.EscapeDataString(friendId)}/note",
                new NoteBody { note = note ?? string.Empty }, cancellationToken: cancellationToken);

        [Serializable]
        private struct NoteBody
        {
            public string note;
        }

        public static UniTask RemoveFriendAsync(string friendId, CancellationToken cancellationToken = default) =>
            Api.DeleteAsync<string>($"/friends/{Uri.EscapeDataString(friendId)}",
                cancellationToken: cancellationToken);

        // One page of blocked players. sort: FriendSorts.Recent (most recently blocked first, default) or Name.
        public static async UniTask<PageResult<BlockedPlayerInfo>> ListBlockedAsync(string cursor = null,
            int limit = 0, string sort = null, CancellationToken cancellationToken = default)
        {
            var json = await Api.GetAsync<string>("/blocks", queryParams: PageQuery.With(null, cursor, limit, sort),
                cancellationToken: cancellationToken);
            return PageResult<BlockedPlayerInfo>.Parse(json);
        }

        // Also removes the friendship and pending requests between the two players.
        public static UniTask BlockAsync(string playerId, CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>("/blocks", JsonConvert.SerializeObject(new { playerId }), cancellationToken);

        public static UniTask UnblockAsync(string playerId, CancellationToken cancellationToken = default) =>
            Api.DeleteAsync<string>($"/blocks/{Uri.EscapeDataString(playerId)}",
                cancellationToken: cancellationToken);

        // A message for the player: the problem "detail" the backend sent, or a generic one.
        public static string DescribeError(Exception exception)
        {
            if (exception is RestApiException { ResponseBody: { Length: > 0 } body })
            {
                try
                {
                    var problem = JObject.Parse(body);
                    var detail = (string)problem["detail"] ?? (string)problem["title"];
                    if (!string.IsNullOrWhiteSpace(detail))
                        return detail;
                }
                catch (JsonException)
                {
                }
            }

            return exception is RestApiException { StatusCode: 0 }
                ? "Could not reach the server. Check your connection."
                : "Something went wrong. Try again.";
        }
    }
}

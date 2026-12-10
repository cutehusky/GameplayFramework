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

        // status: pending (default), accepted, rejected, cancelled or all.
        public static async UniTask<List<FriendRequestInfo>> ListRequestsAsync(FriendRequestDirection direction,
            string status = "pending", CancellationToken cancellationToken = default)
        {
            var query = new Dictionary<string, string>
            {
                ["direction"] = direction == FriendRequestDirection.Sent ? "sent" : "received",
                ["status"] = status
            };
            var json = await Api.GetAsync<string>("/friends/requests", queryParams: query,
                cancellationToken: cancellationToken);
            return JsonConvert.DeserializeObject<List<FriendRequestInfo>>(json) ?? new List<FriendRequestInfo>();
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

        // The caller's friends, or another player's when playerId is set.
        public static async UniTask<List<FriendInfo>> ListFriendsAsync(string playerId = null,
            CancellationToken cancellationToken = default)
        {
            var url = string.IsNullOrEmpty(playerId)
                ? "/friends"
                : $"/players/{Uri.EscapeDataString(playerId)}/friends";
            var json = await Api.GetAsync<string>(url, cancellationToken: cancellationToken);
            return JsonConvert.DeserializeObject<List<FriendInfo>>(json) ?? new List<FriendInfo>();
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

        public static async UniTask<List<BlockedPlayerInfo>> ListBlockedAsync(
            CancellationToken cancellationToken = default)
        {
            var json = await Api.GetAsync<string>("/blocks", cancellationToken: cancellationToken);
            return JsonConvert.DeserializeObject<List<BlockedPlayerInfo>>(json) ?? new List<BlockedPlayerInfo>();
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

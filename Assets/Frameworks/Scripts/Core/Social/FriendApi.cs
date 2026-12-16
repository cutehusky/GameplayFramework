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

        public static IFriendApi Service => AuthService.Instance.ApiClient?.Friends
            ?? throw new InvalidOperationException("Sign in before using friends.");

        // message is optional (at most MaxTextLength characters).
        // Returns the new request's ID.
        public static UniTask<string> SendRequestAsync(string receiverId, string message = null,
            CancellationToken cancellationToken = default) =>
            Service.SendRequestAsync(receiverId, message, cancellationToken);

        public static UniTask<PageResult<FriendRequestInfo>> ListRequestsAsync(FriendRequestDirection direction,
            string status = "pending", string cursor = null, int limit = 0, string sort = null,
            CancellationToken cancellationToken = default) =>
            Service.ListRequestsAsync(direction, status, cursor, limit, sort, cancellationToken);

        public static UniTask AcceptRequestAsync(string requestId, CancellationToken cancellationToken = default) =>
            Service.AcceptRequestAsync(requestId, cancellationToken);

        public static UniTask RejectRequestAsync(string requestId, CancellationToken cancellationToken = default) =>
            Service.RejectRequestAsync(requestId, cancellationToken);

        public static UniTask CancelRequestAsync(string requestId, CancellationToken cancellationToken = default) =>
            Service.CancelRequestAsync(requestId, cancellationToken);

        public static UniTask<PageResult<FriendInfo>> ListFriendsAsync(string playerId = null,
            string cursor = null, int limit = 0, string sort = null, CancellationToken cancellationToken = default) =>
            Service.ListFriendsAsync(playerId, cursor, limit, sort, cancellationToken);

        public static UniTask SetNoteAsync(string friendId, string note, CancellationToken cancellationToken = default) =>
            Service.SetNoteAsync(friendId, note, cancellationToken);

        public static UniTask RemoveFriendAsync(string friendId, CancellationToken cancellationToken = default) =>
            Service.RemoveFriendAsync(friendId, cancellationToken);

        public static UniTask<PageResult<BlockedPlayerInfo>> ListBlockedAsync(string cursor = null,
            int limit = 0, string sort = null, CancellationToken cancellationToken = default) =>
            Service.ListBlockedAsync(cursor, limit, sort, cancellationToken);

        public static UniTask BlockAsync(string playerId, CancellationToken cancellationToken = default) =>
            Service.BlockAsync(playerId, cancellationToken);

        public static UniTask UnblockAsync(string playerId, CancellationToken cancellationToken = default) =>
            Service.UnblockAsync(playerId, cancellationToken);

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

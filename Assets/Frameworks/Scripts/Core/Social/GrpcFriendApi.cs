using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Utils;
using System.Linq;
using Frameworks.Scripts.Core.Auth.Services;
using P = GrcpAPI.Friends.Dtos;

namespace Frameworks.Scripts.Core.Social
{
    internal sealed class GrpcFriendApi : IFriendApi
    {
        private readonly GrpcSession _session;
        private readonly P.Friends.FriendsClient _client;

        internal GrpcFriendApi(GrpcSession session)
        {
            _session = session;
            _client = new P.Friends.FriendsClient(session.Channel);
        }

        public async UniTask<string> SendRequestAsync(string receiverId, string message = null,
            CancellationToken cancellationToken = default)
        {
            var request = new P.SendFriendRequestRequest();
            request.ReceiverId = receiverId ?? string.Empty;
            if (message != null) request.Message = message;
            var reply = await _session.Call(options => _client.SendFriendRequestAsync(request, options), cancellationToken);
            return reply.RequestId;
        }

        public async UniTask<PageResult<FriendRequestInfo>> ListRequestsAsync(FriendRequestDirection direction,
            string status = "pending", string cursor = null, int limit = 0, string sort = null,
            CancellationToken cancellationToken = default)
        {
            var request = new P.ListFriendRequestsRequest();
            request.Direction = direction == FriendRequestDirection.Sent ? "sent" : "received";
            request.Status = status ?? string.Empty;
            request.Sort = sort ?? string.Empty;
            request.Limit = limit;
            request.Cursor = cursor ?? string.Empty;
            var reply = await _session.Call(options => _client.ListFriendRequestsAsync(request, options), cancellationToken);
            return new PageResult<FriendRequestInfo>
            {
                Items = reply.Requests.Select(Map).ToList(),
                NextCursor = string.IsNullOrEmpty(reply.NextCursor) ? null : reply.NextCursor
            };
        }

        public async UniTask AcceptRequestAsync(string requestId, CancellationToken cancellationToken = default)
        {
            var request = new P.FriendRequestIdRequest();
            request.RequestId = requestId ?? string.Empty;
            await _session.Call(options => _client.AcceptFriendRequestAsync(request, options), cancellationToken);
        }

        public async UniTask RejectRequestAsync(string requestId, CancellationToken cancellationToken = default)
        {
            var request = new P.FriendRequestIdRequest();
            request.RequestId = requestId ?? string.Empty;
            await _session.Call(options => _client.RejectFriendRequestAsync(request, options), cancellationToken);
        }

        public async UniTask CancelRequestAsync(string requestId, CancellationToken cancellationToken = default)
        {
            var request = new P.FriendRequestIdRequest();
            request.RequestId = requestId ?? string.Empty;
            await _session.Call(options => _client.CancelFriendRequestAsync(request, options), cancellationToken);
        }

        public async UniTask<PageResult<FriendInfo>> ListFriendsAsync(string playerId = null,
            string cursor = null, int limit = 0, string sort = null, CancellationToken cancellationToken = default)
        {
            var request = new P.ListFriendsRequest();
            request.PlayerId = playerId ?? string.Empty;
            request.Sort = sort ?? string.Empty;
            request.Limit = limit;
            request.Cursor = cursor ?? string.Empty;
            var reply = await _session.Call(options => _client.ListFriendsAsync(request, options), cancellationToken);
            return new PageResult<FriendInfo>
            {
                Items = reply.Friends.Select(Map).ToList(),
                NextCursor = string.IsNullOrEmpty(reply.NextCursor) ? null : reply.NextCursor
            };
        }

        public async UniTask SetNoteAsync(string friendId, string note, CancellationToken cancellationToken = default)
        {
            var request = new P.SetFriendNoteRequest();
            request.FriendId = friendId ?? string.Empty;
            request.Note = note ?? string.Empty;
            await _session.Call(options => _client.SetFriendNoteAsync(request, options), cancellationToken);
        }

        public async UniTask RemoveFriendAsync(string friendId, CancellationToken cancellationToken = default)
        {
            var request = new P.RemoveFriendRequest();
            request.FriendId = friendId ?? string.Empty;
            await _session.Call(options => _client.RemoveFriendAsync(request, options), cancellationToken);
        }

        public async UniTask<PageResult<BlockedPlayerInfo>> ListBlockedAsync(string cursor = null,
            int limit = 0, string sort = null, CancellationToken cancellationToken = default)
        {
            var request = new P.ListBlockedPlayersRequest();
            request.Sort = sort ?? string.Empty;
            request.Limit = limit;
            request.Cursor = cursor ?? string.Empty;
            var reply = await _session.Call(options => _client.ListBlockedPlayersAsync(request, options), cancellationToken);
            return new PageResult<BlockedPlayerInfo>
            {
                Items = reply.Players.Select(Map).ToList(),
                NextCursor = string.IsNullOrEmpty(reply.NextCursor) ? null : reply.NextCursor
            };
        }

        public async UniTask BlockAsync(string playerId, CancellationToken cancellationToken = default)
        {
            var request = new P.BlockPlayerRequest();
            request.PlayerId = playerId ?? string.Empty;
            await _session.Call(options => _client.BlockPlayerAsync(request, options), cancellationToken);
        }

        public async UniTask UnblockAsync(string playerId, CancellationToken cancellationToken = default)
        {
            var request = new P.UnblockPlayerRequest();
            request.PlayerId = playerId ?? string.Empty;
            await _session.Call(options => _client.UnblockPlayerAsync(request, options), cancellationToken);
        }

        private static FriendRequestInfo Map(P.FriendRequestInfo value) => new FriendRequestInfo
        {
            Id = value.Id,
            RequesterId = value.RequesterId,
            ReceiverId = value.ReceiverId,
            Status = value.Status,
            CreatedAt = value.CreatedAt,
            AcceptedAt = value.HasAcceptedAt ? value.AcceptedAt : null,
            RejectedAt = value.HasRejectedAt ? value.RejectedAt : null,
            CancelledAt = value.HasCancelledAt ? value.CancelledAt : null,
            RequesterName = value.HasRequesterName ? value.RequesterName : null,
            ReceiverName = value.HasReceiverName ? value.ReceiverName : null,
            Message = value.HasMessage ? value.Message : null
        };

        private static FriendInfo Map(P.FriendInfo value) => new FriendInfo
        {
            PlayerId = value.PlayerId,
            Since = value.Since,
            Name = value.Name,
            Note = value.HasNote ? value.Note : null
        };

        private static BlockedPlayerInfo Map(P.BlockedPlayerInfo value) => new BlockedPlayerInfo
        {
            PlayerId = value.PlayerId,
            BlockedAt = value.BlockedAt,
            Name = value.Name
        };
    }
}

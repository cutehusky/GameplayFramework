using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Utils;

namespace Frameworks.Scripts.Core.Social
{
    public interface IFriendApi
    {
        UniTask<string> SendRequestAsync(string receiverId, string message = null,
            CancellationToken cancellationToken = default);

        UniTask<PageResult<FriendRequestInfo>> ListRequestsAsync(FriendRequestDirection direction,
            string status = "pending", string cursor = null, int limit = 0, string sort = null,
            CancellationToken cancellationToken = default);

        UniTask AcceptRequestAsync(string requestId, CancellationToken cancellationToken = default);

        UniTask RejectRequestAsync(string requestId, CancellationToken cancellationToken = default);

        UniTask CancelRequestAsync(string requestId, CancellationToken cancellationToken = default);

        UniTask<PageResult<FriendInfo>> ListFriendsAsync(string playerId = null,
            string cursor = null, int limit = 0, string sort = null, CancellationToken cancellationToken = default);

        UniTask SetNoteAsync(string friendId, string note, CancellationToken cancellationToken = default);

        UniTask RemoveFriendAsync(string friendId, CancellationToken cancellationToken = default);

        UniTask<PageResult<BlockedPlayerInfo>> ListBlockedAsync(string cursor = null,
            int limit = 0, string sort = null, CancellationToken cancellationToken = default);

        UniTask BlockAsync(string playerId, CancellationToken cancellationToken = default);

        UniTask UnblockAsync(string playerId, CancellationToken cancellationToken = default);
    }
}

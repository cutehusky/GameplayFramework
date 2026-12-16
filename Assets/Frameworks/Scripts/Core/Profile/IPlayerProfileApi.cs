using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Utils;

namespace Frameworks.Scripts.Core.Profile
{
    public interface IPlayerProfileApi
    {
        UniTask<PlayerProfileInfo> InitializePlayerAsync(CancellationToken cancellationToken = default);

        UniTask<PlayerProfileInfo> GetMyProfileAsync(CancellationToken cancellationToken = default);

        UniTask<PlayerSettingsInfo> GetMySettingsAsync(CancellationToken cancellationToken = default);

        UniTask UpdateMySettingsAsync(
            bool? canReceiveFriendRequests = null,
            bool? canReceiveMessagesFromNonFriends = null,
            bool? canJoinToIndividualGroupChatRooms = null,
            bool? canReceiveGroupInvites = null,
            bool? canOtherPlayersSeeFriends = null,
            CancellationToken cancellationToken = default);

        UniTask<PlayerProfileInfo> GetProfileAsync(string playerId,
            CancellationToken cancellationToken = default);

        UniTask<PlayerSearchResult[]> GetPlayersAsync(Guid[] playerIds,
            CancellationToken cancellationToken = default);

        UniTask<PageResult<PlayerSearchResult>> SearchPlayersAsync(string query,
            string cursor = null, int limit = 0, CancellationToken cancellationToken = default,
            PlayerSearchStatus status = PlayerSearchStatus.Active);

        UniTask<PlayerAppearanceOptions> GetAppearanceOptionsAsync(
            CancellationToken cancellationToken = default);

        UniTask UpdateMyProfileAsync(string name, string avatarId,
            string backgroundId, CancellationToken cancellationToken = default);
    }
}

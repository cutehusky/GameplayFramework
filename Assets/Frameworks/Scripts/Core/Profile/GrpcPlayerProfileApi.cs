using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Utils;
using System.Linq;
using Frameworks.Scripts.Core.Auth.Services;
using P = GrcpAPI.Players.Dtos;

namespace Frameworks.Scripts.Core.Profile
{
    internal sealed class GrpcPlayerProfileApi : IPlayerProfileApi
    {
        private readonly GrpcSession _session;
        private readonly P.Players.PlayersClient _client;

        internal GrpcPlayerProfileApi(GrpcSession session)
        {
            _session = session;
            _client = new P.Players.PlayersClient(session.Channel);
        }

        public async UniTask<PlayerProfileInfo> InitializePlayerAsync(CancellationToken cancellationToken = default)
        {
            var request = new P.InitializePlayerRequest();
            var reply = await _session.Call(options => _client.InitializePlayerAsync(request, options), cancellationToken);
            return Map(reply);
        }

        public async UniTask<PlayerProfileInfo> GetMyProfileAsync(CancellationToken cancellationToken = default)
        {
            var request = new P.GetMyProfileRequest();
            var reply = await _session.Call(options => _client.GetMyProfileAsync(request, options), cancellationToken);
            return Map(reply);
        }

        public async UniTask<PlayerSettingsInfo> GetMySettingsAsync(CancellationToken cancellationToken = default)
        {
            var request = new P.GetMySettingsRequest();
            var reply = await _session.Call(options => _client.GetMySettingsAsync(request, options), cancellationToken);
            return Map(reply);
        }

        public async UniTask UpdateMySettingsAsync(
            bool? canReceiveFriendRequests = null,
            bool? canReceiveMessagesFromNonFriends = null,
            bool? canJoinToIndividualGroupChatRooms = null,
            bool? canReceiveGroupInvites = null,
            bool? canOtherPlayersSeeFriends = null,
            CancellationToken cancellationToken = default)
        {
            var request = new P.UpdateMySettingsRequest();
            if (canReceiveFriendRequests != null) request.CanReceiveFriendRequests = canReceiveFriendRequests.Value;
            if (canReceiveMessagesFromNonFriends != null) request.CanReceiveMessagesFromNonFriends = canReceiveMessagesFromNonFriends.Value;
            if (canJoinToIndividualGroupChatRooms != null) request.CanJoinToIndividualGroupChatRooms = canJoinToIndividualGroupChatRooms.Value;
            if (canReceiveGroupInvites != null) request.CanReceiveGroupInvites = canReceiveGroupInvites.Value;
            if (canOtherPlayersSeeFriends != null) request.CanOtherPlayersSeeFriends = canOtherPlayersSeeFriends.Value;
            await _session.Call(options => _client.UpdateMySettingsAsync(request, options), cancellationToken);
        }

        public async UniTask<PlayerProfileInfo> GetProfileAsync(string playerId,
            CancellationToken cancellationToken = default)
        {
            var request = new P.GetPlayerProfileRequest();
            request.PlayerId = playerId ?? string.Empty;
            var reply = await _session.Call(options => _client.GetPlayerProfileAsync(request, options), cancellationToken);
            return Map(reply);
        }

        public async UniTask<PlayerSearchResult[]> GetPlayersAsync(Guid[] playerIds,
            CancellationToken cancellationToken = default)
        {
            var request = new P.GetPlayersRequest();
            request.PlayerIds.Add(playerIds.Select(id => id.ToString()));
            var reply = await _session.Call(options => _client.GetPlayersAsync(request, options), cancellationToken);
            return reply.Players.Select(Map).ToArray();
        }

        public async UniTask<PageResult<PlayerSearchResult>> SearchPlayersAsync(string query,
            string cursor = null, int limit = 0, CancellationToken cancellationToken = default,
            PlayerSearchStatus status = PlayerSearchStatus.Active)
        {
            var request = new P.SearchPlayersRequest();
            request.Query = query ?? string.Empty;
            request.Limit = limit;
            request.Cursor = cursor ?? string.Empty;
            request.Status = status == PlayerSearchStatus.Banned ? P.PlayerStatusFilter.Banned : P.PlayerStatusFilter.Active;
            var reply = await _session.Call(options => _client.SearchPlayersAsync(request, options), cancellationToken);
            return new PageResult<PlayerSearchResult>
            {
                Items = reply.Players.Select(Map).ToList(),
                NextCursor = string.IsNullOrEmpty(reply.NextCursor) ? null : reply.NextCursor
            };
        }

        public async UniTask<PlayerAppearanceOptions> GetAppearanceOptionsAsync(
            CancellationToken cancellationToken = default)
        {
            var request = new P.GetAppearancesRequest();
            var reply = await _session.Call(options => _client.GetAppearancesAsync(request, options), cancellationToken);
            return Map(reply);
        }

        public async UniTask UpdateMyProfileAsync(string name, string avatarId,
            string backgroundId, CancellationToken cancellationToken = default)
        {
            var request = new P.UpdateMyProfileRequest();
            if (name != null) request.Name = name;
            if (avatarId != null) request.AvatarId = avatarId;
            if (backgroundId != null) request.BackgroundId = backgroundId;
            await _session.Call(options => _client.UpdateMyProfileAsync(request, options), cancellationToken);
        }

        private static PlayerProfileInfo Map(P.PlayerProfileReply value) => new PlayerProfileInfo
        {
            Id = value.Id,
            Name = value.Name,
            AvatarId = value.AvatarId,
            BackgroundId = value.BackgroundId
        };

        private static PlayerSettingsInfo Map(P.PlayerSettingsReply value) => new PlayerSettingsInfo
        {
            CanReceiveFriendRequests = value.CanReceiveFriendRequests,
            CanReceiveMessagesFromNonFriends = value.CanReceiveMessagesFromNonFriends,
            CanJoinToIndividualGroupChatRooms = value.CanJoinToIndividualGroupChatRooms,
            CanReceiveGroupInvites = value.CanReceiveGroupInvites,
            CanOtherPlayersSeeFriends = value.CanOtherPlayersSeeFriends
        };

        private static PlayerSearchResult Map(P.PlayerSearchResult value) => new PlayerSearchResult
        {
            Id = value.Player.Id,
            Name = value.Player.Name,
            AvatarId = value.Player.AvatarId,
            BackgroundId = value.Player.BackgroundId,
            IsFriend = value.IsFriend,
            IsBlocked = value.IsBlocked
        };

        private static PlayerAppearanceOptions Map(P.AppearancesReply value) => new PlayerAppearanceOptions
        {
            Avatars = value.Avatars.ToList(),
            Backgrounds = value.Backgrounds.ToList(),
            DefaultAvatar = value.DefaultAvatar,
            DefaultBackground = value.DefaultBackground,
            NameMinLength = value.NameMinLength,
            NameMaxLength = value.NameMaxLength
        };
    }
}

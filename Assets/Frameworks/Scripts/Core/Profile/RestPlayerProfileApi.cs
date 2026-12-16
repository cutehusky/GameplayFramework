using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Auth.Services;
using Frameworks.Scripts.Utils;
using Newtonsoft.Json;

namespace Frameworks.Scripts.Core.Profile
{
    internal sealed class RestPlayerProfileApi : IPlayerProfileApi
    {
        private readonly BackendApiClient Api;

        internal RestPlayerProfileApi(BackendApiClient api) => Api = api;

        private PlayerAppearanceOptions _options;

        public async UniTask<PlayerProfileInfo> InitializePlayerAsync(CancellationToken cancellationToken = default) =>
            JsonConvert.DeserializeObject<PlayerProfileInfo>(await Api.PostJsonAsync<string>("/players/initial", "{}", cancellationToken));

        public async UniTask<PlayerProfileInfo> GetMyProfileAsync(CancellationToken cancellationToken = default)
        {
            var json = await Api.GetAsync<string>("/players/me/profile", cancellationToken: cancellationToken);
            return JsonConvert.DeserializeObject<PlayerProfileInfo>(json);
        }

        public async UniTask<PlayerSettingsInfo> GetMySettingsAsync(CancellationToken cancellationToken = default)
        {
            var json = await Api.GetAsync<string>("/players/me/settings", cancellationToken: cancellationToken);
            return JsonConvert.DeserializeObject<PlayerSettingsInfo>(json);
        }

        public async UniTask UpdateMySettingsAsync(
            bool? canReceiveFriendRequests = null,
            bool? canReceiveMessagesFromNonFriends = null,
            bool? canJoinToIndividualGroupChatRooms = null,
            bool? canReceiveGroupInvites = null,
            bool? canOtherPlayersSeeFriends = null,
            CancellationToken cancellationToken = default)
        {
            var body = JsonConvert.SerializeObject(new
            {
                canReceiveFriendRequests,
                canReceiveMessagesFromNonFriends,
                canJoinToIndividualGroupChatRooms,
                canReceiveGroupInvites,
                canOtherPlayersSeeFriends
            }, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });
            await Api.PatchJsonAsync<string>("/players/me/settings", body, cancellationToken);
        }

        public async UniTask<PlayerProfileInfo> GetProfileAsync(string playerId,
            CancellationToken cancellationToken = default)
        {
            var json = await Api.GetAsync<string>($"/players/{Uri.EscapeDataString(playerId)}/profile",
                cancellationToken: cancellationToken);
            return JsonConvert.DeserializeObject<PlayerProfileInfo>(json);
        }

        public async UniTask<PlayerSearchResult[]> GetPlayersAsync(Guid[] playerIds,
            CancellationToken cancellationToken = default) =>
            JsonConvert.DeserializeObject<PlayerSearchResult[]>(await Api.PostJsonAsync<string>(
                "/players/batch", JsonConvert.SerializeObject(new { playerIds }), cancellationToken));

        // Matches name terms, fragments, or a player ID. Blocks in either direction set IsBlocked.
        public async UniTask<PageResult<PlayerSearchResult>> SearchPlayersAsync(string query,
            string cursor = null, int limit = 0, CancellationToken cancellationToken = default,
            PlayerSearchStatus status = PlayerSearchStatus.Active)
        {
            var parameters = new Dictionary<string, string> { ["q"] = query ?? string.Empty };
            if (status != PlayerSearchStatus.Active)
                parameters["status"] = status.ToString();
            var json = await Api.GetAsync<string>("/players", queryParams: PageQuery.With(parameters, cursor, limit),
                cancellationToken: cancellationToken);
            return PageResult<PlayerSearchResult>.Parse(json);
        }

        // The options rarely change, so they are loaded once per run.
        public async UniTask<PlayerAppearanceOptions> GetAppearanceOptionsAsync(
            CancellationToken cancellationToken = default)
        {
            if (_options != null)
                return _options;
            var json = await Api.GetAsync<string>("/players/appearances", cancellationToken: cancellationToken);
            return _options = JsonConvert.DeserializeObject<PlayerAppearanceOptions>(json) ?? new PlayerAppearanceOptions();
        }

        // Changes the signed-in player's profile; null leaves a field unchanged.
        public async UniTask UpdateMyProfileAsync(string name, string avatarId,
            string backgroundId, CancellationToken cancellationToken = default)
        {
            var body = JsonConvert.SerializeObject(new { name, avatarId, backgroundId },
                new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });
            await Api.PatchJsonAsync<string>("/players/me/profile", body, cancellationToken);
        }
    }
}

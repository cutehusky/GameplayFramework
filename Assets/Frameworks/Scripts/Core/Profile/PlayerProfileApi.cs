using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Auth.Services;
using Frameworks.Scripts.Utils;
using Newtonsoft.Json;

namespace Frameworks.Scripts.Core.Profile
{
    // A player's public profile from /players/me/profile or /players/{id}/profile.
    public sealed class PlayerProfileInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string AvatarId { get; set; }
        public string BackgroundId { get; set; }
    }

    // Search and batch results include the caller's relationship to the player.
    public sealed class PlayerSearchResult
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string AvatarId { get; set; }
        public string BackgroundId { get; set; }
        public bool IsFriend { get; set; }
        public bool IsBlocked { get; set; }
    }

    public enum PlayerSearchStatus
    {
        Active,
        Banned
    }

    // The avatars and backgrounds players can choose from (GET /players/appearances).
    public sealed class PlayerAppearanceOptions
    {
        public List<string> Avatars { get; set; } = new();
        public List<string> Backgrounds { get; set; } = new();
        public string DefaultAvatar { get; set; }
        public string DefaultBackground { get; set; }
        public int NameMinLength { get; set; } = 3;
        public int NameMaxLength { get; set; } = 32;
    }

    public sealed class PlayerSettingsInfo
    {
        public bool CanReceiveFriendRequests { get; set; }
        public bool CanReceiveMessagesFromNonFriends { get; set; }
        public bool CanJoinToIndividualGroupChatRooms { get; set; }
        public bool CanReceiveGroupInvites { get; set; }
        public bool CanOtherPlayersSeeFriends { get; set; }
    }

    // Client for the backend player profile API. Uses the signed-in AuthService client.
    public static class PlayerProfileApi
    {
        // Shortest name query the backend accepts (a whole player ID is always accepted).
        public const int SearchMinLength = 2;

        private static PlayerAppearanceOptions _options;

        // Raised after the signed-in player changes their profile, so open pages (e.g. Home) can update.
        public static event Action<PlayerProfileInfo> ProfileUpdated;

        private static BackendApiClient Api =>
            AuthService.Instance.ApiClient ?? throw new InvalidOperationException("Sign in before using profiles.");

        public static async UniTask<PlayerProfileInfo> GetMyProfileAsync(CancellationToken cancellationToken = default)
        {
            var json = await Api.GetAsync<string>("/players/me/profile", cancellationToken: cancellationToken);
            return JsonConvert.DeserializeObject<PlayerProfileInfo>(json);
        }

        public static async UniTask<PlayerSettingsInfo> GetMySettingsAsync(CancellationToken cancellationToken = default)
        {
            var json = await Api.GetAsync<string>("/players/me/settings", cancellationToken: cancellationToken);
            return JsonConvert.DeserializeObject<PlayerSettingsInfo>(json);
        }

        public static async UniTask UpdateMySettingsAsync(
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

        public static async UniTask<PlayerProfileInfo> GetProfileAsync(string playerId,
            CancellationToken cancellationToken = default)
        {
            var json = await Api.GetAsync<string>($"/players/{Uri.EscapeDataString(playerId)}/profile",
                cancellationToken: cancellationToken);
            return JsonConvert.DeserializeObject<PlayerProfileInfo>(json);
        }

        public static async UniTask<PlayerSearchResult[]> GetPlayersAsync(Guid[] playerIds,
            CancellationToken cancellationToken = default) =>
            JsonConvert.DeserializeObject<PlayerSearchResult[]>(await Api.PostJsonAsync<string>(
                "/players/batch", JsonConvert.SerializeObject(new { playerIds }), cancellationToken));

        // Matches name terms, fragments, or a player ID. Blocks in either direction set IsBlocked.
        public static async UniTask<PageResult<PlayerSearchResult>> SearchPlayersAsync(string query,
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
        public static async UniTask<PlayerAppearanceOptions> GetAppearanceOptionsAsync(
            CancellationToken cancellationToken = default)
        {
            if (_options != null)
                return _options;
            var json = await Api.GetAsync<string>("/players/appearances", cancellationToken: cancellationToken);
            return _options = JsonConvert.DeserializeObject<PlayerAppearanceOptions>(json) ?? new PlayerAppearanceOptions();
        }

        // Changes the signed-in player's profile; null leaves a field unchanged.
        public static async UniTask UpdateMyProfileAsync(string name, string avatarId,
            string backgroundId, CancellationToken cancellationToken = default)
        {
            var body = JsonConvert.SerializeObject(new { name, avatarId, backgroundId },
                new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });
            await Api.PatchJsonAsync<string>("/players/me/profile", body, cancellationToken);
        }

        // Refreshes the cached session and the pages that display it after the profile is saved.
        internal static async UniTask<PlayerProfileInfo> RefreshMyProfileAsync(CancellationToken cancellationToken)
        {
            var session = await AuthService.Instance.GetPlayerSessionAsync(forceRefresh: true,
                cancellationToken: cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var profile = new PlayerProfileInfo
            {
                Id = session.PlayerId,
                Name = session.Name,
                AvatarId = session.AvatarId,
                BackgroundId = session.BackgroundId
            };
            ProfileUpdated?.Invoke(profile);
            return profile;
        }
    }
}

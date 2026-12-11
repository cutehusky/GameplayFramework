using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Auth.Services;
using Frameworks.Scripts.Utils;
using Newtonsoft.Json;

namespace Frameworks.Scripts.Core.Profile
{
    // A player's public profile, as returned by /players/me and /players/{id}.
    public sealed class PlayerProfileInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string AvatarId { get; set; }
        public string BackgroundId { get; set; }
    }

    // A player found by GET /players?q=: the public profile plus whether the caller and this player are friends.
    public sealed class PlayerSearchResult
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string AvatarId { get; set; }
        public string BackgroundId { get; set; }
        public bool IsFriend { get; set; }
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
            var json = await Api.GetAsync<string>("/players/me", cancellationToken: cancellationToken);
            return JsonConvert.DeserializeObject<PlayerProfileInfo>(json);
        }

        public static async UniTask<PlayerProfileInfo> GetProfileAsync(string playerId,
            CancellationToken cancellationToken = default)
        {
            var json = await Api.GetAsync<string>($"/players/{Uri.EscapeDataString(playerId)}",
                cancellationToken: cancellationToken);
            return JsonConvert.DeserializeObject<PlayerProfileInfo>(json);
        }

        // One page of active players whose name contains query (case-insensitive), or the player with that ID,
        // sorted by name. Leaves out the caller and players blocked either way.
        public static async UniTask<PageResult<PlayerSearchResult>> SearchPlayersAsync(string query,
            string cursor = null, int limit = 0, CancellationToken cancellationToken = default)
        {
            var parameters = new Dictionary<string, string> { ["q"] = query ?? string.Empty };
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

        // Changes the signed-in player's profile; null leaves a field unchanged. Returns the updated profile.
        public static async UniTask<PlayerProfileInfo> UpdateMyProfileAsync(string name, string avatarId,
            string backgroundId, CancellationToken cancellationToken = default)
        {
            var body = JsonConvert.SerializeObject(new { name, avatarId, backgroundId },
                new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });
            var json = await Api.PatchJsonAsync<string>("/players/me", body, cancellationToken);
            var profile = JsonConvert.DeserializeObject<PlayerProfileInfo>(json);
            // Keeps the cached session (name shown elsewhere) in step with the backend.
            await AuthService.Instance.GetPlayerSessionAsync(forceRefresh: true, cancellationToken: cancellationToken);
            ProfileUpdated?.Invoke(profile);
            return profile;
        }
    }
}

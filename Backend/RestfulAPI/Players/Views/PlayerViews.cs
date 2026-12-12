using Service.PlayerModule.Views;

namespace RestfulAPI.Players.Views;

// Response shapes of the player endpoints.

// GET /players?q=: a public profile plus whether the caller and this player are friends.
public sealed record PlayerSearchView(Guid Id, string Name, string AvatarId, string BackgroundId, bool IsFriend);

// The avatars and profile backgrounds players can choose from.
public sealed record PlayerAppearanceView(
    IReadOnlyList<string> Avatars,
    IReadOnlyList<string> Backgrounds,
    string DefaultAvatar,
    string DefaultBackground,
    int NameMinLength,
    int NameMaxLength);

internal static class PlayerViews
{
    public static PlayerSearchView ToSearchView(this PlayerProfileView playerProfile, bool isFriend) =>
        new(playerProfile.Id, playerProfile.Name, playerProfile.AvatarId, playerProfile.BackgroundId, isFriend);
}

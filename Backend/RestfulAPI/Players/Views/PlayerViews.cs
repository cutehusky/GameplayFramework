using Service.PlayerModule.Views;

namespace RestfulAPI.Players.Views;

// Response shapes of the player endpoints.

// Search and batch results include the caller's relationship to the player.
public sealed record PlayerSearchView(Guid Id, string Name, string AvatarId, string BackgroundId, bool IsFriend, bool IsBlocked);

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
    public static PlayerSearchView ToSearchView(this (PlayerProfileView Player, bool IsFriend, bool IsBlocked) item) =>
        new(item.Player.Id, item.Player.Name, item.Player.AvatarId, item.Player.BackgroundId, item.IsFriend, item.IsBlocked);
}

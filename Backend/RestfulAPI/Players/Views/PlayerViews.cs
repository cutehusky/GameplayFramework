using Service.PlayerModule.Models;

namespace RestfulAPI.Players.Views;

// Response and request shapes of the player endpoints.

// Id is the gameplay player id (used by matchmaking, friends and groups), not the auth id.
// AvatarId and BackgroundId are ids from GET /players/appearances.
public sealed record PlayerView(Guid Id, string Name, string AvatarId, string BackgroundId);

// PATCH /players/me: fields left out (null) are not changed.
public sealed record UpdatePlayerRequest(string? Name, string? AvatarId, string? BackgroundId);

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
    public static PlayerView ToView(this Player player) =>
        new(player.Id, player.Name, player.AvatarId, player.BackgroundId);
}

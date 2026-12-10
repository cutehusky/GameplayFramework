using Service.PlayerModule.Models;

namespace RestfulAPI.Players.Views;

// Response shapes of the player endpoints.

// Id is the gameplay player id (used by matchmaking, friends and groups), not the auth id.
public sealed record PlayerView(Guid Id, string Name);

internal static class PlayerViews
{
    public static PlayerView ToView(this Player player) => new(player.Id, player.Name);
}

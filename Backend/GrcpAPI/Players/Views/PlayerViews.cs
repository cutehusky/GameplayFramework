using GrcpAPI.Players.Dtos;
using Service.PlayerModule.Models;

namespace GrcpAPI.Players.Views;

// Maps players to the reply messages of players.proto (Dtos/players.proto).
internal static class PlayerViews
{
    public static PlayerReply ToReply(this Player player) => new()
    {
        Id = player.Id.ToString("D"),
        Name = player.Name,
        AvatarId = player.AvatarId,
        BackgroundId = player.BackgroundId
    };
}

using Service.PlayerModule.Models;

namespace Service.PlayerModule.Views;

// Id is the gameplay player ID. AvatarId and BackgroundId come from the profile policy.
public sealed record PlayerProfileView(Guid Id, string Name, string AvatarId, string BackgroundId)
{
    internal static PlayerProfileView From(Player player) =>
        new(player.Id, player.Name, player.AvatarId, player.BackgroundId);
}

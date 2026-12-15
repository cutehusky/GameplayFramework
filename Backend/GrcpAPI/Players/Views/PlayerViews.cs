using GrcpAPI.Players.Dtos;
using Service.PlayerModule.Models;
using Service.PlayerModule.Views;

namespace GrcpAPI.Players.Views;

// Maps players to the reply messages of players.proto (Dtos/players.proto).
internal static class PlayerViews
{
    public static PlayerSearchResult ToSearchResult(this (PlayerProfileView Player, bool IsFriend, bool IsBlocked) item) =>
        new() { Player = item.Player.ToReply(), IsFriend = item.IsFriend, IsBlocked = item.IsBlocked };

    public static PlayerProfileReply ToReply(this PlayerProfileView playerProfile) => new()
    {
        Id = playerProfile.Id.ToString("D"),
        Name = playerProfile.Name,
        AvatarId = playerProfile.AvatarId,
        BackgroundId = playerProfile.BackgroundId
    };

    public static PlayerSettingsReply ToReply(this PlayerSettings settings) => new()
    {
        CanReceiveFriendRequests = settings.CanReceiveFriendRequests,
        CanReceiveMessagesFromNonFriends = settings.CanReceiveMessagesFromNonFriends,
        CanJoinToIndividualGroupChatRooms = settings.CanJoinToIndividualGroupChatRooms,
        CanReceiveGroupInvites = settings.CanReceiveGroupInvites,
        CanOtherPlayersSeeFriends = settings.CanOtherPlayersSeeFriends
    };
}

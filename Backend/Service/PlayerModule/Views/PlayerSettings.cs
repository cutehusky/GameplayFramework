using Service.PlayerModule.Models;

namespace Service.PlayerModule.Views;

public sealed record PlayerSettings(
    bool CanReceiveFriendRequests,
    bool CanReceiveMessagesFromNonFriends,
    bool CanJoinToIndividualGroupChatRooms,
    bool CanReceiveGroupInvites,
    bool CanOtherPlayersSeeFriends)
{
    public static PlayerSettings From(Player player) => new(
        player.CanReceiveFriendRequests, player.CanReceiveMessagesFromNonFriends,
        player.CanJoinToIndividualGroupChatRooms, player.CanReceiveGroupInvites, player.CanOtherPlayersSeeFriends);
}
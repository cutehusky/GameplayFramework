namespace Service.PlayerModule.Dtos;

public sealed record UpdatePlayerSettings(
    bool? CanReceiveFriendRequests,
    bool? CanReceiveMessagesFromNonFriends,
    bool? CanJoinToIndividualGroupChatRooms,
    bool? CanReceiveGroupInvites,
    bool? CanOtherPlayersSeeFriends);
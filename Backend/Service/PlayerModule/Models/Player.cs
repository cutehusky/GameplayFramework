using System.ComponentModel.DataAnnotations;
using Service.SocialModule.Models;

namespace Service.PlayerModule.Models;


public class Player
{
    public Guid Id { get; set; }
    [MaxLength(PlayerModelLimits.AuthIdMaxLength)]
    public required string AuthId { get; set; }
    [MaxLength(PlayerModelLimits.NameColumnMaxLength)]
    public required string Name { get; set; }

    // Ids from IUserProfilePolicy.GetAllAvatars / GetAllBackgrounds; new players get its defaults.
    [MaxLength(PlayerModelLimits.AvatarIdMaxLength)]
    public required string AvatarId { get; set; }
    [MaxLength(PlayerModelLimits.BackgroundIdMaxLength)]
    public required string BackgroundId { get; set; }

    public List<GroupMember> GroupMemberships { get; set; } = new();
    
    public required PlayerStatus Status { get; set; } = PlayerStatus.Active;
    
    public bool CanReceiveFriendRequests { get; set; } = true;
    
    // cant create new direct message rooms with players who are not friends, if false.
    // don't block existing direct message rooms with non-friends, if false.
    public bool CanReceiveMessagesFromNonFriends { get; set; } = true;
    public bool CanJoinToIndividualGroupChatRooms { get; set; } = true;
    
    public bool CanReceiveGroupInvites { get; set; } = true;
    public bool CanOtherPlayersSeeFriends { get; set; } = true;
}

public enum PlayerStatus
{
    Active,
    Banned,
}
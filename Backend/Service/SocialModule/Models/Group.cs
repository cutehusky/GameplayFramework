using System.ComponentModel.DataAnnotations;
using Service.ChatModule.Models;
using Service.PlayerModule.Models;

namespace Service.SocialModule.Models;

public class Group
{
    public Guid Id { get; set; }
    [MaxLength(GroupModelLimits.NameMaxLength)]
    public required string Name { get; set; }
    [MaxLength(GroupModelLimits.DescriptionMaxLength)]
    public required string Description { get; set; }

    public required Guid OwnerId { get; set; }
    public Player Owner { get; set; } = null!;

    public required DateTime CreatedAt { get; set; }

    // GroupVisibility.Public or Private.
    [MaxLength(GroupVisibility.MaxLength)]
    public required string Visibility { get; set; }

    public List<GroupMember> Members { get; set; } = [];
    
    public required Guid ChatRoomId { get; set; }
    public ChatRoom ChatRoom { get; set; } = null!;
}

public class GroupMember
{
    public required Guid GroupId { get; set; }
    public Group Group { get; set; } = null!;

    public required Guid PlayerId { get; set; }
    public Player Player { get; set; } = null!;

    // One of IGroupPolicy.GetAllMemberRoles(). The owner's row is IGroupPolicy.OwnerRole and matches Group.OwnerId.
    [MaxLength(GroupModelLimits.MemberRoleMaxLength)]
    public required string Role { get; set; }
    public required DateTime JoinedAt { get; set; }
}

public class GroupInvitation
{
    public required Guid Id { get; set; }

    public required Guid GroupId { get; set; }
    public Group Group { get; set; } = null!;

    public required Guid InviterId { get; set; }
    public Player Inviter { get; set; } = null!;

    // The role the invitee gets on accepting (IGroupPolicy.MemberRole unless another role was asked for).
    [MaxLength(GroupModelLimits.MemberRoleMaxLength)]
    public required string Role { get; set; }
    [MaxLength(GroupModelLimits.MessageMaxLength)]
    public required string Message { get; set; } = string.Empty;

    public required Guid InviteeId { get; set; }
    public Player Invitee { get; set; } = null!;

    public required DateTime CreatedAt { get; set; }
    public DateTime? AcceptedAt { get; set; }
    public DateTime? RejectedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
}

public class GroupJoinRequest
{
    public required Guid Id { get; set; }

    public required Guid GroupId { get; set; }
    public Group Group { get; set; } = null!;

    [MaxLength(GroupModelLimits.MessageMaxLength)]
    public required string Message { get; set; } = string.Empty;

    public required Guid RequesterId { get; set; }
    public Player Requester { get; set; } = null!;

    public required DateTime CreatedAt { get; set; }
    public DateTime? AcceptedAt { get; set; }
    public DateTime? RejectedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
}
using System.ComponentModel.DataAnnotations;
using Service.PlayerModule.Models;

namespace Service.SocialModule.Models;

public class Group
{
    public Guid Id { get; set; }
    [MaxLength(GroupLimits.NameMaxLength)]
    public required string Name { get; set; }
    [MaxLength(GroupLimits.DescriptionMaxLength)]
    public required string Description { get; set; }

    public required Guid OwnerId { get; set; }
    public Player Owner { get; set; } = null!;

    public required DateTime CreatedAt { get; set; }

    public List<GroupMember> Members { get; set; } = [];
}

public class GroupMember
{
    public required Guid GroupId { get; set; }
    public Group Group { get; set; } = null!;

    public required Guid PlayerId { get; set; }
    public Player Player { get; set; } = null!;

    // One of GroupRoles. The owner's row is GroupRoles.Owner and matches Group.OwnerId.
    [MaxLength(16)]
    public required string Role { get; set; } = GroupRoles.Member;
    public required DateTime JoinedAt { get; set; }
}

public class GroupInvitation
{
    public required Guid Id { get; set; }

    public required Guid GroupId { get; set; }
    public Group Group { get; set; } = null!;

    public required Guid InviterId { get; set; }
    public Player Inviter { get; set; } = null!;

    // The role the invitee gets on accepting: Member, or Admin when the owner invited.
    [MaxLength(16)]
    public string Role { get; set; } = GroupRoles.Member;
    [MaxLength(GroupLimits.MessageMaxLength)]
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

    [MaxLength(GroupLimits.MessageMaxLength)]
    public required string Message { get; set; } = string.Empty;

    public required Guid RequesterId { get; set; }
    public Player Requester { get; set; } = null!;

    public required DateTime CreatedAt { get; set; }
    public DateTime? AcceptedAt { get; set; }
    public DateTime? RejectedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
}

public static class GroupRoles
{
    public const string Owner = "Owner";
    public const string Admin = "Admin";
    public const string Member = "Member";
}

public static class GroupLimits
{
    public const int NameMinLength = 3;
    public const int NameMaxLength = 32;
    public const int DescriptionMaxLength = 500;
    public const int MessageMaxLength = 200;
    public const int SearchPageSize = 20;
}

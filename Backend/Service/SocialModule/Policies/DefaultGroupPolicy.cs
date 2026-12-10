using Microsoft.EntityFrameworkCore;
using Service.PlayerModule.Models;
using Service.SocialModule.Models;
using Service.SocialModule.Services;

namespace Service.SocialModule.Policies;


// Fixed limits from configuration (section "Groups"). Pending invitations and join requests don't count.
public sealed class DefaultGroupPolicy(AppDbContext db, DefaultGroupPolicyOptions options) : IGroupPolicy
{
    public int MaxMembersPerGroup => options.MaxMembersPerGroup;
    public int MaxGroupsPerPlayer => options.MaxGroupsPerPlayer;

    public string OwnerRole => DefaultGroupRoles.Owner;
    public string AdminRole => DefaultGroupRoles.Admin;
    public string MemberRole => DefaultGroupRoles.Member;

    private static readonly IReadOnlyList<string> AllRoles =
        [DefaultGroupRoles.Owner, DefaultGroupRoles.Admin, DefaultGroupRoles.Member];

    public IReadOnlyList<string> GetAllMemberRoles() => AllRoles;

    private static readonly IReadOnlyList<string> AllActions =
    [
        GroupAction.EditGroup, GroupAction.DeleteGroup, GroupAction.Invite, GroupAction.InviteAdmin,
        GroupAction.CancelInvitation, GroupAction.ViewInvitations, GroupAction.ViewJoinRequests,
        GroupAction.AcceptJoinRequest, GroupAction.RejectJoinRequest, GroupAction.RemoveMember,
        GroupAction.RemoveAdmin, GroupAction.SetMemberRole, GroupAction.TransferOwnership,
    ];

    public IReadOnlyList<string> GetAllActions() => AllActions;

    // Owner: everything. Admin: edit, invite members, handle invitations and join requests, remove members.
    // Member: nothing.
    public bool AllowAction(string currentRole, Player player, string action) => action switch
    {
        GroupAction.DeleteGroup or GroupAction.InviteAdmin or GroupAction.RemoveAdmin
            or GroupAction.SetMemberRole or GroupAction.TransferOwnership => currentRole == DefaultGroupRoles.Owner,
        GroupAction.EditGroup or GroupAction.Invite or GroupAction.CancelInvitation or GroupAction.ViewInvitations
            or GroupAction.ViewJoinRequests or GroupAction.AcceptJoinRequest or GroupAction.RejectJoinRequest
            or GroupAction.RemoveMember => currentRole is DefaultGroupRoles.Owner or DefaultGroupRoles.Admin,
        _ => false
    };

    // GroupLimits.NameMinLength-NameMaxLength characters, no control characters.
    public bool ValidateName(string name, out string? error)
    {
        if (name.Length is < GroupModelLimits.NameMinLength or > GroupModelLimits.NameMaxLength)
            error = $"The group name must be {GroupModelLimits.NameMinLength}-{GroupModelLimits.NameMaxLength} characters.";
        else if (name.Any(char.IsControl))
            error = "The group name cannot contain control characters.";
        else
            error = null;
        return error is null;
    }

    // Optional (may be empty), at most GroupLimits.DescriptionMaxLength characters.
    public bool ValidateDescription(string description, out string? error)
    {
        error = description.Length > GroupModelLimits.DescriptionMaxLength
            ? $"The description must be at most {GroupModelLimits.DescriptionMaxLength} characters."
            : null;
        return error is null;
    }

    // Exactly Admin or Member (case-sensitive), in any group and for any member.
    public bool ValidateAssignableRole(Guid groupId, Guid playerId, string role, out string? error)
    {
        error = role is DefaultGroupRoles.Admin or DefaultGroupRoles.Member
            ? null
            : $"role must be {DefaultGroupRoles.Admin} or {DefaultGroupRoles.Member}.";
        return error is null;
    }

    public Task CheckCreateGroupAsync(Guid playerId, CancellationToken token) =>
        EnsurePlayerHasRoomAsync(playerId, $"You can be in at most {MaxGroupsPerPlayer} groups.", token);

    public async Task CheckInviteAsync(Guid groupId, Guid inviterId, Guid inviteeId, CancellationToken token)
    {
        await EnsureGroupHasRoomAsync(groupId, token);
        await EnsurePlayerHasRoomAsync(inviteeId,
            $"That player is already in the maximum number of groups ({MaxGroupsPerPlayer}).", token);
    }

    public async Task CheckJoinRequestAsync(Guid groupId, Guid requesterId, CancellationToken token)
    {
        await EnsureGroupHasRoomAsync(groupId, token);
        await EnsurePlayerHasRoomAsync(requesterId, $"You can be in at most {MaxGroupsPerPlayer} groups.", token);
    }

    public async Task CheckJoinAsync(Guid groupId, Guid playerId, CancellationToken token)
    {
        await EnsureGroupHasRoomAsync(groupId, token);
        await EnsurePlayerHasRoomAsync(playerId,
            $"The player is already in the maximum number of groups ({MaxGroupsPerPlayer}).", token);
    }

    private async Task EnsureGroupHasRoomAsync(Guid groupId, CancellationToken token)
    {
        if (await db.GroupMembers.CountAsync(m => m.GroupId == groupId, token) >= MaxMembersPerGroup)
            throw new GroupException(409, $"The group is full ({MaxMembersPerGroup} members).");
    }

    private async Task EnsurePlayerHasRoomAsync(Guid playerId, string message, CancellationToken token)
    {
        if (await db.GroupMembers.CountAsync(m => m.PlayerId == playerId, token) >= MaxGroupsPerPlayer)
            throw new GroupException(409, message);
    }
}
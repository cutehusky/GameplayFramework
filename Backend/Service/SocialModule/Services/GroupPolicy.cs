using Microsoft.EntityFrameworkCore;
using Service.PlayerModule.Models;
using Service.SocialModule.Models;

namespace Service.SocialModule.Services;

// Actions a member can try in their group; IGroupPolicy.Allow decides by the member's role.
// Where the target matters, it is part of the action (InviteAdmin vs Invite, RemoveAdmin vs RemoveMember).
public enum GroupAction
{
    EditGroup,
    DeleteGroup,
    Invite,
    InviteAdmin,
    // Withdraw someone else's invitation (the inviter can always withdraw their own).
    CancelInvitation,
    ViewInvitations,
    ViewJoinRequests,
    AcceptJoinRequest,
    RejectJoinRequest,
    RemoveMember,
    RemoveAdmin,
    SetMemberRole,
    TransferOwnership,
}

// Permissions and membership limits for groups. GroupService calls these checks inside its transaction, after taking the
// group lock and the affected player's lock (see GroupService), so counts read here can't change before commit.
// Throw GroupService.GroupException to refuse. Replace the registration to plug in game-specific rules.
public interface IGroupPolicy
{
    // Whether a member with currentRole (Owner, Admin or Member) may do the action. player is that member.
    // Fixed rules stay in GroupService regardless: the owner can't leave, be removed or have their role
    // changed, and ownership only moves by TransferOwnership to a current member.
    bool Allow(string currentRole, Player player, GroupAction action);

    // Shown to clients (GroupView.MaxMembers).
    int MaxMembersPerGroup { get; }
    int MaxGroupsPerPlayer { get; }

    // Before creating a group; the creator becomes its owner (and a member).
    Task CheckCreateGroupAsync(Guid playerId, CancellationToken token);
    // Before creating an invitation. Accepting it is checked again with CheckJoinAsync.
    Task CheckInviteAsync(Guid groupId, Guid inviterId, Guid inviteeId, CancellationToken token);
    // Before creating a join request. Accepting it is checked again with CheckJoinAsync.
    Task CheckJoinRequestAsync(Guid groupId, Guid requesterId, CancellationToken token);
    // Before adding a member, when an invitation or join request is accepted.
    Task CheckJoinAsync(Guid groupId, Guid playerId, CancellationToken token);
}

public sealed class GroupPolicyOptions
{
    public const string SectionName = "Groups";

    public int MaxMembersPerGroup { get; set; } = 50;
    // Counts every group the player belongs to, including ones they own.
    public int MaxGroupsPerPlayer { get; set; } = 5;

    public void Validate()
    {
        if (MaxMembersPerGroup < 1 || MaxGroupsPerPlayer < 1)
            throw new InvalidOperationException("Groups:MaxMembersPerGroup and Groups:MaxGroupsPerPlayer must be at least 1.");
    }
}

// Fixed limits from configuration (section "Groups"). Pending invitations and join requests don't count.
public class DefaultGroupPolicy(AppDbContext db, GroupPolicyOptions options) : IGroupPolicy
{
    public int MaxMembersPerGroup => options.MaxMembersPerGroup;
    public int MaxGroupsPerPlayer => options.MaxGroupsPerPlayer;

    // Owner: everything. Admin: edit, invite members, handle invitations and join requests, remove members.
    // Member: nothing.
    public virtual bool Allow(string currentRole, Player player, GroupAction action) => action switch
    {
        GroupAction.DeleteGroup or GroupAction.InviteAdmin or GroupAction.RemoveAdmin
            or GroupAction.SetMemberRole or GroupAction.TransferOwnership => currentRole == GroupRoles.Owner,
        GroupAction.EditGroup or GroupAction.Invite or GroupAction.CancelInvitation or GroupAction.ViewInvitations
            or GroupAction.ViewJoinRequests or GroupAction.AcceptJoinRequest or GroupAction.RejectJoinRequest
            or GroupAction.RemoveMember => currentRole is GroupRoles.Owner or GroupRoles.Admin,
        _ => false
    };

    public virtual Task CheckCreateGroupAsync(Guid playerId, CancellationToken token) =>
        EnsurePlayerHasRoomAsync(playerId, $"You can be in at most {MaxGroupsPerPlayer} groups.", token);

    public virtual async Task CheckInviteAsync(Guid groupId, Guid inviterId, Guid inviteeId, CancellationToken token)
    {
        await EnsureGroupHasRoomAsync(groupId, token);
        await EnsurePlayerHasRoomAsync(inviteeId,
            $"That player is already in the maximum number of groups ({MaxGroupsPerPlayer}).", token);
    }

    public virtual async Task CheckJoinRequestAsync(Guid groupId, Guid requesterId, CancellationToken token)
    {
        await EnsureGroupHasRoomAsync(groupId, token);
        await EnsurePlayerHasRoomAsync(requesterId, $"You can be in at most {MaxGroupsPerPlayer} groups.", token);
    }

    public virtual async Task CheckJoinAsync(Guid groupId, Guid playerId, CancellationToken token)
    {
        await EnsureGroupHasRoomAsync(groupId, token);
        await EnsurePlayerHasRoomAsync(playerId,
            $"The player is already in the maximum number of groups ({MaxGroupsPerPlayer}).", token);
    }

    protected async Task EnsureGroupHasRoomAsync(Guid groupId, CancellationToken token)
    {
        if (await db.GroupMembers.CountAsync(m => m.GroupId == groupId, token) >= MaxMembersPerGroup)
            throw new GroupService.GroupException(409, $"The group is full ({MaxMembersPerGroup} members).");
    }

    protected async Task EnsurePlayerHasRoomAsync(Guid playerId, string message, CancellationToken token)
    {
        if (await db.GroupMembers.CountAsync(m => m.PlayerId == playerId, token) >= MaxGroupsPerPlayer)
            throw new GroupService.GroupException(409, message);
    }
}

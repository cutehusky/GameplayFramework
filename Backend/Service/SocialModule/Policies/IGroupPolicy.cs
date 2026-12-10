using Service.PlayerModule.Models;

namespace Service.SocialModule.Policies;

// Actions a member can try in their group (plain strings); IGroupPolicy.AllowAction decides by the member's role.
// Where the target matters, it is part of the action (InviteAdmin vs Invite, RemoveAdmin vs RemoveMember).
public static class GroupAction
{
    public const string EditGroup = "EditGroup";
    public const string DeleteGroup = "DeleteGroup";
    public const string Invite = "Invite";
    public const string InviteAdmin = "InviteAdmin";
    // Withdraw someone else's invitation (the inviter can always withdraw their own).
    public const string CancelInvitation = "CancelInvitation";
    public const string ViewInvitations = "ViewInvitations";
    public const string ViewJoinRequests = "ViewJoinRequests";
    public const string AcceptJoinRequest = "AcceptJoinRequest";
    public const string RejectJoinRequest = "RejectJoinRequest";
    public const string RemoveMember = "RemoveMember";
    public const string RemoveAdmin = "RemoveAdmin";
    public const string SetMemberRole = "SetMemberRole";
    public const string TransferOwnership = "TransferOwnership";
}

// Permissions and membership limits for groups. GroupService calls these checks inside its transaction, after taking the
// group lock and the affected player's lock (see GroupService), so counts read here can't change before commit.
// Throw GroupService.GroupException to refuse. Replace the registration to plug in game-specific rules.
public interface IGroupPolicy
{
    // Whether a member with currentRole (Owner, Admin or Member) may do the action. player is that member.
    // Fixed rules stay in GroupService regardless: the owner can't leave, be removed or have their role
    // changed, and ownership only moves by TransferOwnership to a current member.
    bool AllowAction(string currentRole, Player player, string action);

    // Group name and description checks, for creating and editing a group. Values arrive trimmed
    // (a missing description is empty). Return false with a player-facing reason in error to refuse.
    // GroupLimits.NameMaxLength / DescriptionMaxLength stay a hard cap: they are the column sizes.
    bool ValidateName(string name, out string? error);
    bool ValidateDescription(string description, out string? error);

    // Whether role (the client's text, trimmed; case-sensitive) can be given to a member (SetMemberRole)
    // or used for an invitation in groupId. playerId is the member changing the role or sending the
    // invitation; whether they may do that at all is AllowAction's decision. The role is stored as is. GroupService has already refused OwnerRole:
    // ownership only moves by TransferOwnership. Return false with a player-facing reason to refuse.
    bool ValidateAssignableRole(Guid groupId, Guid playerId, string role, out string? error);

    // Role names stored in GroupMember.Role / GroupInvitation.Role (at most GroupModelLimits.MemberRoleMaxLength characters each).
    // GroupService only knows roles through these: the owner's row is OwnerRole, a transferred-away owner
    // becomes AdminRole, an invitation for AdminRole needs GroupAction.InviteAdmin, and new members
    // (invitations without a role, accepted join requests) get MemberRole.
    string OwnerRole { get; }
    string AdminRole { get; }
    string MemberRole { get; }
    // Every role a member can have, highest first (OwnerRole first). Used to sort member lists.
    IReadOnlyList<string> GetAllMemberRoles();
    // Every action AllowAction knows: the GroupAction names GroupService asks about, plus any a custom
    // policy adds for its own features.
    IReadOnlyList<string> GetAllActions();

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
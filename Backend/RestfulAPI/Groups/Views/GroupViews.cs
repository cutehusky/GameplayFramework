using Service.SocialModule.Models;
using static RestfulAPI.Timestamps;

namespace RestfulAPI.Groups.Views;

// Response shapes of the group endpoints. Timestamps are Unix milliseconds.

// MyRole is the caller's role (Owner, Admin, Member) in the caller's own groups and in search results
// for groups the caller is in; otherwise null.
// ChatRoomId is the group's chat room (created with the group). Visibility: Public or Private.
public sealed record GroupView(
    Guid Id,
    string Name,
    string Description,
    Guid OwnerId,
    string OwnerName,
    int MemberCount,
    int MaxMembers,
    long CreatedAt,
    string? MyRole,
    Guid ChatRoomId,
    string Visibility);

// Roles: every role a member can have, highest first (IGroupPolicy.GetAllMemberRoles).
// MemberRole is what new members get; AdminRole is what TransferOwnership leaves the old owner with.
public sealed record GroupRolesView(IReadOnlyList<string> Roles, string OwnerRole, string AdminRole, string MemberRole);

// Every action IGroupPolicy.AllowAction knows (IGroupPolicy.GetAllActions).
public sealed record GroupActionsView(IReadOnlyList<string> Actions);

public sealed record GroupMemberView(Guid PlayerId, string Name, string Role, long JoinedAt);

// Status: pending, accepted, rejected or cancelled.
public sealed record GroupInvitationView(
    Guid Id,
    Guid GroupId,
    string GroupName,
    Guid InviterId,
    string InviterName,
    Guid InviteeId,
    string InviteeName,
    string Role,
    string Message,
    string Status,
    long CreatedAt);

public sealed record GroupJoinRequestView(
    Guid Id,
    Guid GroupId,
    string GroupName,
    Guid RequesterId,
    string RequesterName,
    string Message,
    string Status,
    long CreatedAt);

internal static class GroupViews
{
    // maxMembers: IGroupPolicy.MaxMembersPerGroup (GroupService.MaxMembersPerGroup).
    public static GroupView ToView(this Group group, int memberCount, int maxMembers, string? myRole = null) => new(
        group.Id, group.Name, group.Description, group.OwnerId, group.Owner.Name, memberCount,
        maxMembers, UnixMs(group.CreatedAt), myRole, group.ChatRoom?.Id ?? Guid.Empty, group.Visibility);

    public static GroupMemberView ToView(this GroupMember member) =>
        new(member.PlayerId, member.Player.Name, member.Role, UnixMs(member.JoinedAt));

    public static GroupInvitationView ToView(this GroupInvitation invitation) => new(
        invitation.Id, invitation.GroupId, invitation.Group.Name,
        invitation.InviterId, invitation.Inviter.Name, invitation.InviteeId, invitation.Invitee.Name,
        invitation.Role, invitation.Message,
        StatusOf(invitation.AcceptedAt, invitation.RejectedAt, invitation.CancelledAt),
        UnixMs(invitation.CreatedAt));

    public static GroupJoinRequestView ToView(this GroupJoinRequest request) => new(
        request.Id, request.GroupId, request.Group.Name, request.RequesterId, request.Requester.Name,
        request.Message, StatusOf(request.AcceptedAt, request.RejectedAt, request.CancelledAt),
        UnixMs(request.CreatedAt));

    private static string StatusOf(DateTime? acceptedAt, DateTime? rejectedAt, DateTime? cancelledAt) =>
        acceptedAt != null ? "accepted"
        : rejectedAt != null ? "rejected"
        : cancelledAt != null ? "cancelled"
        : "pending";
}

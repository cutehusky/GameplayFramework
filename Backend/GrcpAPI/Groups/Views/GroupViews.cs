using GrcpAPI.Groups.Dtos;
using Service.Shared;
using Service.SocialModule.Models;
using static GrcpAPI.Timestamps;

namespace GrcpAPI.Groups.Views;

// Maps group models to the reply messages of groups.proto (Dtos/groups.proto).
internal static class GroupViews
{
    // maxMembers: GroupService.MaxMembersPerGroup. myRole: the caller's role, only for their own groups.
    public static GroupInfo ToInfo(this Group group, int memberCount, int maxMembers, string? myRole = null)
    {
        var info = new GroupInfo
        {
            Id = group.Id.ToString("D"),
            Name = group.Name,
            Description = group.Description,
            OwnerId = group.OwnerId.ToString("D"),
            OwnerName = group.Owner.Name,
            MemberCount = memberCount,
            MaxMembers = maxMembers,
            CreatedAt = UnixMs(group.CreatedAt),
            ChatRoomId = (group.ChatRoom?.Id ?? Guid.Empty).ToString("D"),
            Visibility = group.Visibility
        };
        if (myRole is not null) info.MyRole = myRole;
        return info;
    }

    public static MemberInfo ToInfo(this GroupMember member) => new()
    {
        PlayerId = member.PlayerId.ToString("D"),
        Name = member.Player.Name,
        Role = member.Role,
        JoinedAt = UnixMs(member.JoinedAt)
    };

    public static InvitationInfo ToInfo(this GroupInvitation invitation) => new()
    {
        Id = invitation.Id.ToString("D"),
        GroupId = invitation.GroupId.ToString("D"),
        GroupName = invitation.Group.Name,
        InviterId = invitation.InviterId.ToString("D"),
        InviterName = invitation.Inviter.Name,
        InviteeId = invitation.InviteeId.ToString("D"),
        InviteeName = invitation.Invitee.Name,
        Role = invitation.Role,
        Message = invitation.Message,
        Status = StatusOf(invitation.AcceptedAt, invitation.RejectedAt, invitation.CancelledAt),
        CreatedAt = UnixMs(invitation.CreatedAt)
    };

    public static JoinRequestInfo ToInfo(this GroupJoinRequest request) => new()
    {
        Id = request.Id.ToString("D"),
        GroupId = request.GroupId.ToString("D"),
        GroupName = request.Group.Name,
        RequesterId = request.RequesterId.ToString("D"),
        RequesterName = request.Requester.Name,
        Message = request.Message,
        Status = StatusOf(request.AcceptedAt, request.RejectedAt, request.CancelledAt),
        CreatedAt = UnixMs(request.CreatedAt)
    };

    public static InvitationList ToReply(this Page<GroupInvitation> page)
    {
        var reply = new InvitationList { NextCursor = page.NextCursor ?? string.Empty };
        reply.Invitations.AddRange(page.Items.Select(invitation => invitation.ToInfo()));
        return reply;
    }

    public static JoinRequestList ToReply(this Page<GroupJoinRequest> page)
    {
        var reply = new JoinRequestList { NextCursor = page.NextCursor ?? string.Empty };
        reply.Requests.AddRange(page.Items.Select(request => request.ToInfo()));
        return reply;
    }

    // pending, accepted, rejected or cancelled.
    private static string StatusOf(DateTime? acceptedAt, DateTime? rejectedAt, DateTime? cancelledAt) =>
        acceptedAt != null ? "accepted"
        : rejectedAt != null ? "rejected"
        : cancelledAt != null ? "cancelled"
        : "pending";
}

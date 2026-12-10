using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Service.PlayerModule.Services;
using Service.SocialModule.Models;
using GrcpAPI.Groups.Dtos;
using GrcpAPI.Groups.Views;
using GrcpAPI.Services;
using Service.SocialModule.Services;

namespace GrcpAPI.Groups;

// gRPC version of REST /groups. Same services and checks; see GroupEndpoints and GroupService.
[Authorize]
public sealed class GroupsGrpcService(GroupService groups, PlayerService players) : Dtos.Groups.GroupsBase
{
    private static readonly Empty Done = new();

    // ---- Groups ----

    public override async Task<CreateGroupReply> CreateGroup(CreateGroupRequest request, ServerCallContext context)
    {
        var playerId = await PlayerIdAsync(context);
        var groupId = await groups.CreateGroupAsync(playerId, request.Name, request.Description,
            request.HasVisibility ? request.Visibility : null, context.CancellationToken);
        return new CreateGroupReply { GroupId = groupId.ToString("D") };
    }

    public override async Task<GroupList> SearchGroups(SearchGroupsRequest request, ServerCallContext context)
    {
        var list = await groups.SearchGroupsAsync(await PlayerIdAsync(context), request.Query,
            context.CancellationToken);
        var reply = new GroupList();
        reply.Groups.AddRange(list.Select(item =>
            item.Group.ToInfo(item.MemberCount, groups.MaxMembersPerGroup, item.MyRole)));
        return reply;
    }

    public override async Task<GroupList> ListMyGroups(ListMyGroupsRequest request, ServerCallContext context)
    {
        var list = await groups.GetMyGroupsAsync(await PlayerIdAsync(context), context.CancellationToken);
        var reply = new GroupList();
        reply.Groups.AddRange(list.Select(item => item.Group.ToInfo(item.MemberCount, groups.MaxMembersPerGroup, item.Role)));
        return reply;
    }

    public override async Task<GroupInfo> GetGroup(GroupIdRequest request, ServerCallContext context)
    {
        var groupId = GrpcCalls.ParseId(request.GroupId, "group_id");
        await PlayerIdAsync(context);
        var (group, count) = await groups.GetGroupAsync(groupId, context.CancellationToken);
        return group.ToInfo(count, groups.MaxMembersPerGroup);
    }

    public override async Task<RolesReply> GetRoles(GetRolesRequest request, ServerCallContext context)
    {
        await PlayerIdAsync(context);
        var reply = new RolesReply { OwnerRole = groups.OwnerRole, AdminRole = groups.AdminRole, MemberRole = groups.MemberRole };
        reply.Roles.AddRange(groups.GetAllMemberRoles());
        return reply;
    }

    public override async Task<ActionsReply> GetActions(GetActionsRequest request, ServerCallContext context)
    {
        await PlayerIdAsync(context);
        var reply = new ActionsReply();
        reply.Actions.AddRange(groups.GetAllActions());
        return reply;
    }

    public override async Task<Empty> UpdateGroup(UpdateGroupRequest request, ServerCallContext context)
    {
        var groupId = GrpcCalls.ParseId(request.GroupId, "group_id");
        await groups.UpdateGroupAsync(await PlayerIdAsync(context), groupId,
            request.HasName ? request.Name : null,
            request.HasDescription ? request.Description : null,
            request.HasVisibility ? request.Visibility : null,
            context.CancellationToken);
        return Done;
    }

    public override async Task<Empty> DeleteGroup(GroupIdRequest request, ServerCallContext context)
    {
        var groupId = GrpcCalls.ParseId(request.GroupId, "group_id");
        await groups.DeleteGroupAsync(await PlayerIdAsync(context), groupId, context.CancellationToken);
        return Done;
    }

    // ---- Members ----

    public override async Task<MemberList> ListMembers(GroupIdRequest request, ServerCallContext context)
    {
        var groupId = GrpcCalls.ParseId(request.GroupId, "group_id");
        await PlayerIdAsync(context);
        var members = await groups.GetMembersAsync(groupId, context.CancellationToken);
        var reply = new MemberList();
        reply.Members.AddRange(members.Select(member => member.ToInfo()));
        return reply;
    }

    public override async Task<Empty> LeaveGroup(GroupIdRequest request, ServerCallContext context)
    {
        var groupId = GrpcCalls.ParseId(request.GroupId, "group_id");
        await groups.LeaveGroupAsync(await PlayerIdAsync(context), groupId, context.CancellationToken);
        return Done;
    }

    public override async Task<Empty> RemoveMember(MemberRequest request, ServerCallContext context)
    {
        var groupId = GrpcCalls.ParseId(request.GroupId, "group_id");
        var memberId = GrpcCalls.ParseId(request.PlayerId, "player_id");
        await groups.RemoveMemberAsync(await PlayerIdAsync(context), groupId, memberId, context.CancellationToken);
        return Done;
    }

    public override async Task<Empty> SetMemberRole(SetMemberRoleRequest request, ServerCallContext context)
    {
        var groupId = GrpcCalls.ParseId(request.GroupId, "group_id");
        var memberId = GrpcCalls.ParseId(request.PlayerId, "player_id");
        await groups.SetMemberRoleAsync(await PlayerIdAsync(context), groupId, memberId, request.Role,
            context.CancellationToken);
        return Done;
    }

    public override async Task<Empty> TransferOwnership(MemberRequest request, ServerCallContext context)
    {
        var groupId = GrpcCalls.ParseId(request.GroupId, "group_id");
        var newOwnerId = GrpcCalls.ParseId(request.PlayerId, "player_id");
        await groups.TransferOwnershipAsync(await PlayerIdAsync(context), groupId, newOwnerId,
            context.CancellationToken);
        return Done;
    }

    // ---- Invitations ----

    public override async Task<InviteReply> Invite(InviteRequest request, ServerCallContext context)
    {
        var groupId = GrpcCalls.ParseId(request.GroupId, "group_id");
        var inviteeId = GrpcCalls.ParseId(request.InviteeId, "invitee_id");
        var invitationId = await groups.InviteAsync(await PlayerIdAsync(context), groupId, inviteeId,
            request.HasRole ? request.Role : null, request.HasMessage ? request.Message : null,
            context.CancellationToken);
        return new InviteReply { InvitationId = invitationId.ToString("D") };
    }

    public override async Task<InvitationList> ListGroupInvitations(GroupIdRequest request, ServerCallContext context)
    {
        var groupId = GrpcCalls.ParseId(request.GroupId, "group_id");
        var list = await groups.GetGroupInvitationsAsync(await PlayerIdAsync(context), groupId,
            context.CancellationToken);
        return list.ToReply();
    }

    public override async Task<InvitationList> ListMyInvitations(ListMyInvitationsRequest request,
        ServerCallContext context) =>
        (await groups.GetMyInvitationsAsync(await PlayerIdAsync(context), context.CancellationToken)).ToReply();

    public override async Task<Empty> AcceptInvitation(InvitationIdRequest request, ServerCallContext context)
    {
        var id = GrpcCalls.ParseId(request.InvitationId, "invitation_id");
        await groups.AcceptInvitationAsync(await PlayerIdAsync(context), id, context.CancellationToken);
        return Done;
    }

    public override async Task<Empty> RejectInvitation(InvitationIdRequest request, ServerCallContext context)
    {
        var id = GrpcCalls.ParseId(request.InvitationId, "invitation_id");
        await groups.RejectInvitationAsync(await PlayerIdAsync(context), id, context.CancellationToken);
        return Done;
    }

    public override async Task<Empty> CancelInvitation(InvitationIdRequest request, ServerCallContext context)
    {
        var id = GrpcCalls.ParseId(request.InvitationId, "invitation_id");
        await groups.CancelInvitationAsync(await PlayerIdAsync(context), id, context.CancellationToken);
        return Done;
    }

    // ---- Join requests ----

    public override async Task<RequestToJoinReply> RequestToJoin(JoinRequestRequest request, ServerCallContext context)
    {
        var groupId = GrpcCalls.ParseId(request.GroupId, "group_id");
        var requestId = await groups.RequestToJoinAsync(await PlayerIdAsync(context), groupId,
            request.HasMessage ? request.Message : null, context.CancellationToken);
        return new RequestToJoinReply { RequestId = requestId.ToString("D") };
    }

    public override async Task<JoinRequestList> ListGroupJoinRequests(GroupIdRequest request, ServerCallContext context)
    {
        var groupId = GrpcCalls.ParseId(request.GroupId, "group_id");
        return (await groups.GetGroupJoinRequestsAsync(await PlayerIdAsync(context), groupId,
            context.CancellationToken)).ToReply();
    }

    public override async Task<JoinRequestList> ListMyJoinRequests(ListMyJoinRequestsRequest request,
        ServerCallContext context) =>
        (await groups.GetMyJoinRequestsAsync(await PlayerIdAsync(context), context.CancellationToken)).ToReply();

    public override async Task<Empty> AcceptJoinRequest(JoinRequestIdRequest request, ServerCallContext context)
    {
        var id = GrpcCalls.ParseId(request.RequestId, "request_id");
        await groups.AcceptJoinRequestAsync(await PlayerIdAsync(context), id, context.CancellationToken);
        return Done;
    }

    public override async Task<Empty> RejectJoinRequest(JoinRequestIdRequest request, ServerCallContext context)
    {
        var id = GrpcCalls.ParseId(request.RequestId, "request_id");
        await groups.RejectJoinRequestAsync(await PlayerIdAsync(context), id, context.CancellationToken);
        return Done;
    }

    public override async Task<Empty> CancelJoinRequest(JoinRequestIdRequest request, ServerCallContext context)
    {
        var id = GrpcCalls.ParseId(request.RequestId, "request_id");
        await groups.CancelJoinRequestAsync(await PlayerIdAsync(context), id, context.CancellationToken);
        return Done;
    }

    // Player.Id of the caller; NOT_FOUND before InitializePlayer, PERMISSION_DENIED when banned.
    private Task<Guid> PlayerIdAsync(ServerCallContext context) =>
        players.GetRequiredActivePlayerIdAsync(GrpcCalls.AuthId(context), context.CancellationToken);
}

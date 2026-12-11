using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Service.PlayerModule.Services;
using Service.SocialModule.Models;
using GrcpAPI.Groups.Dtos;
using GrcpAPI.Groups.Views;
using GrcpAPI.Services;
using Service.Shared;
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
        var sort = SortOrder.Parse<GroupSearchSort>(request.Sort);
        var page = await groups.SearchGroupsAsync(await PlayerIdAsync(context), request.Query, sort,
            request.Cursor, request.Limit, context.CancellationToken);
        var reply = new GroupList { NextCursor = page.NextCursor ?? string.Empty };
        reply.Groups.AddRange(page.Items.Select(item =>
            item.Group.ToInfo(item.MemberCount, groups.MaxMembersPerGroup, item.MyRole)));
        return reply;
    }

    public override async Task<GroupList> ListMyGroups(ListMyGroupsRequest request, ServerCallContext context)
    {
        var sort = SortOrder.Parse<MyGroupSort>(request.Sort);
        var page = await groups.GetMyGroupsAsync(await PlayerIdAsync(context), sort, request.Cursor, request.Limit,
            context.CancellationToken);
        var reply = new GroupList { NextCursor = page.NextCursor ?? string.Empty };
        reply.Groups.AddRange(page.Items.Select(item => item.Group.ToInfo(item.MemberCount, groups.MaxMembersPerGroup, item.Role)));
        return reply;
    }

    public override async Task<GroupInfo> GetGroup(GroupIdRequest request, ServerCallContext context)
    {
        var groupId = GrpcCalls.ParseId(request.GroupId, "group_id");
        var playerId = await PlayerIdAsync(context);
        var (group, count, myRole) = await groups.GetGroupAsync(groupId, playerId, context.CancellationToken);
        return group.ToInfo(count, groups.MaxMembersPerGroup, myRole);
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

    public override async Task<MemberList> ListMembers(ListMembersRequest request, ServerCallContext context)
    {
        var groupId = GrpcCalls.ParseId(request.GroupId, "group_id");
        await PlayerIdAsync(context);
        var sort = SortOrder.Parse<MemberSort>(request.Sort);
        var page = await groups.GetMembersAsync(groupId, sort, request.Cursor, request.Limit,
            context.CancellationToken);
        var reply = new MemberList { NextCursor = page.NextCursor ?? string.Empty };
        reply.Members.AddRange(page.Items.Select(member => member.ToInfo()));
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

    public override async Task<InvitationList> ListGroupInvitations(ListGroupInvitationsRequest request,
        ServerCallContext context)
    {
        var groupId = GrpcCalls.ParseId(request.GroupId, "group_id");
        var page = await groups.GetGroupInvitationsAsync(await PlayerIdAsync(context), groupId, request.Cursor,
            request.Limit, context.CancellationToken);
        return page.ToReply();
    }

    public override async Task<InvitationList> ListMyInvitations(ListMyInvitationsRequest request,
        ServerCallContext context) =>
        (await groups.GetMyInvitationsAsync(await PlayerIdAsync(context), request.Cursor, request.Limit,
            context.CancellationToken)).ToReply();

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

    public override async Task<JoinRequestList> ListGroupJoinRequests(ListGroupJoinRequestsRequest request,
        ServerCallContext context)
    {
        var groupId = GrpcCalls.ParseId(request.GroupId, "group_id");
        return (await groups.GetGroupJoinRequestsAsync(await PlayerIdAsync(context), groupId, request.Cursor,
            request.Limit, context.CancellationToken)).ToReply();
    }

    public override async Task<JoinRequestList> ListMyJoinRequests(ListMyJoinRequestsRequest request,
        ServerCallContext context) =>
        (await groups.GetMyJoinRequestsAsync(await PlayerIdAsync(context), request.Cursor, request.Limit,
            context.CancellationToken)).ToReply();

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

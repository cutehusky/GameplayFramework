using System.Security.Claims;
using Service.PlayerModule.Services;
using Service.Shared;
using Service.SocialModule.Services;
using RestfulAPI.Groups.Dtos;
using RestfulAPI.Groups.Views;

namespace RestfulAPI.Groups;

// Groups, members, invitations and join requests. All routes need a GoTrue token and an active player.
// Errors are GroupException/ServiceException, turned into problem responses by ServiceExceptionHandler.
// Rules (roles, limits, locking) live in GroupService.
internal static class GroupEndpoints
{
    internal static void MapGroupEndpoints(this WebApplication app)
    {
        var groups = app.MapGroup("/groups").RequireAuthorization().AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context);
        });

        // Groups.
        groups.MapPost("/", async (ClaimsPrincipal principal, CreateGroupBody body,
            PlayerService players, GroupService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            var groupId = await service.CreateGroupAsync(playerId, body.Name, body.Description, body.Visibility, token);
            return Results.Created($"/groups/{groupId:D}", new { id = groupId });
        });

        // ?q= matches name terms, fragments, or a group ID; public groups with myRole set on the ones the caller
        // is in. ?sort=name (default) or newest. Paged with ?limit=&cursor= (PageView), as are all the lists below.
        groups.MapGet("/", async (ClaimsPrincipal principal, string? q, string? sort, string? cursor, int? limit,
            PlayerService players, GroupService service, CancellationToken token) =>
        {
            var order = SortOrder.Parse<GroupSearchSort>(sort);
            var playerId = await PlayerIdAsync(principal, players, token);
            var page = await service.SearchGroupsAsync(playerId, q, order, cursor, limit, token);
            return Results.Ok(page.ToView(item =>
                item.Group.ToView(item.MemberCount, service.MaxMembersPerGroup, item.MyRole)));
        });

        // The group rules from IGroupPolicy, so clients don't hard-code role and action names.
        groups.MapGet("/roles", async (ClaimsPrincipal principal,
            PlayerService players, GroupService service, CancellationToken token) =>
        {
            await PlayerIdAsync(principal, players, token);
            return Results.Ok(new GroupRolesView(service.GetAllMemberRoles(),
                service.OwnerRole, service.AdminRole, service.MemberRole));
        });

        groups.MapGet("/actions", async (ClaimsPrincipal principal,
            PlayerService players, GroupService service, CancellationToken token) =>
        {
            await PlayerIdAsync(principal, players, token);
            return Results.Ok(new GroupActionsView(service.GetAllActions()));
        });

        // ?sort=joined (in the order the caller joined, default), recent (latest joined first) or name.
        groups.MapGet("/mine", async (ClaimsPrincipal principal, string? sort, string? cursor, int? limit,
            PlayerService players, GroupService service, CancellationToken token) =>
        {
            var order = SortOrder.Parse<MyGroupSort>(sort);
            var playerId = await PlayerIdAsync(principal, players, token);
            var page = await service.GetMyGroupsAsync(playerId, order, cursor, limit, token);
            return Results.Ok(page.ToView(item =>
                item.Group.ToView(item.MemberCount, service.MaxMembersPerGroup, item.Role)));
        });

        // Includes myRole, the caller's role (null when not a member).
        groups.MapGet("/{groupId:guid}", async (ClaimsPrincipal principal, Guid groupId,
            PlayerService players, GroupService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            var (group, count, myRole) = await service.GetGroupAsync(groupId, playerId, token);
            return Results.Ok(group.ToView(count, service.MaxMembersPerGroup, myRole));
        });

        groups.MapPatch("/{groupId:guid}", async (ClaimsPrincipal principal, Guid groupId, UpdateGroupBody body,
            PlayerService players, GroupService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            await service.UpdateGroupAsync(playerId, groupId, body.Name, body.Description, body.Visibility, token);
            return Results.NoContent();
        });

        groups.MapDelete("/{groupId:guid}", async (ClaimsPrincipal principal, Guid groupId,
            PlayerService players, GroupService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            await service.DeleteGroupAsync(playerId, groupId, token);
            return Results.NoContent();
        });

        // Members.
        // ?sort=role (owner, admins, members; each by join time; default), name or joined.
        groups.MapGet("/{groupId:guid}/members", async (ClaimsPrincipal principal, Guid groupId, string? sort,
            string? cursor, int? limit, PlayerService players, GroupService service, CancellationToken token) =>
        {
            var order = SortOrder.Parse<MemberSort>(sort);
            await PlayerIdAsync(principal, players, token);
            var page = await service.GetMembersAsync(groupId, order, cursor, limit, token);
            return Results.Ok(page.ToView(member => member.ToView()));
        });

        groups.MapPost("/{groupId:guid}/leave", async (ClaimsPrincipal principal, Guid groupId,
            PlayerService players, GroupService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            await service.LeaveGroupAsync(playerId, groupId, token);
            return Results.NoContent();
        });

        groups.MapDelete("/{groupId:guid}/members/{memberId:guid}", async (ClaimsPrincipal principal,
            Guid groupId, Guid memberId, PlayerService players, GroupService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            await service.RemoveMemberAsync(playerId, groupId, memberId, token);
            return Results.NoContent();
        });

        groups.MapPut("/{groupId:guid}/members/{memberId:guid}/role", async (ClaimsPrincipal principal,
            Guid groupId, Guid memberId, RoleBody body, PlayerService players, GroupService service,
            CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            await service.SetMemberRoleAsync(playerId, groupId, memberId, body.Role, token);
            return Results.NoContent();
        });

        groups.MapPost("/{groupId:guid}/transfer", async (ClaimsPrincipal principal, Guid groupId,
            TransferBody body, PlayerService players, GroupService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            await service.TransferOwnershipAsync(playerId, groupId, body.PlayerId, token);
            return Results.NoContent();
        });

        // Invitations.
        groups.MapPost("/{groupId:guid}/invitations", async (ClaimsPrincipal principal, Guid groupId,
            InviteBody body, PlayerService players, GroupService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            var invitationId = await service.InviteAsync(playerId, groupId, body.InviteeId, body.Role, body.Message,
                token);
            return Results.Created($"/groups/invitations/{invitationId:D}", new { id = invitationId });
        });

        // Pending, newest first.
        groups.MapGet("/{groupId:guid}/invitations", async (ClaimsPrincipal principal, Guid groupId,
            string? cursor, int? limit, PlayerService players, GroupService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            var page = await service.GetGroupInvitationsAsync(playerId, groupId, cursor, limit, token);
            return Results.Ok(page.ToView(invitation => invitation.ToView()));
        });

        groups.MapGet("/invitations", async (ClaimsPrincipal principal, string? cursor, int? limit,
            PlayerService players, GroupService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            var page = await service.GetMyInvitationsAsync(playerId, cursor, limit, token);
            return Results.Ok(page.ToView(invitation => invitation.ToView()));
        });

        groups.MapPost("/invitations/{invitationId:guid}/accept", async (ClaimsPrincipal principal,
            Guid invitationId, PlayerService players, GroupService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            await service.AcceptInvitationAsync(playerId, invitationId, token);
            return Results.NoContent();
        });

        groups.MapPost("/invitations/{invitationId:guid}/reject", async (ClaimsPrincipal principal,
            Guid invitationId, PlayerService players, GroupService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            await service.RejectInvitationAsync(playerId, invitationId, token);
            return Results.NoContent();
        });

        groups.MapPost("/invitations/{invitationId:guid}/cancel", async (ClaimsPrincipal principal,
            Guid invitationId, PlayerService players, GroupService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            await service.CancelInvitationAsync(playerId, invitationId, token);
            return Results.NoContent();
        });

        // Join requests.
        groups.MapPost("/{groupId:guid}/join-requests", async (ClaimsPrincipal principal, Guid groupId,
            JoinBody? body, PlayerService players, GroupService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            var requestId = await service.RequestToJoinAsync(playerId, groupId, body?.Message, token);
            return Results.Created($"/groups/join-requests/{requestId:D}", new { id = requestId });
        });

        // Pending, newest first.
        groups.MapGet("/{groupId:guid}/join-requests", async (ClaimsPrincipal principal, Guid groupId,
            string? cursor, int? limit, PlayerService players, GroupService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            var page = await service.GetGroupJoinRequestsAsync(playerId, groupId, cursor, limit, token);
            return Results.Ok(page.ToView(request => request.ToView()));
        });

        groups.MapGet("/join-requests", async (ClaimsPrincipal principal, string? cursor, int? limit,
            PlayerService players, GroupService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            var page = await service.GetMyJoinRequestsAsync(playerId, cursor, limit, token);
            return Results.Ok(page.ToView(request => request.ToView()));
        });

        groups.MapPost("/join-requests/{requestId:guid}/accept", async (ClaimsPrincipal principal,
            Guid requestId, PlayerService players, GroupService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            await service.AcceptJoinRequestAsync(playerId, requestId, token);
            return Results.NoContent();
        });

        groups.MapPost("/join-requests/{requestId:guid}/reject", async (ClaimsPrincipal principal,
            Guid requestId, PlayerService players, GroupService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            await service.RejectJoinRequestAsync(playerId, requestId, token);
            return Results.NoContent();
        });

        groups.MapPost("/join-requests/{requestId:guid}/cancel", async (ClaimsPrincipal principal,
            Guid requestId, PlayerService players, GroupService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            await service.CancelJoinRequestAsync(playerId, requestId, token);
            return Results.NoContent();
        });
    }

    // Player.Id of the caller; 404 before POST /players/initial, 403 when banned.
    private static Task<Guid> PlayerIdAsync(ClaimsPrincipal principal, PlayerService players, CancellationToken token) =>
        players.GetRequiredActivePlayerIdAsync(principal.FindFirstValue("sub")!, token);
}

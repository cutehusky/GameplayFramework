using Microsoft.EntityFrameworkCore;
using Npgsql;
using Service.ChatModule.Models;
using Service.PlayerModule.Models;
using Service.PlayerModule.Repositories;
using Service.Shared;
using Service.SocialModule.Models;
using Service.SocialModule.Policies;

namespace Service.SocialModule.Services;

// Player groups: members with roles (Owner, Admin, Member), invitations and join requests.
//
// Concurrency: every change to a group runs in a transaction that first takes that group's advisory lock
// (InGroupTransactionAsync), then re-reads what it checks. Operations that change or check how many groups a
// player is in also take that player's lock (LockPlayerAsync), always after the group lock. Locks are always
// taken in the order "one group, then one player", so two operations can't wait on each other. Under these
// locks the membership limits of IGroupPolicy, the member checks and the pending-state checks can't race.
// Reads done before the lock (to find the group of an invitation or request) are AsNoTracking and re-read after.
// A group has exactly one Owner row: the filtered unique index on (GroupId, Role) enforces it.
public class GroupService(IPlayerRepository playerRepo, AppDbContext db, IGroupPolicy policy)
{

    // ---- Groups ----

    public int MaxMembersPerGroup => policy.MaxMembersPerGroup;

    // From IGroupPolicy, for clients (GET /groups/roles, GET /groups/actions).
    public string OwnerRole => policy.OwnerRole;
    public string AdminRole => policy.AdminRole;
    public string MemberRole => policy.MemberRole;
    public IReadOnlyList<string> GetAllMemberRoles() => policy.GetAllMemberRoles();
    public IReadOnlyList<string> GetAllActions() => policy.GetAllActions();

    // Returns the new group's ID.
    // visibility: GroupVisibility.Public (default when null) or Private.
    public async Task<Guid> CreateGroupAsync(Guid playerId, string name, string? description, string? visibility,
        CancellationToken token)
    {
        name = ValidateName(name);
        description = ValidateDescription(description);
        visibility = visibility is null ? GroupVisibility.Public : ValidateVisibility(visibility);

        // No group lock exists yet; the player lock alone guards the creator's group count.
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await LockPlayerAsync(playerId, token);
        await policy.CheckCreateGroupAsync(playerId, token);

        var now = DateTime.UtcNow;
        var chatRoom = new ChatRoom
        {
            Id = Guid.CreateVersion7(),
            Name = $"Group chat {name}",
        };
        var group = new Group
        {
            Id = Guid.CreateVersion7(),
            Name = name,
            Description = description,
            OwnerId = playerId,
            CreatedAt = now,
            Visibility = visibility,
            ChatRoomId = chatRoom.Id,
            // Inserted together with the group.
            ChatRoom = chatRoom,
        };
        group.Members.Add(new GroupMember
        {
            GroupId = group.Id,
            PlayerId = playerId,
            Role = policy.OwnerRole,
            JoinedAt = now,
        });
        db.Groups.Add(group);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return group.Id;
    }

    public async Task<(Group Group, int MemberCount)> GetGroupAsync(Guid groupId, CancellationToken token)
    {
        var result = await db.Groups.AsNoTracking()
            .Where(g => g.Id == groupId)
            .Select(g => new { Group = g, g.Owner, Count = g.Members.Count })
            .FirstOrDefaultAsync(token)
            ?? throw new GroupException(404, "Group not found.");
        result.Group.Owner = result.Owner;
        return (result.Group, result.Count);
    }

    // Groups whose name contains the text (case-insensitive), first page only, with the caller's role in each
    // (null where the caller is not a member).
    public async Task<List<(Group Group, int MemberCount, string? MyRole)>> SearchGroupsAsync(Guid playerId,
        string? query, CancellationToken token)
    {
        var text = query?.Trim() ?? string.Empty;
        // Private groups are never listed.
        var groups = db.Groups.AsNoTracking().Where(g => g.Visibility == GroupVisibility.Public);
        if (text.Length > 0)
        {
            var pattern = "%" + text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            groups = groups.Where(g => EF.Functions.ILike(g.Name, pattern, "\\"));
        }
        var rows = await groups
            .OrderBy(g => g.Name)
            .Take(GroupModelLimits.SearchPageSize)
            .Select(g => new
            {
                Group = g,
                g.Owner,
                Count = g.Members.Count,
                MyRole = g.Members.Where(m => m.PlayerId == playerId).Select(m => m.Role).FirstOrDefault(),
            })
            .ToListAsync(token);
        return rows.Select(r => { r.Group.Owner = r.Owner; return (r.Group, r.Count, (string?)r.MyRole); }).ToList();
    }

    // The caller's groups with their role in each.
    public async Task<List<(Group Group, int MemberCount, string Role)>> GetMyGroupsAsync(Guid playerId,
        CancellationToken token)
    {
        var rows = await db.GroupMembers.AsNoTracking()
            .Where(m => m.PlayerId == playerId)
            .OrderBy(m => m.JoinedAt)
            .Select(m => new { m.Group, m.Group.Owner, Count = m.Group.Members.Count, m.Role })
            .ToListAsync(token);
        return rows.Select(r => { r.Group.Owner = r.Owner; return (r.Group, r.Count, r.Role); }).ToList();
    }

    // Null fields are left unchanged. Making a group private keeps its pending join requests; admins can still
    // accept or reject them.
    public async Task UpdateGroupAsync(Guid playerId, Guid groupId, string? name, string? description,
        string? visibility, CancellationToken token)
    {
        if (name is null && description is null && visibility is null)
            throw new GroupException(400, "Nothing to update.");
        var newName = name is null ? null : ValidateName(name);
        var newDescription = description is null ? null : ValidateDescription(description);
        var newVisibility = visibility is null ? null : ValidateVisibility(visibility);

        await InGroupTransactionAsync(groupId, async () =>
        {
            await RequireAllowedAsync(groupId, playerId, GroupAction.EditGroup, "You can't edit this group.", token);
            var group = await db.Groups.FirstAsync(g => g.Id == groupId, token);
            if (newName is not null) group.Name = newName;
            if (newDescription is not null) group.Description = newDescription;
            if (newVisibility is not null) group.Visibility = newVisibility;
        }, token);
    }

    // Owner only. Removes the group with its members, invitations and join requests.
    public async Task DeleteGroupAsync(Guid playerId, Guid groupId, CancellationToken token)
    {
        await InGroupTransactionAsync(groupId, async () =>
        {
            await RequireAllowedAsync(groupId, playerId, GroupAction.DeleteGroup, "You can't delete this group.", token);
            await db.GroupInvitations.Where(i => i.GroupId == groupId).ExecuteDeleteAsync(token);
            await db.GroupJoinRequests.Where(r => r.GroupId == groupId).ExecuteDeleteAsync(token);
            await db.GroupMembers.Where(m => m.GroupId == groupId).ExecuteDeleteAsync(token);
            await db.Groups.Where(g => g.Id == groupId).ExecuteDeleteAsync(token);
        }, token);
    }

    // ---- Members ----

    public async Task<List<GroupMember>> GetMembersAsync(Guid groupId, CancellationToken token)
    {
        if (!await db.Groups.AnyAsync(g => g.Id == groupId, token))
            throw new GroupException(404, "Group not found.");
        var members = await db.GroupMembers.AsNoTracking()
            .Include(m => m.Player)
            .Where(m => m.GroupId == groupId)
            .ToListAsync(token);
        // Highest role first (IGroupPolicy.GetAllMemberRoles order; unknown roles last), then by join time.
        var roles = policy.GetAllMemberRoles().ToList();
        return members
            .OrderBy(m => roles.IndexOf(m.Role) is var rank and >= 0 ? rank : int.MaxValue)
            .ThenBy(m => m.JoinedAt)
            .ToList();
    }

    // The owner must transfer ownership or delete the group instead.
    public async Task LeaveGroupAsync(Guid playerId, Guid groupId, CancellationToken token)
    {
        await InGroupTransactionAsync(groupId, async () =>
        {
            var member = await FindMemberAsync(groupId, playerId, token)
                ?? throw new GroupException(404, "You are not a member of this group.");
            if (member.Role == policy.OwnerRole)
                throw new GroupException(409, "The owner can't leave. Transfer ownership or delete the group.");
            db.GroupMembers.Remove(member);
        }, token);
    }

    // Owner can remove anyone else; an admin can remove members only.
    public async Task RemoveMemberAsync(Guid playerId, Guid groupId, Guid memberId, CancellationToken token)
    {
        if (playerId == memberId)
            throw new GroupException(400, "Use leave to remove yourself.");
        await InGroupTransactionAsync(groupId, async () =>
        {
            var actor = await GetActorAsync(groupId, playerId, token);
            var member = await FindMemberAsync(groupId, memberId, token)
                ?? throw new GroupException(404, "That player is not a member of this group.");
            var action = member.Role == policy.AdminRole ? GroupAction.RemoveAdmin : GroupAction.RemoveMember;
            if (member.Role == policy.OwnerRole || !policy.AllowAction(actor.Role, actor.Player, action))
                throw new GroupException(403, "You can't remove this member.");
            db.GroupMembers.Remove(member);
        }, token);
    }

    // Owner only: makes a member an Admin or a Member.
    public async Task SetMemberRoleAsync(Guid playerId, Guid groupId, Guid memberId, string role, CancellationToken token)
    {
        role = ValidateAssignableRole(groupId, playerId, role);
        await InGroupTransactionAsync(groupId, async () =>
        {
            await RequireAllowedAsync(groupId, playerId, GroupAction.SetMemberRole, "You can't change roles in this group.", token);
            var member = await FindMemberAsync(groupId, memberId, token)
                ?? throw new GroupException(404, "That player is not a member of this group.");
            if (member.Role == policy.OwnerRole)
                throw new GroupException(409, "Transfer ownership to change the owner's role.");
            member.Role = role;
        }, token);
    }

    // Owner only: the target member becomes owner and the old owner becomes an admin.
    public async Task TransferOwnershipAsync(Guid playerId, Guid groupId, Guid newOwnerId, CancellationToken token)
    {
        if (playerId == newOwnerId)
            throw new GroupException(400, "You already own this group.");
        await InGroupTransactionAsync(groupId, async () =>
        {
            await RequireAllowedAsync(groupId, playerId, GroupAction.TransferOwnership, "You can't transfer ownership.", token);
            var owner = await FindMemberAsync(groupId, playerId, token);
            // Ownership can only move from the owner, whatever the policy allows.
            if (owner?.Role != policy.OwnerRole)
                throw new GroupException(403, "Only the owner can transfer ownership.");
            var target = await FindMemberAsync(groupId, newOwnerId, token)
                ?? throw new GroupException(404, "That player is not a member of this group.");
            // The unique index allows one Owner row per group and is checked per statement, so the old owner
            // must be demoted and saved before the new owner is promoted.
            owner.Role = policy.AdminRole;
            await db.SaveChangesAsync(token);
            var group = await db.Groups.FirstAsync(g => g.Id == groupId, token);
            group.OwnerId = newOwnerId;
            target.Role = policy.OwnerRole;
        }, token);
    }

    // ---- Invitations ----

    // Owner or admin invites a player. Only the owner can invite as Admin.
    // Returns the new invitation's ID.
    public async Task<Guid> InviteAsync(Guid playerId, Guid groupId, Guid inviteeId, string? role,
        string? message, CancellationToken token)
    {
        if (playerId == inviteeId)
            throw new GroupException(400, "You can't invite yourself.");
        var inviteRole = string.IsNullOrWhiteSpace(role) ? policy.MemberRole : ValidateAssignableRole(groupId, playerId, role);
        message = NormalizeText(message, GroupModelLimits.MessageMaxLength, "message");

        var invitationId = Guid.CreateVersion7();
        await InGroupTransactionAsync(groupId, async () =>
        {
            await RequireAllowedAsync(groupId, playerId,
                inviteRole == policy.AdminRole ? GroupAction.InviteAdmin : GroupAction.Invite,
                inviteRole == policy.AdminRole ? "You can't invite admins." : "You can't invite players to this group.",
                token);
            await LockPlayerAsync(inviteeId, token);
            if (await playerRepo.FindActiveByIdWithReadLockAsync(inviteeId, token) is null)
                throw new GroupException(404, "Player not found or banned.");
            if (await db.BlacklistEntries.AnyAsync(b =>
                    (b.PlayerId == playerId && b.BlockedPlayerId == inviteeId) ||
                    (b.PlayerId == inviteeId && b.BlockedPlayerId == playerId), token))
                throw new GroupException(403, "You can't invite this player.");
            if (await FindMemberAsync(groupId, inviteeId, token) is not null)
                throw new GroupException(409, "That player is already a member.");
            if (await db.GroupInvitations.AnyAsync(i => i.GroupId == groupId && i.InviteeId == inviteeId &&
                    i.AcceptedAt == null && i.RejectedAt == null && i.CancelledAt == null, token))
                throw new GroupException(409, "That player already has a pending invitation to this group.");
            await policy.CheckInviteAsync(groupId, playerId, inviteeId, token);

            db.GroupInvitations.Add(new GroupInvitation
            {
                Id = invitationId,
                GroupId = groupId,
                InviterId = playerId,
                InviteeId = inviteeId,
                Role = inviteRole,
                Message = message,
                CreatedAt = DateTime.UtcNow,
            });
        }, token);
        return invitationId;
    }

    // Pending invitations the caller received.
    public Task<List<GroupInvitation>> GetMyInvitationsAsync(Guid playerId, CancellationToken token) =>
        InvitationsQuery()
            .Where(i => i.InviteeId == playerId && i.AcceptedAt == null && i.RejectedAt == null && i.CancelledAt == null)
            .OrderByDescending(i => i.CreatedAt)
            .ToListAsync(token);

    // Pending invitations of a group; owner and admins only.
    public async Task<List<GroupInvitation>> GetGroupInvitationsAsync(Guid playerId, Guid groupId, CancellationToken token)
    {
        await RequireAllowedAsync(groupId, playerId, GroupAction.ViewInvitations, "You can't see this group's invitations.", token);
        return await InvitationsQuery()
            .Where(i => i.GroupId == groupId && i.AcceptedAt == null && i.RejectedAt == null && i.CancelledAt == null)
            .OrderByDescending(i => i.CreatedAt)
            .ToListAsync(token);
    }

    public async Task AcceptInvitationAsync(Guid playerId, Guid invitationId, CancellationToken token)
    {
        var groupId = await GroupOfInvitationAsync(invitationId, i => i.InviteeId == playerId, token);
        await InGroupTransactionAsync(groupId, async () =>
        {
            await LockPlayerAsync(playerId, token);
            var invitation = await PendingInvitationAsync(invitationId, i => i.InviteeId == playerId, token);
            if (await FindMemberAsync(groupId, playerId, token) is not null)
            {
                // Stale: the player already joined another way. Close it; the outcome is already true.
                invitation.CancelledAt = DateTime.UtcNow;
                return;
            }
            await policy.CheckJoinAsync(groupId, playerId, token);
            invitation.AcceptedAt = DateTime.UtcNow;
            await AddMemberAsync(groupId, playerId, invitation.Role, token);
        }, token);
    }

    public async Task RejectInvitationAsync(Guid playerId, Guid invitationId, CancellationToken token)
    {
        var groupId = await GroupOfInvitationAsync(invitationId, i => i.InviteeId == playerId, token);
        await InGroupTransactionAsync(groupId, async () =>
        {
            var invitation = await PendingInvitationAsync(invitationId, i => i.InviteeId == playerId, token);
            invitation.RejectedAt = DateTime.UtcNow;
        }, token);
    }

    // The inviter, the owner or an admin can withdraw a pending invitation.
    public async Task CancelInvitationAsync(Guid playerId, Guid invitationId, CancellationToken token)
    {
        var groupId = await GroupOfInvitationAsync(invitationId, _ => true, token);
        await InGroupTransactionAsync(groupId, async () =>
        {
            var invitation = await PendingInvitationAsync(invitationId, _ => true, token);
            if (invitation.InviterId != playerId)
            {
                var actor = await FindActorAsync(groupId, playerId, token);
                if (actor is null || !policy.AllowAction(actor.Value.Role, actor.Value.Player, GroupAction.CancelInvitation))
                    throw new GroupException(404, "Invitation not found.");
            }
            invitation.CancelledAt = DateTime.UtcNow;
        }, token);
    }

    // ---- Join requests ----

    // Returns the new join request's ID.
    public async Task<Guid> RequestToJoinAsync(Guid playerId, Guid groupId, string? message,
        CancellationToken token)
    {
        message = NormalizeText(message, GroupModelLimits.MessageMaxLength, "message");
        var requestId = Guid.CreateVersion7();
        await InGroupTransactionAsync(groupId, async () =>
        {
            var visibility = await db.Groups.Where(g => g.Id == groupId).Select(g => g.Visibility)
                .FirstOrDefaultAsync(token) ?? throw new GroupException(404, "Group not found.");
            await LockPlayerAsync(playerId, token);
            if (await FindMemberAsync(groupId, playerId, token) is not null)
                throw new GroupException(409, "You are already a member of this group.");
            if (visibility != GroupVisibility.Public)
                throw new GroupException(403, "This group is private. A member has to invite you.");
            if (await db.GroupJoinRequests.AnyAsync(r => r.GroupId == groupId && r.RequesterId == playerId &&
                    r.AcceptedAt == null && r.RejectedAt == null && r.CancelledAt == null, token))
                throw new GroupException(409, "You already asked to join this group.");
            await policy.CheckJoinRequestAsync(groupId, playerId, token);

            db.GroupJoinRequests.Add(new GroupJoinRequest
            {
                Id = requestId,
                GroupId = groupId,
                RequesterId = playerId,
                Message = message,
                CreatedAt = DateTime.UtcNow,
            });
        }, token);
        return requestId;
    }

    // Pending join requests the caller sent.
    public Task<List<GroupJoinRequest>> GetMyJoinRequestsAsync(Guid playerId, CancellationToken token) =>
        JoinRequestsQuery()
            .Where(r => r.RequesterId == playerId && r.AcceptedAt == null && r.RejectedAt == null && r.CancelledAt == null)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(token);

    // Pending join requests of a group; owner and admins only.
    public async Task<List<GroupJoinRequest>> GetGroupJoinRequestsAsync(Guid playerId, Guid groupId, CancellationToken token)
    {
        await RequireAllowedAsync(groupId, playerId, GroupAction.ViewJoinRequests, "You can't see this group's join requests.", token);
        return await JoinRequestsQuery()
            .Where(r => r.GroupId == groupId && r.AcceptedAt == null && r.RejectedAt == null && r.CancelledAt == null)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(token);
    }

    public async Task AcceptJoinRequestAsync(Guid playerId, Guid requestId, CancellationToken token)
    {
        var (groupId, requesterId) = await GroupOfJoinRequestAsync(requestId, token);
        await InGroupTransactionAsync(groupId, async () =>
        {
            await RequireAllowedAsync(groupId, playerId, GroupAction.AcceptJoinRequest, "You can't accept join requests.", token);
            await LockPlayerAsync(requesterId, token);
            var request = await PendingJoinRequestAsync(requestId, _ => true, token);
            if (await FindMemberAsync(groupId, request.RequesterId, token) is not null)
            {
                // Stale: the player already joined another way. Close it; the outcome is already true.
                request.CancelledAt = DateTime.UtcNow;
                return;
            }
            if (await playerRepo.FindActiveByIdWithReadLockAsync(request.RequesterId, token) is null)
                throw new GroupException(409, "That player is banned.");
            await policy.CheckJoinAsync(groupId, request.RequesterId, token);
            request.AcceptedAt = DateTime.UtcNow;
            await AddMemberAsync(groupId, request.RequesterId, policy.MemberRole, token);
        }, token);
    }

    public async Task RejectJoinRequestAsync(Guid playerId, Guid requestId, CancellationToken token)
    {
        var (groupId, _) = await GroupOfJoinRequestAsync(requestId, token);
        await InGroupTransactionAsync(groupId, async () =>
        {
            await RequireAllowedAsync(groupId, playerId, GroupAction.RejectJoinRequest, "You can't reject join requests.", token);
            var request = await PendingJoinRequestAsync(requestId, _ => true, token);
            request.RejectedAt = DateTime.UtcNow;
        }, token);
    }

    public async Task CancelJoinRequestAsync(Guid playerId, Guid requestId, CancellationToken token)
    {
        var (groupId, _) = await GroupOfJoinRequestAsync(requestId, token);
        await InGroupTransactionAsync(groupId, async () =>
        {
            var request = await PendingJoinRequestAsync(requestId, r => r.RequesterId == playerId, token);
            request.CancelledAt = DateTime.UtcNow;
        }, token);
    }

    // ---- Helpers ----

    // Runs a change to one group: transaction, group lock, the change, save, commit.
    private async Task InGroupTransactionAsync(Guid groupId, Func<Task> change, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await DbLock.WithLockAsync(db, $"group_{groupId:D}", token);
        await change();
        try
        {
            await db.SaveChangesAsync(token);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            // Only reachable if a check above was bypassed; the locks make these races impossible otherwise.
            throw new GroupException(409, "The group changed meanwhile. Try again.");
        }
        await transaction.CommitAsync(token);
    }

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    // Adds the member and closes their other pending invitations and join requests to this group.
    private async Task AddMemberAsync(Guid groupId, Guid playerId, string role, CancellationToken token)
    {
        // Save the accepted invitation/request first, so the bulk updates below no longer see it as pending.
        await db.SaveChangesAsync(token);
        var now = DateTime.UtcNow;
        db.GroupMembers.Add(new GroupMember { GroupId = groupId, PlayerId = playerId, Role = role, JoinedAt = now });
        await db.GroupInvitations
            .Where(i => i.GroupId == groupId && i.InviteeId == playerId &&
                        i.AcceptedAt == null && i.RejectedAt == null && i.CancelledAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(i => i.CancelledAt, now), token);
        await db.GroupJoinRequests
            .Where(r => r.GroupId == groupId && r.RequesterId == playerId &&
                        r.AcceptedAt == null && r.RejectedAt == null && r.CancelledAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.CancelledAt, now), token);
    }

    private Task<GroupMember?> FindMemberAsync(Guid groupId, Guid playerId, CancellationToken token) =>
        db.GroupMembers.FirstOrDefaultAsync(m => m.GroupId == groupId && m.PlayerId == playerId, token);

    // Throws 404 if the caller is not a member (don't reveal more), 403 if IGroupPolicy.Allow refuses.
    private async Task RequireAllowedAsync(Guid groupId, Guid playerId, string action, string deniedMessage,
        CancellationToken token)
    {
        var actor = await GetActorAsync(groupId, playerId, token);
        if (!policy.AllowAction(actor.Role, actor.Player, action))
            throw new GroupException(403, deniedMessage);
    }

    // The caller's role and player, for IGroupPolicy.Allow. 404 if the caller is not a member.
    private async Task<(string Role, Player Player)> GetActorAsync(Guid groupId, Guid playerId, CancellationToken token) =>
        await FindActorAsync(groupId, playerId, token)
        ?? throw new GroupException(404, "Group not found or you are not a member.");

    private async Task<(string Role, Player Player)?> FindActorAsync(Guid groupId, Guid playerId,
        CancellationToken token)
    {
        var actor = await db.GroupMembers.AsNoTracking()
            .Where(m => m.GroupId == groupId && m.PlayerId == playerId)
            .Select(m => new { m.Role, m.Player })
            .FirstOrDefaultAsync(token);
        return actor is null ? null : (actor.Role, actor.Player);
    }

    // Serializes changes to how many groups a player is in. Take it only after the group lock (or alone).
    private Task LockPlayerAsync(Guid playerId, CancellationToken token) =>
        DbLock.WithLockAsync(db, $"group_player_{playerId:D}", token);

    private async Task<Guid> GroupOfInvitationAsync(Guid invitationId,
        System.Linq.Expressions.Expression<Func<GroupInvitation, bool>> visibleTo, CancellationToken token)
    {
        var groupId = await db.GroupInvitations.AsNoTracking()
            .Where(i => i.Id == invitationId)
            .Where(visibleTo)
            .Select(i => (Guid?)i.GroupId)
            .FirstOrDefaultAsync(token);
        return groupId ?? throw new GroupException(404, "Invitation not found.");
    }

    private async Task<GroupInvitation> PendingInvitationAsync(Guid invitationId,
        System.Linq.Expressions.Expression<Func<GroupInvitation, bool>> visibleTo, CancellationToken token)
    {
        var invitation = await db.GroupInvitations
            .Where(i => i.Id == invitationId)
            .Where(visibleTo)
            .FirstOrDefaultAsync(token)
            ?? throw new GroupException(404, "Invitation not found.");
        if (invitation.AcceptedAt != null || invitation.RejectedAt != null || invitation.CancelledAt != null)
            throw new GroupException(409, "This invitation is no longer pending.");
        return invitation;
    }

    // Group and requester of a join request, read before locking (both never change).
    private async Task<(Guid GroupId, Guid RequesterId)> GroupOfJoinRequestAsync(Guid requestId, CancellationToken token)
    {
        var request = await db.GroupJoinRequests.AsNoTracking()
            .Where(r => r.Id == requestId)
            .Select(r => new { r.GroupId, r.RequesterId })
            .FirstOrDefaultAsync(token)
            ?? throw new GroupException(404, "Join request not found.");
        return (request.GroupId, request.RequesterId);
    }

    private async Task<GroupJoinRequest> PendingJoinRequestAsync(Guid requestId,
        System.Linq.Expressions.Expression<Func<GroupJoinRequest, bool>> visibleTo, CancellationToken token)
    {
        var request = await db.GroupJoinRequests
            .Where(r => r.Id == requestId)
            .Where(visibleTo)
            .FirstOrDefaultAsync(token)
            ?? throw new GroupException(404, "Join request not found.");
        if (request.AcceptedAt != null || request.RejectedAt != null || request.CancelledAt != null)
            throw new GroupException(409, "This join request is no longer pending.");
        return request;
    }

    private IQueryable<GroupInvitation> InvitationsQuery() => db.GroupInvitations.AsNoTracking()
        .Include(i => i.Group)
        .Include(i => i.Inviter)
        .Include(i => i.Invitee);

    private IQueryable<GroupJoinRequest> JoinRequestsQuery() => db.GroupJoinRequests.AsNoTracking()
        .Include(r => r.Group)
        .Include(r => r.Requester);

    // Trimmed, then checked by IGroupPolicy.ValidateName; the column size stays a hard cap.
    private string ValidateName(string? name)
    {
        name = name?.Trim() ?? string.Empty;
        if (!policy.ValidateName(name, out var error))
            throw new GroupException(400, error ?? "This group name is not allowed.");
        if (name.Length is 0 or > GroupModelLimits.NameMaxLength)
            throw new GroupException(400, $"The group name must be 1-{GroupModelLimits.NameMaxLength} characters.");
        return name;
    }

    // Trimmed; GroupVisibility.Public or Private, exact case.
    private static string ValidateVisibility(string visibility)
    {
        visibility = visibility.Trim();
        if (!GroupVisibility.IsValid(visibility))
            throw new GroupException(400,
                $"visibility must be {GroupVisibility.Public} or {GroupVisibility.Private}.");
        return visibility;
    }

    // Trimmed (null becomes empty), then checked by IGroupPolicy.ValidateDescription.
    private string ValidateDescription(string? description)
    {
        description = description?.Trim() ?? string.Empty;
        if (!policy.ValidateDescription(description, out var error))
            throw new GroupException(400, error ?? "This description is not allowed.");
        if (description.Length > GroupModelLimits.DescriptionMaxLength)
            throw new GroupException(400,
                $"The description must be at most {GroupModelLimits.DescriptionMaxLength} characters.");
        return description;
    }

    // Trimmed; null becomes empty. Longer than maxLength is a 400.
    private static string NormalizeText(string? text, int maxLength, string field)
    {
        text = text?.Trim() ?? string.Empty;
        if (text.Length > maxLength)
            throw new GroupException(400, $"The {field} must be at most {maxLength} characters.");
        return text;
    }

    // IGroupPolicy.OwnerRole is never assignable here: ownership only moves through TransferOwnershipAsync.
    // Every other role is IGroupPolicy.ValidateAssignableRole's decision (case-sensitive, stored as is);
    // the column size stays a hard cap.
    // playerId: the member changing the role or sending the invitation.
    private string ValidateAssignableRole(Guid groupId, Guid playerId, string? role)
    {
        role = role?.Trim() ?? string.Empty;
        if (role == policy.OwnerRole)
            throw new GroupException(400, "The owner role can't be assigned. Transfer ownership instead.");
        if (!policy.ValidateAssignableRole(groupId, playerId, role, out var error))
            throw new GroupException(400, error ?? "This role can't be assigned.");
        if (role.Length is 0 or > GroupModelLimits.MemberRoleMaxLength)
            throw new GroupException(400, "This role can't be assigned.");
        return role;
    }
}

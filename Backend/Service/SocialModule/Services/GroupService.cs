using System.Linq.Expressions;
using LinqToDB;
using LinqToDB.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using Service.ChatModule.Models;
using Service.ChatModule.Services;
using Service.ChatModule.Types;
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
public class GroupService(IPlayerRepository playerRepo, AppDbContext db, IGroupPolicy policy,
    ChatRoomMembershipCache membershipCache, ChatRecentMessageCache recentMessageCache)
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
        var group = new Group
        {
            Id = Guid.CreateVersion7(),
            Name = name,
            Description = description,
            OwnerId = playerId,
            CreatedAt = now,
            Visibility = visibility,
        };
        var chatRoom = new ChatRoom
        {
            Id = Guid.CreateVersion7(),
            Type = ChatRoomType.Group,
            GroupId = group.Id,
            CreatedAt = now,
            LastActivityAt = now,
        };
        group.Members.Add(new GroupMember
        {
            GroupId = group.Id,
            PlayerId = playerId,
            Role = policy.OwnerRole,
            JoinedAt = now,
        });
        var chatRoomLastSeen = new ChatRoomMemberLastSeen
        {
            RoomId = chatRoom.Id,
            PlayerId = playerId,
            LastSeenAt = now,
        };
        db.Groups.Add(group);
        db.ChatRooms.Add(chatRoom);
        db.ChatRoomMemberLastSeens.Add(chatRoomLastSeen);
        await db.SaveChangesAsync(token);
        var notice = await InsertMembershipNoticeAsync(group.Id, playerId, " joined the group.", token);
        await transaction.CommitAsync(token);
        await PublishMembershipNoticeAsync(notice, group.Id, [playerId], MembershipAction.Join);
        return group.Id;
    }

    // MyRole: playerId's role in the group, null when they are not a member.
    public async Task<(Group Group, int MemberCount, string? MyRole)> GetGroupAsync(Guid groupId, Guid playerId,
        CancellationToken token)
    {
        var result = await db.Groups.AsNoTracking()
            .Where(g => g.Id == groupId)
            .Select(g => new
            {
                Group = g, g.Owner, ChatRoomId = (Guid?)g.ChatRoom.Id,
                g.Members.Count,
                MyRole = g.Members.Where(m => m.PlayerId == playerId).Select(m => m.Role).FirstOrDefault(),
            })
            .FirstOrDefaultAsync(token)
            ?? throw new GroupException(404, "Group not found.");
        return (Attach(result.Group, result.Owner, result.ChatRoomId), result.Count, result.MyRole);
    }

    // Public groups matching search terms, name fragments, or an exact group ID, with the caller's role in each.
    // Keyset: Name sort (Name, Id) ascending; Newest sort (CreatedAt, Id) descending.
    public async Task<Page<(Group Group, int MemberCount, string? MyRole)>> SearchGroupsAsync(
        Guid playerId, 
        string? query, 
        GroupSearchSort sort,
        string? cursor,
        int? limit, 
        CancellationToken token)
    {
        var take = Paging.ClampLimit(limit);
        var after = Paging.DecodeSorted(cursor, sort, 2);
        var text = query?.Trim() ?? string.Empty;
        // Private groups are never listed.
        var groups = db.Groups.AsNoTracking().Where(g => g.Visibility == GroupVisibility.Public);
        if (text.Length > 0)
        {
            var pattern = SearchText.ContainsPattern(text);
            Guid? groupId = Guid.TryParse(text, out var parsedId) ? parsedId : null;
            groups = groups.Where(g => g.Id == groupId
                || EF.Property<NpgsqlTsVector>(g, SearchText.VectorProperty)
                    .Matches(EF.Functions.PlainToTsQuery(SearchText.Configuration, text))
                || EF.Functions.ILike(g.Name, pattern, "\\"));
        }
        if (sort == GroupSearchSort.Newest)
        {
            if (after is not null)
            {
                var createdAt = after.Time(0);
                var id = after.Guid(1);
                groups = groups.Where(g => g.CreatedAt < createdAt || (g.CreatedAt == createdAt && g.Id < id));
            }
            groups = groups.OrderByDescending(g => g.CreatedAt).ThenByDescending(g => g.Id);
        }
        else
        {
            if (after is not null)
            {
                var name = after.String(0);
                var id = after.Guid(1);
                groups = groups.Where(g => string.Compare(g.Name, name) > 0 || (g.Name == name && g.Id > id));
            }
            groups = groups.OrderBy(g => g.Name).ThenBy(g => g.Id);
        }
        var rows = await groups
            .Take(take + 1)
            .Select(g => new
            {
                Group = g,
                g.Owner,
                ChatRoomId = (Guid?)g.ChatRoom.Id,
                g.Members.Count,
                MyRole = g.Members.Where(m => m.PlayerId == playerId).Select(m => m.Role).FirstOrDefault(),
            })
            .ToListAsync(token);
        return Paging.ToPage(rows, take, r => sort == GroupSearchSort.Newest
                ? Paging.EncodeSorted(sort, r.Group.CreatedAt, r.Group.Id)
                : Paging.EncodeSorted(sort, r.Group.Name, r.Group.Id))
            .Map(r => (Attach(r.Group, r.Owner, r.ChatRoomId), r.Count, r.MyRole));
    }

    // The caller's groups with their role in each. Keyset: Joined sort (JoinedAt, GroupId) ascending; Recent sort
    // (JoinedAt, GroupId) descending; Name sort (group Name, GroupId) ascending.
    public async Task<Page<(Group Group, int MemberCount, string Role)>> GetMyGroupsAsync(Guid playerId,
            MyGroupSort sort,
            string? cursor,
            int? limit, 
            CancellationToken token)
    {
        var take = Paging.ClampLimit(limit);
        var after = Paging.DecodeSorted(cursor, sort, 2);
        var query = db.GroupMembers.AsNoTracking().Where(m => m.PlayerId == playerId);
        switch (sort)
        {
            case MyGroupSort.Name:
                if (after is not null)
                {
                    var name = after.String(0);
                    var id = after.Guid(1);
                    query = query.Where(m => string.Compare(m.Group.Name, name) > 0
                                             || (m.Group.Name == name && m.GroupId > id));
                }
                query = query.OrderBy(m => m.Group.Name).ThenBy(m => m.GroupId);
                break;
            case MyGroupSort.Recent:
                if (after is not null)
                {
                    var joinedAt = after.Time(0);
                    var id = after.Guid(1);
                    query = query.Where(m => m.JoinedAt < joinedAt || (m.JoinedAt == joinedAt && m.GroupId < id));
                }
                query = query.OrderByDescending(m => m.JoinedAt).ThenByDescending(m => m.GroupId);
                break;
            default:
                if (after is not null)
                {
                    var joinedAt = after.Time(0);
                    var id = after.Guid(1);
                    query = query.Where(m => m.JoinedAt > joinedAt || (m.JoinedAt == joinedAt && m.GroupId > id));
                }
                query = query.OrderBy(m => m.JoinedAt).ThenBy(m => m.GroupId);
                break;
        }
        var rows = await query
            .Take(take + 1)
            .Select(m => new
            {
                m.Group, m.Group.Owner, ChatRoomId = (Guid?)m.Group.ChatRoom.Id,
                m.Group.Members.Count,
                m.Role, m.JoinedAt,
            })
            .ToListAsync(token);
        return Paging.ToPage(rows, take, r => sort == MyGroupSort.Name
                ? Paging.EncodeSorted(sort, r.Group.Name, r.Group.Id)
                : Paging.EncodeSorted(sort, r.JoinedAt, r.Group.Id))
            .Map(r => (Attach(r.Group, r.Owner, r.ChatRoomId), r.Count, r.Role));
    }

    // Fills in the navigations a projection loaded separately (views read Owner.Name and ChatRoom.Id).
    private static Group Attach(Group group, Player owner, Guid? chatRoomId)
    {
        group.Owner = owner;
        if (chatRoomId is { } roomId)
            group.ChatRoom = new ChatRoom { Id = roomId, Type = ChatRoomType.Group, GroupId = group.Id };
        return group;
    }

    // Null fields are left unchanged. Making a group private keeps its pending join requests; admins can still
    // accept or reject them.
    public async Task UpdateGroupAsync(
        Guid playerId, Guid groupId, string? name, string? description,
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

    // Soft-delete the group and its room together, keeping history while revoking every membership.
    public async Task DeleteGroupAsync(Guid playerId, Guid groupId, CancellationToken token)
    {
        Message? notice = null;
        IReadOnlyCollection<Guid> memberIds = [];
        await InGroupTransactionAsync(groupId, async () =>
        {
            await RequireAllowedAsync(groupId, playerId, GroupAction.DeleteGroup, "You can't delete this group.", token);
            memberIds = await db.GroupMembers.Where(m => m.GroupId == groupId)
                .Select(m => m.PlayerId).ToListAsync(token);
            await db.GroupInvitations.Where(i => i.GroupId == groupId).ExecuteDeleteAsync(token);
            await db.GroupJoinRequests.Where(r => r.GroupId == groupId).ExecuteDeleteAsync(token);
            await db.GroupMembers.Where(m => m.GroupId == groupId).ExecuteDeleteAsync(token);
            var deletedAt = DateTime.UtcNow;
            await db.Groups.Where(g => g.Id == groupId)
                .ExecuteUpdateAsync(set => set.SetProperty(g => g.DeletedAt, deletedAt), token);
            notice = await InsertSystemNoticeAsync(groupId, "Group deleted.", token, deletedAt);
        }, token);
        await PublishMembershipNoticeAsync(notice, groupId, memberIds, MembershipAction.DeleteGroup);
    }

    // ---- Members ----

    // Role sort: highest role first (IGroupPolicy.GetAllMemberRoles order; unknown roles last), then by join time;
    // keyset (role rank, JoinedAt, PlayerId) ascending. Name sort: keyset (player Name, PlayerId) ascending.
    // Joined sort: keyset (JoinedAt, PlayerId) ascending.
    public async Task<Page<GroupMember>> GetMembersAsync(
        Guid groupId,
        MemberSort sort,
        string? cursor,
        int? limit,
        CancellationToken token)
    {
        var take = Paging.ClampLimit(limit);
        var after = Paging.DecodeSorted(cursor, sort, sort == MemberSort.Role ? 3 : 2);
        if (!await db.Groups.AnyAsync(g => g.Id == groupId, token))
            throw new GroupException(404, "Group not found.");
        var query = db.GroupMembers.AsNoTracking()
            .Where(m => m.GroupId == groupId)
            .Select(RankedMemberProjection());
        switch (sort)
        {
            case MemberSort.Name:
                if (after is not null)
                {
                    var name = after.String(0);
                    var id = after.Guid(1);
                    query = query.Where(r => string.Compare(r.Player.Name, name) > 0
                                             || (r.Player.Name == name && r.Member.PlayerId > id));
                }
                query = query.OrderBy(r => r.Player.Name).ThenBy(r => r.Member.PlayerId);
                break;
            case MemberSort.Joined:
                if (after is not null)
                {
                    var joinedAt = after.Time(0);
                    var id = after.Guid(1);
                    query = query.Where(r => r.Member.JoinedAt > joinedAt
                                             || (r.Member.JoinedAt == joinedAt && r.Member.PlayerId > id));
                }
                query = query.OrderBy(r => r.Member.JoinedAt).ThenBy(r => r.Member.PlayerId);
                break;
            default:
                if (after is not null)
                {
                    var rank = after.Int(0);
                    var joinedAt = after.Time(1);
                    var id = after.Guid(2);
                    query = query.Where(r => r.Rank > rank
                                             || (r.Rank == rank && (r.Member.JoinedAt > joinedAt
                                                 || (r.Member.JoinedAt == joinedAt && r.Member.PlayerId > id))));
                }
                query = query.OrderBy(r => r.Rank).ThenBy(r => r.Member.JoinedAt).ThenBy(r => r.Member.PlayerId);
                break;
        }
        var rows = await query
            .Take(take + 1)
            .ToListAsync(token);
        return Paging.ToPage(rows, take, r => sort switch
            {
                MemberSort.Name => Paging.EncodeSorted(sort, r.Player.Name, r.Member.PlayerId),
                MemberSort.Joined => Paging.EncodeSorted(sort, r.Member.JoinedAt, r.Member.PlayerId),
                _ => Paging.EncodeSorted(sort, r.Rank, r.Member.JoinedAt, r.Member.PlayerId),
            })
            .Map(r =>
            {
                r.Member.Player = r.Player;
                return r.Member;
            });
    }

    private sealed class RankedMember
    {
        public GroupMember Member { get; init; } = null!;
        public Player Player { get; init; } = null!;
        public int Rank { get; init; }
    }

    // m => new RankedMember { Member = m, Player = m.Player, Rank = m.Role == roles[0] ? 0 : m.Role == roles[1] ? 1 : ... : roles.Count }
    private Expression<Func<GroupMember, RankedMember>> RankedMemberProjection()
    {
        var roles = policy.GetAllMemberRoles();
        var member = Expression.Parameter(typeof(GroupMember), "m");
        var role = Expression.Property(member, nameof(GroupMember.Role));
        Expression rank = Expression.Constant(roles.Count);
        for (var i = roles.Count - 1; i >= 0; i--)
            rank = Expression.Condition(Expression.Equal(role, Expression.Constant(roles[i])), Expression.Constant(i), rank);
        var body = Expression.MemberInit(Expression.New(typeof(RankedMember)),
            Expression.Bind(typeof(RankedMember).GetProperty(nameof(RankedMember.Member))!, member),
            Expression.Bind(typeof(RankedMember).GetProperty(nameof(RankedMember.Player))!,
                Expression.Property(member, nameof(GroupMember.Player))),
            Expression.Bind(typeof(RankedMember).GetProperty(nameof(RankedMember.Rank))!, rank));
        return Expression.Lambda<Func<GroupMember, RankedMember>>(body, member);
    }

    // The owner must transfer ownership or delete the group instead.
    public async Task LeaveGroupAsync(Guid playerId, Guid groupId, CancellationToken token)
    {
        Message? notice = null;
        await InGroupTransactionAsync(groupId, async () =>
        {
            var member = await FindMemberAsync(groupId, playerId, token)
                ?? throw new GroupException(404, "You are not a member of this group.");
            if (member.Role == policy.OwnerRole)
                throw new GroupException(409, "The owner can't leave. Transfer ownership or delete the group.");
            db.GroupMembers.Remove(member);
            notice = await InsertMembershipNoticeAsync(groupId, playerId, " left the group.", token);
        }, token);
        await PublishMembershipNoticeAsync(notice, groupId, [playerId], MembershipAction.Leave);
    }

    // Owner can remove anyone else; an admin can remove members only.
    public async Task RemoveMemberAsync(Guid playerId, Guid groupId, Guid memberId, CancellationToken token)
    {
        if (playerId == memberId)
            throw new GroupException(400, "Use leave to remove yourself.");
        Message? notice = null;
        await InGroupTransactionAsync(groupId, async () =>
        {
            var actor = await GetActorAsync(groupId, playerId, token);
            var member = await FindMemberAsync(groupId, memberId, token)
                ?? throw new GroupException(404, "That player is not a member of this group.");
            var action = member.Role == policy.AdminRole ? GroupAction.RemoveAdmin : GroupAction.RemoveMember;
            if (member.Role == policy.OwnerRole || !policy.AllowAction(actor.Role, actor.Player, action))
                throw new GroupException(403, "You can't remove this member.");
            db.GroupMembers.Remove(member);
            notice = await InsertMembershipNoticeAsync(groupId, memberId, " was removed from the group.", token);
        }, token);
        await PublishMembershipNoticeAsync(notice, groupId, [memberId], MembershipAction.Leave);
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
            var invitee = await playerRepo.FindActiveByIdWithReadLockAsync(inviteeId, token);
            if (invitee is null)
                throw new GroupException(404, "Player not found or banned.");
            if (!invitee.CanReceiveGroupInvites)
                throw new GroupException(403, "That player is not accepting group invitations.");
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

    // Pending invitations the caller received, newest first.
    public Task<Page<GroupInvitation>> GetMyInvitationsAsync(
        Guid playerId, 
        string? cursor,
        int? limit,
        CancellationToken token) =>
        InvitationsPageAsync(
            InvitationsQuery().Where(i => i.InviteeId == playerId
                                          && i.AcceptedAt == null && i.RejectedAt == null && i.CancelledAt == null),
            cursor, limit, token);

    // Pending invitations of a group, newest first; owner and admins only.
    public async Task<Page<GroupInvitation>> GetGroupInvitationsAsync(
        Guid playerId, 
        Guid groupId,
        string? cursor,
        int? limit,
        CancellationToken token)
    {
        await RequireAllowedAsync(groupId, playerId, GroupAction.ViewInvitations, "You can't see this group's invitations.", token);
        return await InvitationsPageAsync(
            InvitationsQuery().Where(i => i.GroupId == groupId
                                          && i.AcceptedAt == null && i.RejectedAt == null && i.CancelledAt == null),
            cursor, limit, token);
    }

    // Keyset: Id descending (version 7 IDs sort by creation time).
    private static async Task<Page<GroupInvitation>> InvitationsPageAsync(IQueryable<GroupInvitation> query,
        string? cursor, int? limit, CancellationToken token)
    {
        var take = Paging.ClampLimit(limit);
        if (Paging.Decode(cursor, 1) is { } after)
        {
            var id = after.Guid(0);
            query = query.Where(i => i.Id < id);
        }
        var rows = await query.OrderByDescending(i => i.Id).Take(take + 1).ToListAsync(token);
        return Paging.ToPage(rows, take, i => Paging.Encode(i.Id));
    }

    public async Task AcceptInvitationAsync(
        Guid playerId, 
        Guid invitationId, 
        CancellationToken token)
    {
        var groupId = await GroupOfInvitationAsync(invitationId, i => i.InviteeId == playerId, token);
        Message? notice = null;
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
            notice = await InsertMembershipNoticeAsync(groupId, playerId, " joined the group.", token);
        }, token);
        await PublishMembershipNoticeAsync(notice, groupId, [playerId], MembershipAction.Join);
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

    // Pending join requests the caller sent, newest first.
    public Task<Page<GroupJoinRequest>> GetMyJoinRequestsAsync(
        Guid playerId, 
        string? cursor,
        int? limit,
        CancellationToken token) =>
        JoinRequestsPageAsync(
            JoinRequestsQuery().Where(r => r.RequesterId == playerId
                                           && r.AcceptedAt == null && r.RejectedAt == null && r.CancelledAt == null),
            cursor, limit, token);

    // Pending join requests of a group, newest first; owner and admins only.
    public async Task<Page<GroupJoinRequest>> GetGroupJoinRequestsAsync(
        Guid playerId, 
        Guid groupId, 
        string? cursor,
        int? limit,
        CancellationToken token)
    {
        await RequireAllowedAsync(groupId, playerId, GroupAction.ViewJoinRequests, "You can't see this group's join requests.", token);
        return await JoinRequestsPageAsync(
            JoinRequestsQuery().Where(r => r.GroupId == groupId
                                           && r.AcceptedAt == null && r.RejectedAt == null && r.CancelledAt == null),
            cursor, limit, token);
    }

    // Keyset: Id descending (version 7 IDs sort by creation time).
    private static async Task<Page<GroupJoinRequest>> JoinRequestsPageAsync(IQueryable<GroupJoinRequest> query,
        string? cursor, int? limit, CancellationToken token)
    {
        var take = Paging.ClampLimit(limit);
        if (Paging.Decode(cursor, 1) is { } after)
        {
            var id = after.Guid(0);
            query = query.Where(r => r.Id < id);
        }
        var rows = await query.OrderByDescending(r => r.Id).Take(take + 1).ToListAsync(token);
        return Paging.ToPage(rows, take, r => Paging.Encode(r.Id));
    }

    public async Task AcceptJoinRequestAsync(Guid playerId, Guid requestId, CancellationToken token)
    {
        var (groupId, requesterId) = await GroupOfJoinRequestAsync(requestId, token);
        Message? notice = null;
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
            notice = await InsertMembershipNoticeAsync(groupId, request.RequesterId, " joined the group.", token);
        }, token);
        await PublishMembershipNoticeAsync(notice, groupId, [requesterId], MembershipAction.Join);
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

    private Task<Message?> InsertMembershipNoticeAsync(Guid groupId, Guid playerId, string suffix,
        CancellationToken token) => InsertSystemNoticeAsync(groupId, $"<player id=\"{playerId:D}\"/>{suffix}", token);

    // Allocate the system message's sequence under the same room row lock used by user sends.
    private async Task<Message?> InsertSystemNoticeAsync(Guid groupId, string content, CancellationToken token,
        DateTime? deletedAt = null)
    {
        var messages = await db.Messages.FromSqlRaw($$"""
            WITH updated_room AS (
                UPDATE "{{nameof(AppDbContext.ChatRooms)}}"
                SET "{{nameof(ChatRoom.LastMessageSeqId)}}" = "{{nameof(ChatRoom.LastMessageSeqId)}}" + 1,
                    "{{nameof(ChatRoom.LastActivityAt)}}" = GREATEST("{{nameof(ChatRoom.LastActivityAt)}}", clock_timestamp()),
                    "{{nameof(ChatRoom.DeletedAt)}}" = {3}::timestamptz
                WHERE "{{nameof(ChatRoom.GroupId)}}" = {0}
                  AND "{{nameof(ChatRoom.DeletedAt)}}" IS NULL
                RETURNING "{{nameof(ChatRoom.Id)}}", "{{nameof(ChatRoom.LastMessageSeqId)}}", "{{nameof(ChatRoom.LastActivityAt)}}"
            )
            INSERT INTO "{{nameof(AppDbContext.Messages)}}" (
                "{{nameof(Message.Id)}}", "{{nameof(Message.RoomId)}}", "{{nameof(Message.SeqId)}}", "{{nameof(Message.Type)}}",
                "{{nameof(Message.ContentType)}}", "{{nameof(Message.Content)}}", "{{nameof(Message.Timestamp)}}"
            )
            SELECT {1}, r."{{nameof(ChatRoom.Id)}}", r."{{nameof(ChatRoom.LastMessageSeqId)}}", {{(int)MessageType.System}},
                   {{(int)MessageContentType.Text}}, {2}, r."{{nameof(ChatRoom.LastActivityAt)}}"
            FROM updated_room r
            RETURNING *
            """, groupId, Guid.CreateVersion7(), content, (object?)deletedAt ?? DBNull.Value).AsNoTracking().ToListAsync(token);
        return messages.SingleOrDefault();
    }

    private enum MembershipAction { Join, Leave, DeleteGroup }

    // The change has committed. Finish cache invalidation and publication even if the caller disconnects.
    private async Task PublishMembershipNoticeAsync(Message? notice, Guid groupId,
        IReadOnlyCollection<Guid> memberIds, MembershipAction action)
    {
        if (notice?.RoomId is not { } roomId)
            return;

        var deletion = action == MembershipAction.DeleteGroup ? ChatMessageSnapshot.From(roomId, notice) : null;
        try
        {
            if (action == MembershipAction.Join)
                await membershipCache.AddRoomAsync(roomId, memberIds.Single(), groupId);
            else
                await membershipCache.RemoveAccessAsync(roomId, memberIds, groupId, deletion, CancellationToken.None);
        }
        finally
        {
            await recentMessageCache.AddAsync(roomId, notice);
        }
    }

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private class GroupAndLastMessageSeq
    {
        public Guid Id { get; set; }
        public long LastMessageSeqId { get; set; }
    }
    
    private async Task<GroupAndLastMessageSeq> GetGroupRoomIdAsync(Guid groupId, CancellationToken token) =>
        await db.ChatRooms.AsNoTracking()
            .Where(r => r.GroupId == groupId && r.DeletedAt == null)
            .Select(r => new GroupAndLastMessageSeq
            {
                Id = r.Id, 
                LastMessageSeqId = r.LastMessageSeqId
            })
            .FirstAsync(token);
    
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
        await db.SaveChangesAsync(token);
        var groupIdAndLastMessageSeq = await GetGroupRoomIdAsync(groupId, token);
        await db.ChatRoomMemberLastSeens.ToLinqToDBTable().InsertOrUpdateAsync(
            () => new ChatRoomMemberLastSeen
            {
                RoomId = groupIdAndLastMessageSeq.Id,
                PlayerId = playerId,
                LastSeenMessageSeqId = groupIdAndLastMessageSeq.LastMessageSeqId,
                LastSeenAt = now
            },
            seen => new ChatRoomMemberLastSeen
            {
                LastSeenMessageSeqId = groupIdAndLastMessageSeq.LastMessageSeqId,
                LastSeenAt = now
            },
            token: token);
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
        Expression<Func<GroupInvitation, bool>> visibleTo, CancellationToken token)
    {
        var groupId = await db.GroupInvitations.AsNoTracking()
            .Where(i => i.Id == invitationId)
            .Where(visibleTo)
            .Select(i => (Guid?)i.GroupId)
            .FirstOrDefaultAsync(token);
        return groupId ?? throw new GroupException(404, "Invitation not found.");
    }

    private async Task<GroupInvitation> PendingInvitationAsync(Guid invitationId,
        Expression<Func<GroupInvitation, bool>> visibleTo, CancellationToken token)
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
        Expression<Func<GroupJoinRequest, bool>> visibleTo, CancellationToken token)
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

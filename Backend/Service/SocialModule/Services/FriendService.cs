using LinqToDB;
using LinqToDB.DataProvider.PostgreSQL;
using LinqToDB.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Service.ChatModule.Models;
using Service.PlayerModule.Repositories;
using Service.Shared;
using Service.SocialModule.Models;
using Service.SocialModule.Policies;

namespace Service.SocialModule.Services;

public class FriendService(
    IPlayerRepository playerRepo,
    AppDbContext dbContext,
    IFriendPolicy friendPolicy,
    FriendMembershipCache membershipCache
)
{
    // Returns the new request's ID.
    public async Task<Guid> CreateFriendRequestAsync(
        Guid playerId, 
        Guid bodyReceiverId, 
        string? message,
        CancellationToken token)
    {
        message = NormalizeText(message, FriendModelLimits.RequestMessageMaxLength, "message");
        // Implementation for creating a friend request
        // This is a placeholder for the actual logic that would interact with the database or other services.
        if (playerId == bodyReceiverId)
            throw new FriendException(400, "Cannot send friend request to yourself.");

        
        await using var transaction = await dbContext.Database.BeginTransactionAsync(token);
        await LockPlayersAsync([playerId, bodyReceiverId], token);
        
        var receiver = await playerRepo.FindActiveByIdWithReadLockAsync(bodyReceiverId, token);
        if (receiver == null)
            throw new FriendException(404, "Target player is banned or not found.");
        if (!receiver.CanReceiveFriendRequests)
            throw new FriendException(403, "The target player is not accepting friend requests.");
        
        var isInBlacklist = await IsBlockedAsync(playerId, bodyReceiverId, token);
        if (isInBlacklist)
            throw new FriendException(403, "Cannot send friend request. You are blocked by this player or you have blocked them.");
        
        var isFriend = await GetFriendAsync(playerId, bodyReceiverId, token);
        if (isFriend != null)
            throw new FriendException(409, "You are already friends with this player.");
        
        var hasPendingRequest = await dbContext.FriendRequests
            .AnyAsync(fr => ((fr.RequesterId == playerId && fr.ReceiverId == bodyReceiverId)
                             || (fr.RequesterId == bodyReceiverId && fr.ReceiverId == playerId))
                && fr.AcceptedAt == null && fr.RejectedAt == null && fr.CancelledAt == null, token);
        if (hasPendingRequest)
            throw new FriendException(409, "There is already a pending friend request between you and this player.");
        
        await friendPolicy.CheckSendFriendRequestAsync(playerId, bodyReceiverId, token);
        
        var friendRequest = new FriendRequest
        {
            Id = Guid.NewGuid(),
            RequesterId = playerId,
            ReceiverId = bodyReceiverId,
            CreatedAt = DateTime.UtcNow,
            Message = message,
        };
        dbContext.FriendRequests.Add(friendRequest);
        
        try
        {
            await dbContext.SaveChangesAsync(token);
        } catch (DbUpdateException ex) when (DbException.IsUniqueViolation(ex))
        {
            throw new FriendException(409, "There is already a pending friend request between you and this player.");
        }
        await transaction.CommitAsync(token);
        return friendRequest.Id;
    }

    
    public enum FriendRequestFilter
    {
        All,
        Pending,
        Accepted,
        Rejected,
        Cancelled
    }
    
    public enum FriendRequestDirection
    {
        Sent,
        Received
    }
    
    // Keyset: (CreatedAt, Id), descending for Newest, ascending for Oldest.
    public async Task<Page<FriendRequest>> GetSelfFriendRequestsAsync(
        Guid playerId,
        FriendRequestFilter filter,
        FriendRequestDirection direction,
        FriendRequestSort sort,
        string? cursor,
        int? limit,
        CancellationToken token)
    {
        var take = Paging.ClampLimit(limit);
        var after = Paging.DecodeSorted(cursor, sort, 2);
        // Requester and receiver are loaded so the APIs can return both players' names.
        var query = dbContext.FriendRequests.AsNoTracking()
            .Include(fr => fr.Requester)
            .Include(fr => fr.Receiver)
            .AsQueryable();
        query = direction == FriendRequestDirection.Sent 
            ? query.Where(fr => fr.RequesterId == playerId) 
            : query.Where(fr => fr.ReceiverId == playerId);
        query =  filter switch
        {
            FriendRequestFilter.All =>  query,
            FriendRequestFilter.Accepted => query
                .Where(fr => fr.AcceptedAt != null),
            FriendRequestFilter.Rejected => query
                .Where(fr => fr.RejectedAt != null),
            FriendRequestFilter.Cancelled => query
                .Where(fr => fr.CancelledAt != null),
            _ => query
                .Where(fr => fr.AcceptedAt == null 
                             && fr.RejectedAt == null 
                             && fr.CancelledAt == null)
        };
        var newest = sort == FriendRequestSort.Newest;
        if (after is not null)
        {
            var createdAt = after.Time(0);
            var id = after.Guid(1);
            query = newest
                ? query.Where(fr => fr.CreatedAt < createdAt || (fr.CreatedAt == createdAt && fr.Id < id))
                : query.Where(fr => fr.CreatedAt > createdAt || (fr.CreatedAt == createdAt && fr.Id > id));
        }
        query = newest
            ? query.OrderByDescending(fr => fr.CreatedAt).ThenByDescending(fr => fr.Id)
            : query.OrderBy(fr => fr.CreatedAt).ThenBy(fr => fr.Id);
        var rows = await query
            .Take(take + 1)
            .ToListAsync(token);
        return Paging.ToPage(rows, take, fr => Paging.EncodeSorted(sort, fr.CreatedAt, fr.Id));
    }
    
    public async Task AcceptFriendRequestAsync(Guid playerId, Guid requestId, CancellationToken token)
    {
        var friendRequest = await GetFriendRequestForReceiverNoTrackingAsync(playerId, requestId, token);
        if (friendRequest == null)
            throw new FriendException(404, "Friend request not found.");
        
        await using var transaction = await dbContext.Database.BeginTransactionAsync(token);
        await LockPlayersAsync([friendRequest.RequesterId, friendRequest.ReceiverId], token);
        friendRequest = await GetFriendRequestForReceiverForUpdateAsync(playerId, requestId, token);
        
        if (friendRequest == null)
            throw new FriendException(404, "Friend request not found.");
        if (friendRequest.AcceptedAt != null)
            throw new FriendException(409, "Friend request has already been accepted.");
        if (friendRequest.RejectedAt != null)
            throw new FriendException(409, "Friend request has already been rejected.");
        if (friendRequest.CancelledAt != null)
            throw new FriendException(409, "Friend request has already been cancelled.");
        
        if (await playerRepo.FindActiveByIdWithReadLockAsync(friendRequest.RequesterId, token) is null)
            throw new FriendException(404, "Requester player is banned.");
        
        await friendPolicy.CheckAcceptFriendRequestAsync(friendRequest.RequesterId, friendRequest.ReceiverId, token);
        
        var now = DateTime.UtcNow;
        var friend = new Friend
        {
            PlayerId = friendRequest.RequesterId,
            FriendId = friendRequest.ReceiverId,
            CreatedAt = now,
            FromRequestId = friendRequest.Id,
        };
        friendRequest.AcceptedAt = now;
        dbContext.Friends.Add(friend);
        await dbContext.SaveChangesAsync(token);
        
        await transaction.CommitAsync(token);
        await membershipCache.InvalidateAsync(friend.PlayerId, friend.FriendId);
    }
    
    public async Task RejectFriendRequestAsync(Guid playerId, Guid requestId, CancellationToken token)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(token);
        var friendRequest = await GetFriendRequestForReceiverForUpdateAsync(playerId, requestId, token);
        
        if (friendRequest == null)
            throw new FriendException(404, "Friend request not found.");
        if (friendRequest.AcceptedAt != null)
            throw new FriendException(409, "Friend request has already been accepted.");
        if (friendRequest.RejectedAt != null)
            throw new FriendException(409, "Friend request has already been rejected.");
        if (friendRequest.CancelledAt != null)
            throw new FriendException(409, "Friend request has already been cancelled.");

        friendRequest.RejectedAt = DateTime.UtcNow;
        await dbContext.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
    }
    
    public async Task CancelFriendRequestAsync(Guid playerId, Guid requestId, CancellationToken token)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(token);
        var friendRequest = await GetFriendRequestForRequesterForUpdateAsync(playerId, requestId, token);
        
        if (friendRequest == null)
            throw new FriendException(404, "Friend request not found.");
        if (friendRequest.AcceptedAt != null)
            throw new FriendException(409, "Friend request has already been accepted.");
        if (friendRequest.RejectedAt != null)
            throw new FriendException(409, "Friend request has already been rejected.");
        if (friendRequest.CancelledAt != null)
            throw new FriendException(409, "Friend request has already been cancelled.");
        
        friendRequest.CancelledAt = DateTime.UtcNow;
        await dbContext.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
    }
    
    private async Task<FriendRequest?> GetFriendRequestForRequesterForUpdateAsync(Guid playerId, Guid requestId, CancellationToken token)
    {
        return await LinqToDB.Async.AsyncExtensions.FirstOrDefaultAsync(dbContext.FriendRequests
            .ToLinqToDB()
            .SubQueryHint(PostgreSQLHints.ForNoKeyUpdate),
            fr => fr.Id == requestId && fr.RequesterId == playerId, token);
    }
    
    
    
    private async Task<FriendRequest?> GetFriendRequestForReceiverNoTrackingAsync(Guid playerId, Guid requestId, CancellationToken token)
    {
        return await LinqToDB.Async.AsyncExtensions.FirstOrDefaultAsync(dbContext.FriendRequests
            .ToLinqToDB(),
            fr => fr.Id == requestId && fr.ReceiverId == playerId, token);
    }
    
    private async Task<FriendRequest?> GetFriendRequestForReceiverForUpdateAsync(Guid playerId, Guid requestId, CancellationToken token)
    {
        return await LinqToDB.Async.AsyncExtensions.FirstOrDefaultAsync(dbContext.FriendRequests
            .ToLinqToDB()
            .SubQueryHint(PostgreSQLHints.ForNoKeyUpdate),
            fr => fr.Id == requestId && fr.ReceiverId == playerId, token);
    }

    
    // The caller's friends, sorted by the friend's name.
    public Task<Page<Friend>> GetSelfFriendsAsync(
        Guid playerId,
        FriendSort sort,
        string? cursor,
        int? limit,
        CancellationToken token) =>
        FriendsPageAsync(playerId, sort, cursor, limit, token);
    
    // Another player's friends, sorted by name. 403 when that player hides them or either side blocked the other.
    public async Task<Page<Friend>> GetFriendsByPlayerIdAsync(
        Guid playerId, 
        Guid targetPlayerId,
        FriendSort sort,
        string? cursor,
        int? limit,
        CancellationToken token)
    {
        if (playerId == targetPlayerId)
            throw new FriendException(400, "Cannot retrieve friends for yourself. Use GetFriendsAsync instead.");
        
        // Check the current visibility before returning the list, even if a cached profile is stale.
        var canSeeFriends = await dbContext.Players.AsNoTracking()
            .Where(p => p.Id == targetPlayerId)
            .Select(p => (bool?)p.CanOtherPlayersSeeFriends)
            .SingleOrDefaultAsync(token);
        if (canSeeFriends is null)
            throw new FriendException(404, "Target player not found.");
        if (canSeeFriends == false)
            throw new FriendException(403, "You are not allowed to view this player's friends.");
        
        var isBlacklisted = await IsBlockedAsync(playerId, targetPlayerId, token);
        if (isBlacklisted)
            throw new FriendException(403, "Cannot retrieve friends. You are blocked by this player or you have blocked them.");
        return await FriendsPageAsync(targetPlayerId, sort, cursor, limit, token);
    }

    // Friends of owner. Keyset, on the other player of each friendship: Name sort (Name, Id) ascending;
    // Recent sort (CreatedAt, Id) descending.
    private async Task<Page<Friend>> FriendsPageAsync(Guid owner, FriendSort sort, string? cursor, int? limit,
        CancellationToken token)
    {
        var take = Paging.ClampLimit(limit);
        var after = Paging.DecodeSorted(cursor, sort, 2);
        var query = dbContext.Friends.AsNoTracking()
            .Include(f => f.Player)
            .Include(f => f.FriendPlayer)
            .Where(f => f.PlayerId == owner || f.FriendId == owner);
        if (sort == FriendSort.Recent)
        {
            if (after is not null)
            {
                var createdAt = after.Time(0);
                var id = after.Guid(1);
                query = query.Where(f => f.CreatedAt < createdAt
                                         || (f.CreatedAt == createdAt
                                             && (f.PlayerId == owner ? f.FriendId : f.PlayerId) < id));
            }
            query = query
                .OrderByDescending(f => f.CreatedAt)
                .ThenByDescending(f => f.PlayerId == owner ? f.FriendId : f.PlayerId);
        }
        else
        {
            if (after is not null)
            {
                var name = after.String(0);
                var id = after.Guid(1);
                query = query.Where(f =>
                    string.Compare(f.PlayerId == owner ? f.FriendPlayer.Name : f.Player.Name, name) > 0
                    || ((f.PlayerId == owner ? f.FriendPlayer.Name : f.Player.Name) == name
                        && (f.PlayerId == owner ? f.FriendId : f.PlayerId) > id));
            }
            query = query
                .OrderBy(f => f.PlayerId == owner ? f.FriendPlayer.Name : f.Player.Name)
                .ThenBy(f => f.PlayerId == owner ? f.FriendId : f.PlayerId);
        }
        var rows = await query
            .Take(take + 1)
            .ToListAsync(token);
        return Paging.ToPage(rows, take, f =>
        {
            var (otherId, otherName) = f.PlayerId == owner
                ? (f.FriendId, f.FriendPlayer.Name)
                : (f.PlayerId, f.Player.Name);
            return sort == FriendSort.Recent
                ? Paging.EncodeSorted(sort, f.CreatedAt, otherId)
                : Paging.EncodeSorted(sort, otherName, otherId);
        });
    }
    
    // Display flags for player search and batch lookup only. Permissions and writes use database rows.
    internal Task<IReadOnlySet<Guid>> GetFriendIdsAsync(Guid playerId, CancellationToken token) =>
        GetCachedIdsAsync(membershipCache.ReadAsync(playerId, token), () => dbContext.Friends
            .Where(f => f.PlayerId == playerId || f.FriendId == playerId)
            .Select(f => f.PlayerId == playerId ? f.FriendId : f.PlayerId), token);

    // A block in either direction sets IsBlocked without revealing who initiated it.
    internal Task<IReadOnlySet<Guid>> GetBlockedIdsAsync(Guid playerId, CancellationToken token) =>
        GetCachedIdsAsync(membershipCache.ReadBlacklistAsync(playerId, token), () => dbContext.BlacklistEntries
            .Where(b => b.PlayerId == playerId || b.BlockedPlayerId == playerId)
            .Select(b => b.PlayerId == playerId ? b.BlockedPlayerId : b.PlayerId), token);

    private async Task<IReadOnlySet<Guid>> GetCachedIdsAsync(Task<FriendMembershipCache.Lookup> read,
        Func<IQueryable<Guid>> source, CancellationToken token)
    {
        var lookup = await read;
        if (lookup.Ids != null)
            return lookup.Ids;

        var query = source();
        var ids = await query.ToHashSetAsync(token);
        if (lookup.Reservation != null &&
            await membershipCache.TryFillAsync(lookup, ids, token) == FriendMembershipCache.FillResult.ReservationLost)
            return await query.ToHashSetAsync(token);
        return ids;
    }

    public async Task<bool> IsBlockedAsync(Guid playerId, Guid targetPlayerId, CancellationToken token)
    {
        return await dbContext.BlacklistEntries
            .AnyAsync(b => 
                (b.PlayerId == playerId && b.BlockedPlayerId == targetPlayerId) 
                || (b.PlayerId == targetPlayerId && b.BlockedPlayerId == playerId), token);
    }
    
    private async Task<Friend?> GetFriendAsync(Guid playerId, Guid targetPlayerId, CancellationToken token)
    {
        return await dbContext.Friends
            .Include(f => f.Player)
            .Include(f => f.FriendPlayer)
            .FirstOrDefaultAsync(f => (f.PlayerId == playerId && f.FriendId == targetPlayerId) 
                           || (f.PlayerId == targetPlayerId && f.FriendId == playerId), token);
    }
    
    
    public async Task AddBlacklistEntryAsync(
        Guid playerId, 
        Guid blockedPlayerId, 
        CancellationToken token)
    {
        if (playerId == blockedPlayerId)
            throw new FriendException(400, "Cannot block yourself.");
        
        var target = await playerRepo.FindByIdAsync(blockedPlayerId, token);
        if (target == null)
            throw new FriendException(404, "Target player not found.");
        
        await using var transaction = await dbContext.Database.BeginTransactionAsync(token);
        
        await LockPlayersAsync([playerId, blockedPlayerId], token);
        
        var entry = new BlacklistEntry
        {
            PlayerId = playerId,
            BlockedPlayerId = blockedPlayerId,
            CreatedAt = DateTime.UtcNow
        };
        dbContext.BlacklistEntries.Add(entry);
        try
        {
            await dbContext.SaveChangesAsync(token);
        } catch (DbUpdateException ex) when (DbException.IsUniqueViolation(ex))
        {
            throw new FriendException(409, "You have already blocked this player.");
        }
        
        // The pair lock already serializes this with Create/Accept, so the DELETEs need no extra row locks.
        await dbContext.Friends
            .ToLinqToDB()
            .Where(f => (f.PlayerId == playerId && f.FriendId == blockedPlayerId) 
                           || (f.PlayerId == blockedPlayerId && f.FriendId == playerId))
            .DeleteAsync(token);
        await dbContext.FriendRequests
            .ToLinqToDB()
            .Where(fr => ((fr.RequesterId == playerId && fr.ReceiverId == blockedPlayerId) 
                           || (fr.RequesterId == blockedPlayerId && fr.ReceiverId == playerId))
                            && fr.AcceptedAt == null && fr.RejectedAt == null && fr.CancelledAt == null)
            .DeleteAsync(token);
        await dbContext.ChatRooms
            .ToLinqToDB()
            .Where(cr => cr.Type == ChatRoomType.DirectMessage
                         && ((cr.PlayerId1 == playerId && cr.PlayerId2 == blockedPlayerId) 
                             || (cr.PlayerId1 == blockedPlayerId && cr.PlayerId2 == playerId)))
            .Set(c => c.DeactivatedAt, DateTime.UtcNow)
            .UpdateAsync(token);
        
        await transaction.CommitAsync(token);
        await Task.WhenAll(membershipCache.InvalidateAsync(playerId, blockedPlayerId),
            membershipCache.InvalidateBlacklistAsync(playerId, blockedPlayerId));
    }
    
    public async Task RemoveBlacklistEntryAsync(Guid playerId, Guid blockedPlayerId, CancellationToken token)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(token);
        var res = await dbContext.BlacklistEntries
            .ToLinqToDB()
            .Where(b => b.PlayerId == playerId && b.BlockedPlayerId == blockedPlayerId)
            .DeleteWithOutputAsync(b => b)
            .FirstOrDefaultAsync(token);
        if (res == null)
            throw new FriendException(404, "Blacklist entry not found.");
        await dbContext.ChatRooms
            .ToLinqToDB()
            .Where(cr => cr.Type == ChatRoomType.DirectMessage
                         && ((cr.PlayerId1 == playerId && cr.PlayerId2 == blockedPlayerId) 
                             || (cr.PlayerId1 == blockedPlayerId && cr.PlayerId2 == playerId)))
            .Set(c => c.DeactivatedAt,  (DateTime?) null)
            .UpdateAsync(token);
        await transaction.CommitAsync(token);
        await membershipCache.InvalidateBlacklistAsync(playerId, blockedPlayerId);
    }
    
    // Keyset: Recent sort (CreatedAt, BlockedPlayerId) descending; Name sort (blocked player's Name,
    // BlockedPlayerId) ascending.
    public async Task<Page<BlacklistEntry>> GetBlacklistAsync(
        Guid playerId, 
        BlockSort sort,
        string? cursor,
        int? limit,
        CancellationToken token)
    {
        var take = Paging.ClampLimit(limit);
        var after = Paging.DecodeSorted(cursor, sort, 2);
        var query = dbContext.BlacklistEntries.AsNoTracking()
            .Include(b => b.BlockedPlayer)
            .Where(b => b.PlayerId == playerId);
        if (sort == BlockSort.Name)
        {
            if (after is not null)
            {
                var name = after.String(0);
                var id = after.Guid(1);
                query = query.Where(b => string.Compare(b.BlockedPlayer.Name, name) > 0
                                         || (b.BlockedPlayer.Name == name && b.BlockedPlayerId > id));
            }
            query = query.OrderBy(b => b.BlockedPlayer.Name).ThenBy(b => b.BlockedPlayerId);
        }
        else
        {
            if (after is not null)
            {
                var createdAt = after.Time(0);
                var id = after.Guid(1);
                query = query.Where(b => b.CreatedAt < createdAt
                                         || (b.CreatedAt == createdAt && b.BlockedPlayerId < id));
            }
            query = query.OrderByDescending(b => b.CreatedAt).ThenByDescending(b => b.BlockedPlayerId);
        }
        var rows = await query
            .Take(take + 1)
            .ToListAsync(token);
        return Paging.ToPage(rows, take, b => sort == BlockSort.Name
            ? Paging.EncodeSorted(sort, b.BlockedPlayer.Name, b.BlockedPlayerId)
            : Paging.EncodeSorted(sort, b.CreatedAt, b.BlockedPlayerId));
    }
    
    private async Task LockPlayersAsync(List<Guid> playerIds, CancellationToken token)
    {
        await DbLock.LockItemsAsync(dbContext, "friend_service_player", playerIds, token);
    }
    
    // Sets the caller's private note about a friend (null or blank clears it). Each side of a friendship
    // has its own column, so neither player can read or overwrite the other's note.
    public async Task SetFriendNoteAsync(Guid playerId, Guid friendId, string? note, CancellationToken token)
    {
        note = NormalizeText(note, FriendModelLimits.NoteMaxLength, "note");
        var updated = await dbContext.Friends
            .ToLinqToDB()
            .Where(f => f.PlayerId == playerId && f.FriendId == friendId)
            .Set(f => f.PlayerNote, note)
            .UpdateAsync(token);
        if (updated == 0)
            updated = await dbContext.Friends
                .ToLinqToDB()
                .Where(f => f.PlayerId == friendId && f.FriendId == playerId)
                .Set(f => f.FriendNote, note)
                .UpdateAsync(token);
        if (updated == 0)
            throw new FriendException(404, "Friend relationship not found.");
    }

    // Trims the text; blank becomes null. Longer than maxLength is a 400.
    private static string? NormalizeText(string? text, int maxLength, string field)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text))
            return null;
        if (text.Length > maxLength)
            throw new FriendException(400, $"The {field} must be at most {maxLength} characters.");
        return text;
    }

    public async Task RemoveFriendAsync(Guid playerId, Guid friendId, CancellationToken token)
    {
        var res = await dbContext.Friends
            .ToLinqToDB()
            .Where(f => (f.PlayerId == playerId && f.FriendId == friendId) 
                           || (f.PlayerId == friendId && f.FriendId == playerId))
            .DeleteWithOutputAsync(f => f)
            .FirstOrDefaultAsync(token);
        if (res == null)
            throw new FriendException(404, "Friend relationship not found.");
        await membershipCache.InvalidateAsync(playerId, friendId);
    }
}

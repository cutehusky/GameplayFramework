using LinqToDB;
using LinqToDB.DataProvider.PostgreSQL;
using LinqToDB.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Service.PlayerModule.Repositories;
using Service.Shared;
using Service.SocialModule.Models;

namespace Service.SocialModule.Services;

public class FriendService(
    IPlayerRepository playerRepo,
    AppDbContext dbContext
)
{
    public class FriendException(int statusCode, string message) : ServiceException(statusCode, message);

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
    
    
    // Returns the new request's ID.
    public async Task<Guid> CreateFriendRequestAsync(
        Guid playerId, 
        Guid bodyReceiverId, 
        string? message,
        CancellationToken token)
    {
        message = NormalizeText(message, FriendLimits.RequestMessageMaxLength, "message");
        // Implementation for creating a friend request
        // This is a placeholder for the actual logic that would interact with the database or other services.
        if (playerId == bodyReceiverId)
            throw new FriendException(400, "Cannot send friend request to yourself.");

        
        await using var transaction = await dbContext.Database.BeginTransactionAsync(token);
        await LockPlayersAsync([playerId, bodyReceiverId], token);
        
        if (await playerRepo.FindActiveByIdWithReadLockAsync(bodyReceiverId, token) is null)
            throw new FriendException(404, "Target player is banned.");
        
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
        } catch (DbUpdateException ex) when (IsUniqueViolation(ex))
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
    
    public async Task<List<FriendRequest>> GetFriendRequestsAsync(
        Guid playerId, 
        FriendRequestFilter filter,
        FriendRequestDirection direction,
        CancellationToken token)
    {
        // Requester and receiver are loaded so the APIs can return both players' names.
        var query = dbContext.FriendRequests.AsNoTracking()
            .Include(fr => fr.Requester)
            .Include(fr => fr.Receiver)
            .AsQueryable();
        query = direction == FriendRequestDirection.Sent 
            ? query.Where(fr => fr.RequesterId == playerId) 
            : query.Where(fr => fr.ReceiverId == playerId);
        return filter switch
        {
            FriendRequestFilter.All => await query.ToListAsync(token),
            FriendRequestFilter.Accepted => await query
                .Where(fr => fr.AcceptedAt != null)
                .ToListAsync(token),
            FriendRequestFilter.Rejected => await query
                .Where(fr => fr.RejectedAt != null)
                .ToListAsync(token),
            FriendRequestFilter.Cancelled => await query
                .Where(fr => fr.CancelledAt != null)
                .ToListAsync(token),
            _ => await query
                .Where(fr => fr.AcceptedAt == null 
                             && fr.RejectedAt == null 
                             && fr.CancelledAt == null)
                .ToListAsync(token)
        };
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

    
    public async Task<List<Friend>> GetFriendsAsync(Guid playerId, CancellationToken token)
    {
        return await dbContext.Friends.AsNoTracking()
            .Include(f => f.Player)
            .Include(f => f.FriendPlayer)
            .Where(f => f.PlayerId == playerId || f.FriendId == playerId)
            .ToListAsync(token);
    }
    
    
    public async Task<List<Friend>> GetFriendsByPlayerIdAsync(
        Guid playerId, 
        Guid targetPlayerId,
        CancellationToken token)
    {
        var targetPlayer = await playerRepo.FindByIdAsync(targetPlayerId, token);
        if (targetPlayer == null)
            throw new FriendException(404, "Target player not found.");
        
        var isBlacklisted = await IsBlockedAsync(playerId, targetPlayerId, token);
        if (isBlacklisted)
            throw new FriendException(403, "Cannot retrieve friends. You are blocked by this player or you have blocked them.");
        return await dbContext.Friends.AsNoTracking()
            .Include(f => f.Player)
            .Include(f => f.FriendPlayer)
            .Where(f => f.PlayerId == targetPlayerId || f.FriendId == targetPlayerId)
            .ToListAsync(token);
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
    
    
    public async Task AddBlacklistEntryAsync(Guid playerId, Guid blockedPlayerId, CancellationToken token)
    {
        if (playerId == blockedPlayerId)
            throw new FriendException(400, "Cannot block yourself.");
        
        var target = await playerRepo.FindByIdAsync(blockedPlayerId, token);
        if (target == null)
            throw new FriendException(404, "Target player not found.");
        
        await using var transaction = await dbContext.Database.BeginTransactionAsync(token);
        
        await LockPlayersAsync([playerId, blockedPlayerId], token);
        try
        {
            var entry = new BlacklistEntry
            {
                PlayerId = playerId,
                BlockedPlayerId = blockedPlayerId,
                CreatedAt = DateTime.UtcNow
            };
            dbContext.BlacklistEntries.Add(entry);
            await dbContext.SaveChangesAsync(token);
        } catch (DbUpdateException ex) when (IsUniqueViolation(ex))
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
        
        await transaction.CommitAsync(token);
    }
    
    public async Task RemoveBlacklistEntryAsync(Guid playerId, Guid blockedPlayerId, CancellationToken token)
    {
        var res = await dbContext.BlacklistEntries
            .ToLinqToDB()
            .Where(b => b.PlayerId == playerId && b.BlockedPlayerId == blockedPlayerId)
            .DeleteWithOutputAsync(b => b)
            .FirstOrDefaultAsync(token);
        if (res == null)
            throw new FriendException(404, "Blacklist entry not found.");
    }
    
    public async Task<List<BlacklistEntry>> GetBlacklistAsync(Guid playerId, CancellationToken token)
    {
        return await dbContext.BlacklistEntries.AsNoTracking()
            .Include(b => b.BlockedPlayer)
            .Where(b => b.PlayerId == playerId)
            .ToListAsync(token);
    }
    
    private async Task LockPlayersAsync(List<Guid> playerIds, CancellationToken token)
    {
        playerIds.Sort();
        await DbLock.WithLockAsync(dbContext, $"friend_service_block_{playerIds[0]}_{playerIds[1]}", token);
    }
    
    // Sets the caller's private note about a friend (null or blank clears it). Each side of a friendship
    // has its own column, so neither player can read or overwrite the other's note.
    public async Task SetFriendNoteAsync(Guid playerId, Guid friendId, string? note, CancellationToken token)
    {
        note = NormalizeText(note, FriendLimits.NoteMaxLength, "note");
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
    }
}
using Microsoft.EntityFrameworkCore;
using Service.SocialModule.Services;

namespace Service.SocialModule.Policies;

public class DefaultFriendPolicy(DefaultFriendPolicyOptions options, AppDbContext dbContext): IFriendPolicy
{
    public int MaxSentActiveFriendRequests => options.MaxSentActiveFriendRequests;
    public int MaxFriends => options.MaxFriends;
    
    public async Task CheckSendFriendRequestAsync(Guid senderId, Guid receiverId, CancellationToken cancellationToken)
    {
        var sentActiveFriendRequestCount = await GetSentActiveFriendRequestCountAsync(senderId, cancellationToken);
        if (sentActiveFriendRequestCount >= MaxSentActiveFriendRequests)
            throw new FriendException(409, $"You have reached the maximum number of pending friend requests ({MaxSentActiveFriendRequests}).");
        var playerFriendCount = await GetPlayerFriendCountAsync(senderId, cancellationToken);
        if (playerFriendCount >= MaxFriends)
            throw new FriendException(409, $"You have reached the maximum number of friends ({MaxFriends}).");
    }

    public async Task CheckAcceptFriendRequestAsync(Guid senderId, Guid receiverId, CancellationToken cancellationToken)
    {
        var targetFriendCount = await GetPlayerFriendCountAsync(senderId, cancellationToken);
        if (targetFriendCount >= MaxFriends)
            throw new FriendException(409, $"The requester has reached the maximum number of friends ({MaxFriends}).");
        var selfFriendCount = await GetPlayerFriendCountAsync(receiverId, cancellationToken);
        if (selfFriendCount >= MaxFriends)
            throw new FriendException(409, $"You have reached the maximum number of friends ({MaxFriends}).");
    }
    
    
    private async Task<int> GetSentActiveFriendRequestCountAsync(Guid playerId, CancellationToken token)
    {
        return await dbContext.FriendRequests.AsNoTracking()
            .Where(fr => fr.RequesterId == playerId 
                         && fr.AcceptedAt == null 
                         && fr.RejectedAt == null 
                         && fr.CancelledAt == null)
            .CountAsync(token);
    }
    
    private async Task<int> GetPlayerFriendCountAsync(Guid playerId, CancellationToken token)
    {
        return await dbContext.Friends.AsNoTracking()
            .Where(f => f.PlayerId == playerId || f.FriendId == playerId)
            .CountAsync(token);
    }
}
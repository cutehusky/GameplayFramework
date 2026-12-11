namespace Service.SocialModule.Policies;

public interface IFriendPolicy
{
    public int MaxSentActiveFriendRequests { get; }
    public int MaxFriends { get; }
    
    public Task CheckSendFriendRequestAsync(Guid senderId, Guid receiverId, CancellationToken cancellationToken);
    
    public Task CheckAcceptFriendRequestAsync(Guid senderId, Guid receiverId, CancellationToken cancellationToken);
}
namespace Service.SocialModule.Policies;

public sealed class DefaultFriendPolicyOptions
{
    public const string SectionName = "Friends";

    public int MaxSentActiveFriendRequests { get; set; } = 10;
    public int MaxFriends { get; set; } = 100;

    public void Validate()
    {
        if (MaxSentActiveFriendRequests < 1 || MaxFriends < 1)
            throw new InvalidOperationException("Friends:MaxFriendRequests and Friends:MaxFriends must be at least 1.");
    }
}
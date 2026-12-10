namespace Service.SocialModule.Policies;

public sealed class DefaultGroupPolicyOptions
{
    public const string SectionName = "Groups";

    public int MaxMembersPerGroup { get; set; } = 50;
    // Counts every group the player belongs to, including ones they own.
    public int MaxGroupsPerPlayer { get; set; } = 5;

    public void Validate()
    {
        if (MaxMembersPerGroup < 1 || MaxGroupsPerPlayer < 1)
            throw new InvalidOperationException("Groups:MaxMembersPerGroup and Groups:MaxGroupsPerPlayer must be at least 1.");
    }
}
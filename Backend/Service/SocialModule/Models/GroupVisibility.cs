namespace Service.SocialModule.Models;

// Who can find and ask to join a group (Group.Visibility, exact case).
// Public: listed in search; anyone can send a join request.
// Private: left out of search and refuses join requests; players join only by invitation.
public static class GroupVisibility
{
    public const string Public = "Public";
    public const string Private = "Private";
    public const int MaxLength = 16;

    public static bool IsValid(string value) => value is Public or Private;
}

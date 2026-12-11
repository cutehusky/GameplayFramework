using Service.PlayerModule.Models;

namespace Service.PlayerModule.Policies;

// Names of PlayerLimits.NameMinLength-NameMaxLength characters without control characters,
// and avatars/backgrounds from the PlayerAppearance lists.
public sealed class DefaultUserProfilePolicy(DefaultPlayerAppearanceOptions appearance) : IUserProfilePolicy
{
    public string DefaultAvatar => appearance.DefaultAvatar;
    public string DefaultBackground => appearance.DefaultBackground;

    // Every player gets the same lists.
    public IReadOnlyList<string> GetAllAvatars(Guid playerId) => appearance.Avatars;
    public IReadOnlyList<string> GetAllBackgrounds(Guid playerId) => appearance.Backgrounds;

    public bool ValidatePlayerName(string name, out string? error)
    {
        if (name.Length is < PlayerModelLimits.NameMinLength or > PlayerModelLimits.NameMaxLength)
            error = $"The name must be {PlayerModelLimits.NameMinLength}-{PlayerModelLimits.NameMaxLength} characters.";
        else if (name.Any(char.IsControl))
            error = "The name cannot contain control characters.";
        else
            error = null;
        return error is null;
    }

    // Valid when it is in GetAllAvatars(playerId), so validation and the lists never disagree.
    public bool ValidateAvatar(Guid playerId, string avatarId, out string? error)
    {
        error = GetAllAvatars(playerId).Contains(avatarId) ? null : $"Unknown avatar '{avatarId}'.";
        return error is null;
    }

    public bool ValidateBackground(Guid playerId, string backgroundId, out string? error)
    {
        error = GetAllBackgrounds(playerId).Contains(backgroundId) ? null : $"Unknown profile background '{backgroundId}'.";
        return error is null;
    }
}

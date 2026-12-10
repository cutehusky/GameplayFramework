using Service.PlayerModule.Models;

namespace Service.PlayerModule.Policies;

// The avatars and profile backgrounds every player can pick, for DefaultUserProfilePolicy. Loaded from the
// "PlayerAppearance" section of appsettings.json. Clients ship the art for each id; the backend only stores
// and validates ids. Add new ids at the end, and don't remove one that players may already have.
public sealed class DefaultPlayerAppearanceOptions
{
    public const string SectionName = "PlayerAppearance";

    // Given to new players; must be in the lists.
    public string DefaultAvatar { get; set; } = string.Empty;
    public string DefaultBackground { get; set; } = string.Empty;

    // Start empty: the configuration binder adds to a list that already has items instead of replacing them.
    public List<string> Avatars { get; set; } = [];
    public List<string> Backgrounds { get; set; } = [];

    public void Validate()
    {
        ValidateList(nameof(Avatars), Avatars, DefaultAvatar, nameof(DefaultAvatar), PlayerModelLimits.AvatarIdMaxLength);
        ValidateList(nameof(Backgrounds), Backgrounds, DefaultBackground, nameof(DefaultBackground),
            PlayerModelLimits.BackgroundIdMaxLength);
    }

    private static void ValidateList(string name, List<string> ids, string defaultId, string defaultName, int maxLength)
    {
        if (ids.Count == 0)
            throw new InvalidOperationException($"{SectionName}:{name} must list at least one id.");
        if (ids.Any(id => string.IsNullOrWhiteSpace(id) || id.Length > maxLength))
            throw new InvalidOperationException(
                $"{SectionName}:{name} ids must be non-empty and at most {maxLength} characters.");
        if (ids.Distinct(StringComparer.Ordinal).Count() != ids.Count)
            throw new InvalidOperationException($"{SectionName}:{name} has duplicate ids.");
        if (!ids.Contains(defaultId))
            throw new InvalidOperationException($"{SectionName}:{defaultName} must be one of {SectionName}:{name}.");
    }
}

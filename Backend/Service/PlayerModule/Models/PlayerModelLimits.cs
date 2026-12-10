namespace Service.PlayerModule.Models;

public static class PlayerModelLimits
{
    public const int AuthIdMaxLength = 64;
    public const int AvatarIdMaxLength = 32;
    public const int BackgroundIdMaxLength = 32;
    public const int NameMinLength = 3;
    // What a player may type (IUserProfilePolicy). Generated names ("Player-" + 32 hex digits) are longer.
    public const int NameMaxLength = 32;
    // Column size: fits generated names and gives custom IUserProfilePolicy rules room.
    public const int NameColumnMaxLength = 64;
    // Player search: shortest name query and most results returned.
    public const int SearchMinLength = 2;
    public const int SearchPageSize = 20;
}
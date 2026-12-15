namespace Service.PlayerModule.Policies;

// Decides which profile values a player may set (PATCH /players/me/profile). Register your own implementation
// before GameplayHostSetup runs to change the rules; DefaultUserProfilePolicy is used otherwise.
// Each method returns false with a player-facing reason in error when the value is rejected.
public interface IUserProfilePolicy
{
    // Given to new players (and the client's fallback art).
    string DefaultAvatar { get; }
    string DefaultBackground { get; }

    // The avatar / profile background ids playerId may pick from (GET /players/appearance).
    // Clients ship the art for each id; the backend only stores and validates the id.
    IReadOnlyList<string> GetAllAvatars(Guid playerId);
    IReadOnlyList<string> GetAllBackgrounds(Guid playerId);

    // name is already trimmed.
    bool ValidatePlayerName(string name, out string? error);
    // Whether playerId may pick this avatar / profile background.
    bool ValidateAvatar(Guid playerId, string avatarId, out string? error);
    bool ValidateBackground(Guid playerId, string backgroundId, out string? error);
}

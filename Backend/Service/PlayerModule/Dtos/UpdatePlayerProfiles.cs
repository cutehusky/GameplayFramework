namespace Service.PlayerModule.Dtos;

public sealed record UpdatePlayerProfiles(
    string? Name,
    string? AvatarId,
    string? BackgroundId);

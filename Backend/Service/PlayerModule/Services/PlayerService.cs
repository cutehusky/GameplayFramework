using LinqToDB;
using LinqToDB.EntityFrameworkCore;
using Service.PlayerModule.Models;
using Service.PlayerModule.Policies;
using Service.PlayerModule.Repositories;

namespace Service.PlayerModule.Services;

// Player operations shared by every module and API.
public sealed class PlayerService(IPlayerRepository players, AppDbContext db, IUserProfilePolicy profilePolicy)
{
    // Maps a JWT subject (GoTrue user id) to Player.Id, the gameplay ID used by tickets, rosters and
    // connection tokens. Throws 409 until the profile has been initialized (POST /players/initial).
    public async Task<Guid> GetRequiredActivePlayerIdAsync(string authId, CancellationToken cancellationToken)
    {
        var player = await players.FindByAuthIdAsync(authId, cancellationToken);
        if (player == null)
            throw new ServiceException(404, $"Player with auth ID {authId} not found.");
        if (player.Status != PlayerStatus.Active)
            throw new ServiceException(403, "Player is banned.");
        return player.Id;
    }
    
    public async Task<Player> InitializePlayerAsync(string authId, string? displayName, CancellationToken cancellationToken)
    {
        var player = await players.InitializeAsync(authId, displayName, cancellationToken);
        if (player.Status != PlayerStatus.Active)
            throw new ServiceException(403, "Player is banned.");
        return player;
    }
    
    public async Task<Player> GetRequiredPlayerAsync(string authId, CancellationToken cancellationToken)
    {
        var player = await players.FindByAuthIdAsync(authId, cancellationToken);
        return player ?? throw new ServiceException(404, $"Player with auth ID {authId} not found.");
    }
    
    public async Task<Player> GetRequiredPlayerAsync(Guid playerId, CancellationToken cancellationToken)
    {
        var player = await players.FindByIdAsync(playerId, cancellationToken);
        return player ?? throw new ServiceException(404, $"Player {playerId} not found.");
    }
    
    // Changes the player's own name, avatar and/or profile background; null leaves a field unchanged.
    // IUserProfilePolicy decides which values are allowed. Returns the updated profile.
    public async Task<Player> UpdateProfileAsync(string authId, string? name, string? avatarId, string? backgroundId,
        CancellationToken cancellationToken)
    {
        var player = await GetRequiredPlayerAsync(authId, cancellationToken);
        if (player.Status != PlayerStatus.Active)
            throw new ServiceException(403, "Player is banned.");

        if (name is not null)
        {
            name = name.Trim();
            if (!profilePolicy.IsNameValid(name, out var nameError))
                throw new ServiceException(400, nameError ?? "This name is not allowed.");
            // The column sizes stay a hard cap, whatever the policy allows.
            if (name.Length > PlayerModelLimits.NameColumnMaxLength)
                throw new ServiceException(400, "This name is too long.");
        }
        if (avatarId is not null && (!profilePolicy.ValidateAvatar(player.Id, avatarId, out var avatarError)
                || avatarId.Length > PlayerModelLimits.AvatarIdMaxLength))
            throw new ServiceException(400, avatarError ?? "This avatar is not allowed.");
        if (backgroundId is not null && (!profilePolicy.ValidateBackground(player.Id, backgroundId, out var backgroundError)
                || backgroundId.Length > PlayerModelLimits.BackgroundIdMaxLength))
            throw new ServiceException(400, backgroundError ?? "This profile background is not allowed.");

        if (name is null && avatarId is null && backgroundId is null)
            return player;

        var update = db.Players.ToLinqToDB().Where(p => p.Id == player.Id).AsUpdatable();
        if (name is not null)
            update = update.Set(p => p.Name, name);
        if (avatarId is not null)
            update = update.Set(p => p.AvatarId, avatarId);
        if (backgroundId is not null)
            update = update.Set(p => p.BackgroundId, backgroundId);
        await update.UpdateAsync(cancellationToken);

        await players.InvalidateCacheAsync(player.Id, player.AuthId, cancellationToken);
        return await GetRequiredPlayerAsync(player.Id, cancellationToken);
    }
}

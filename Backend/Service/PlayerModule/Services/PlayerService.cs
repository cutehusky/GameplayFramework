using Service.PlayerModule.Models;
using Service.PlayerModule.Repositories;

namespace Service.PlayerModule.Services;

// Player operations shared by every module and API.
public sealed class PlayerService(IPlayerRepository players)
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
}

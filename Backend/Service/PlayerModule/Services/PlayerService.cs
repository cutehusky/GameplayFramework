using Service.PlayerModule.Repositories;

namespace Service.PlayerModule.Services;

// Player operations shared by every module and API.
public sealed class PlayerService(IPlayerRepository players)
{
    // Maps a JWT subject (GoTrue user id) to Player.Id, the gameplay ID used by tickets, rosters and
    // connection tokens. Throws 409 until the profile has been initialized (POST /players/initial).
    public async Task<Guid> GetRequiredPlayerIdAsync(string authId, CancellationToken cancellationToken)
    {
        var player = await players.FindByAuthIdAsync(authId, cancellationToken);
        return player?.Id ?? throw new ServiceException(409, "Initialize the player profile first.");
    }
}

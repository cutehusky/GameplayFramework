using Service.PlayerModule.Models;

namespace Service.PlayerModule.Repositories;

public interface IPlayerRepository
{
    Task<Player> InitializeAsync(
        string authId, 
        string? name, 
        CancellationToken cancellationToken = default
    );
    // Looks up the gameplay profile for a JWT subject (GoTrue user id). Cached in Redis.
    Task<Player?> FindByAuthIdAsync(string authId, CancellationToken cancellationToken = default);
    Task<Player?> FindByIdAsync(Guid playerId, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<Guid, Player>> FindByIdsAsync(IEnumerable<Guid> playerIds,
        CancellationToken cancellationToken = default);
    // Removes the cached profile under both its player-id and auth-id keys. Never throws on Redis errors.
    Task InvalidateCacheAsync(Guid playerId, string authId, CancellationToken cancellationToken = default);
    
    Task<Player?> FindActiveByIdWithReadLockAsync(Guid playerId, CancellationToken cancellationToken = default);
}

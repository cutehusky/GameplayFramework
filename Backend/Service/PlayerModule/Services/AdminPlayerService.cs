using LinqToDB;
using LinqToDB.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Service.PlayerModule.Models;
using Service.PlayerModule.Repositories;
using Service.Shared;

namespace Service.PlayerModule.Services;

// Player operations shared by every module and API.
public sealed class AdminPlayerService(
    IPlayerRepository players,
    AppDbContext db,
    ILogger<AdminPlayerService> logger)
{
    public async Task BanPlayerAsync(Guid playerId, CancellationToken cancellationToken)
    {
        var res = await db.Players
            .ToLinqToDB()
            .Where(p => p.Id == playerId)
            .Where(p => p.Status != PlayerStatus.Banned)
            .Set(p => p.Status, PlayerStatus.Banned)
            .UpdateWithOutputAsync(
                (o, n) => new { n.Id, n.AuthId, n.Status })
            .SingleOrDefaultAsync(cancellationToken);

        if (res == null)
            throw new ServiceException(404, $"Player {playerId} not found or already banned.");

        await InvalidateAsync(res.Id, res.AuthId);
    }

    public async Task UnbanPlayerAsync(Guid playerId, CancellationToken cancellationToken)
    {
        var res = await db.Players
            .ToLinqToDB()
            .Where(p => p.Id == playerId)
            .Where(p => p.Status != PlayerStatus.Active)
            .Set(p => p.Status, PlayerStatus.Active)
            .UpdateWithOutputAsync(
                (o, n) => new { n.Id, n.AuthId, n.Status })
            .SingleOrDefaultAsync(cancellationToken);

        if (res == null)
            throw new ServiceException(404, $"Player {playerId} not found or not banned.");

        await InvalidateAsync(res.Id, res.AuthId);
    }

    // Runs after the status change has committed, so it ignores the request's cancellation:
    // a client disconnect must not leave the old status cached.
    private Task InvalidateAsync(Guid playerId, string authId) =>
        DualCacheInvalidate.InvalidateCacheWithDelayAsync(
            ct => players.InvalidateCacheAsync(playerId, authId, ct),
            TimeSpan.FromSeconds(1 + Random.Shared.NextDouble() * 2),
            logger,
            CancellationToken.None);
}

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Service.PlayerModule.Models;
using StackExchange.Redis;

namespace Service.PlayerModule.Repositories;

public sealed class PlayerRepository(
    AppDbContext db,
    IConnectionMultiplexer redis,
    TimeoutOptions timeouts,
    ILogger<PlayerRepository> logger) : IPlayerRepository
{
    private TimeSpan ProfileTtl => timeouts.PlayerProfileCacheTtl;
    
    public async Task<Player> InitializeAsync(string authId, string? name, CancellationToken cancellationToken = default)
    {
        var existing = await FindByAuthIdAsync(authId, cancellationToken);
        if (existing is not null)
            return existing;
        var playerId = Guid.CreateVersion7();
        var initialName = string.IsNullOrWhiteSpace(name) ? $"Player-{playerId:N}" : name;

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Players" ("Id", "Name", "AuthId") VALUES ({playerId}, {initialName}, {authId})
            ON CONFLICT ("AuthId") DO NOTHING
            """, cancellationToken);
        return await FindByAuthIdAsync(authId, cancellationToken)
            ?? throw new InvalidOperationException("The player profile could not be initialized.");
    }

    public async Task<Player?> FindByAuthIdAsync(string authId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var authKey = $"player:auth:{authId}:profile";

        try
        {
            var cached = await redis.GetDatabase().StringGetAsync(authKey).WaitAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!cached.IsNull)
            {
                var profile = JsonSerializer.Deserialize<CachedProfile>((string)cached!);
                if (profile is null || profile.Name is null || profile.AuthId != authId)
                    throw new JsonException("Cached player profile is invalid.");

                return new Player
                {
                    Id = profile.Id,
                    Name = profile.Name,
                    AuthId = profile.AuthId,
                    GroupId = profile.GroupId
                };
            }
        }
        catch (Exception exception) when (exception is RedisException or JsonException)
        {
            logger.LogWarning(exception, "Could not read cached profile for player {authId}; using database.", authId);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var player = await db.Players.AsNoTracking()
            .Where(player => player.AuthId == authId)
            .Select(player => new Player
            {
                Id = player.Id, 
                AuthId = player.AuthId,
                Name = player.Name,
                GroupId = player.GroupId
            })
            .SingleOrDefaultAsync(cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();
        if (player is null)
            return null;

        var payload = JsonSerializer.Serialize(new CachedProfile
        {
            Id = player.Id, Name = player.Name, AuthId = player.AuthId, GroupId = player.GroupId
        });
        try
        {
            await redis.GetDatabase().StringSetAsync(authKey, payload, ProfileTtl).WaitAsync(cancellationToken);
            
            var playerKey = $"player:{player.Id:D}:profile";
            await redis.GetDatabase().StringSetAsync(playerKey, payload, ProfileTtl).WaitAsync(cancellationToken);
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not cache profile for player {PlayerId}.", player.Id);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return player;
    }

    public async Task<Player?> FindByIdAsync(Guid playerId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var key = $"player:{playerId:D}:profile";

        try
        {
            var cached = await redis.GetDatabase().StringGetAsync(key).WaitAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!cached.IsNull)
            {
                var profile = JsonSerializer.Deserialize<CachedProfile>((string)cached!);
                if (profile is null || profile.Id != playerId || profile.Name is null)
                    throw new JsonException("Cached player profile is invalid.");

                return new Player
                {
                    Id = profile.Id, 
                    AuthId = profile.AuthId,
                    Name = profile.Name,
                    GroupId = profile.GroupId
                };
            }
        }
        catch (Exception exception) when (exception is RedisException or JsonException)
        {
            logger.LogWarning(exception, "Could not read cached profile for player {PlayerId}; using database.", playerId);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var player = await db.Players.AsNoTracking()
            .Where(player => player.Id == playerId)
            .Select(player => new Player { Id = player.Id, Name = player.Name, GroupId = player.GroupId, AuthId = player.AuthId })
            .SingleOrDefaultAsync(cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();
        if (player is null)
            return null;

        var payload = JsonSerializer.Serialize(new CachedProfile { Id = player.Id, Name = player.Name, GroupId = player.GroupId, AuthId = player.AuthId });
        try
        {
            await redis.GetDatabase().StringSetAsync(key, payload, ProfileTtl).WaitAsync(cancellationToken);
            
            var authKey = $"player:auth:{player.AuthId}:profile";
            await redis.GetDatabase().StringSetAsync(authKey, payload, ProfileTtl).WaitAsync(cancellationToken);
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not cache profile for player {PlayerId}.", playerId);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return player;
    }

    public async Task InvalidateAsync(Guid playerId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var existing = await redis.GetDatabase().StringGetAsync($"player:{playerId:D}:profile").WaitAsync(cancellationToken);
        if (!existing.IsNull)
        {
            var profile = JsonSerializer.Deserialize<CachedProfile>((string)existing!);
            if (profile is not null)
            {
                var authKey = $"player:auth:{profile.AuthId}:profile";
                await redis.GetDatabase().KeyDeleteAsync(authKey).WaitAsync(cancellationToken);
            }
        }
        await redis.GetDatabase().KeyDeleteAsync($"player:{playerId:D}:profile").WaitAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
    }

    private sealed class CachedProfile
    {
        public required Guid Id { get; init; }
        public required string Name { get; init; }
        public required string AuthId { get; init; }
        public Guid ? GroupId { get; init; }
    }
}

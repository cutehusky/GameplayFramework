using System.Linq.Expressions;
using System.Text.Json;
using LinqToDB;
using LinqToDB.DataProvider.PostgreSQL;
using LinqToDB.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Service.PlayerModule.Models;
using Service.PlayerModule.Policies;
using StackExchange.Redis;

namespace Service.PlayerModule.Repositories;

public sealed class PlayerRepository(
    AppDbContext db,
    IConnectionMultiplexer redis,
    TimeoutOptions timeouts,
    IUserProfilePolicy profilePolicy,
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
        var avatarId = profilePolicy.DefaultAvatar;
        var backgroundId = profilePolicy.DefaultBackground;

        // A null update setter makes this INSERT ... ON CONFLICT ("AuthId") DO NOTHING,
        // so a concurrent first sign-in for the same account keeps the row that won.
        await db.Players.ToLinqToDBTable().InsertOrUpdateAsync(
            () => new Player
            {
                Id = playerId,
                Name = initialName,
                AuthId = authId,
                AvatarId = avatarId,
                BackgroundId = backgroundId,
                Status = PlayerStatus.Active
            },
            null,
            AuthIdKey(authId),
            cancellationToken);
        return await FindByAuthIdAsync(authId, cancellationToken)
            ?? throw new InvalidOperationException("The player profile could not be initialized.");
    }

    public async Task<Player?> FindByAuthIdAsync(string authId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var cached = await FindCachedByAuthIdAsync(redis.GetDatabase(), authId, cancellationToken);
        if (cached is not null)
            return cached;
        
        cancellationToken.ThrowIfCancellationRequested();
        var player = await db.Players.AsNoTracking()
            .SingleOrDefaultAsync(player => player.AuthId == authId, cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();
        if (player is null)
            return null;

        await WriteCachePlayerAsync(redis.GetDatabase(), player, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return player;
    }

    public async Task<Player?> FindByIdAsync(Guid playerId, CancellationToken cancellationToken = default)
    {
        var players = await FindByIdsAsync([playerId], cancellationToken);
        return players.GetValueOrDefault(playerId);
    }

    public async Task<IReadOnlyDictionary<Guid, Player>> FindByIdsAsync(IEnumerable<Guid> playerIds,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var ids = playerIds.Distinct().ToArray();
        var players = new Dictionary<Guid, Player>(ids.Length);
        var cache = redis.GetDatabase();
        // Pipeline individual reads so player keys can be spread across Redis Cluster slots.
        var cached = await Task.WhenAll(ids.Select(id => ReadCachedPlayerByIdAsync(cache, id, cancellationToken)));
        foreach (var player in cached.OfType<Player>())
            players.Add(player.Id, player);

        var missing = ids.Where(id => !players.ContainsKey(id)).ToArray();
        if (missing.Length == 0)
            return players;
        
        cancellationToken.ThrowIfCancellationRequested();
        var loaded = await db.Players.AsNoTracking().Where(p => missing.Contains(p.Id))
            .ToListAsync(cancellationToken);
        foreach (var player in loaded)
            players.Add(player.Id, player);
        
        await Task.WhenAll(loaded.Select(player => WriteCachePlayerAsync(cache, player, cancellationToken)));
        return players;
    }
    
    private async Task<Player?> FindCachedByAuthIdAsync(IDatabase cache, string authId, CancellationToken cancellationToken)
    {
        var authKey = $"player:auth:{authId}:profile";
        try
        {
            var cached = await redis.GetDatabase().StringGetAsync(authKey).WaitAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (cached.IsNull)
                return null;
            var cachedPlayer = JsonSerializer.Deserialize<CachedPlayer>((string)cached!);
            if (cachedPlayer is null || cachedPlayer.Name is null || cachedPlayer.AuthId != authId)
                // should never happen, but if it does, fall back to the database and refresh the cache.
                throw new JsonException("Cached player profile is invalid.");
            return cachedPlayer.ToPlayer();
        }
        catch (Exception exception) when (exception is RedisException or JsonException)
        {
            logger.LogWarning(exception, "Could not read cached profile for player auth id {authId}; using database.", authId);
            return null;
        }
    }

    private async Task<Player?> ReadCachedPlayerByIdAsync(IDatabase cache, Guid playerId, CancellationToken token)
    {
        var playerKey = $"player:{playerId:D}:profile";
        try
        {
            var cached = await cache.StringGetAsync(playerKey).WaitAsync(token);
            if (cached.IsNull)
                return null;
            var cachedPlayer = JsonSerializer.Deserialize<CachedPlayer>(cached.ToString());
            if (cachedPlayer is null || cachedPlayer.Id != playerId || cachedPlayer.Name is null)
                // should never happen, but if it does, fall back to the database and refresh the cache.
                throw new JsonException("Cached player profile is invalid.");
            return cachedPlayer.ToPlayer();
        }
        catch (Exception exception) when (exception is RedisException or JsonException)
        {
            logger.LogWarning(exception, "Could not read cached profile for player id {PlayerId}; using database.", playerId);
            return null;
        }
    }

    private async Task WriteCachePlayerAsync(IDatabase cache, Player player, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var payload = JsonSerializer.Serialize(CachedPlayer.From(player));
        try
        {
            await Task.WhenAll(cache.StringSetAsync($"player:{player.Id:D}:profile", payload, ProfileTtl),
                cache.StringSetAsync($"player:auth:{player.AuthId}:profile", payload, ProfileTtl)).WaitAsync(token);
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not cache profile for player {PlayerId}.", player.Id);
        }
    }

    // Deletes both cache keys directly, so it works even when the cached entry is missing,
    // expired on one key only, or written in an older format. Redis errors are logged, not thrown:
    // callers run this after the database change has committed.
    public async Task InvalidateCacheAsync(Guid playerId, string authId, CancellationToken cancellationToken = default)
    {
        try
        {
            var cache = redis.GetDatabase();
            await Task.WhenAll(cache.KeyDeleteAsync($"player:{playerId:D}:profile"),
                cache.KeyDeleteAsync($"player:auth:{authId}:profile")).WaitAsync(cancellationToken);
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not invalidate cached profile for player {PlayerId}.", playerId);
        }
    }

    public Task<Player?> FindActiveByIdWithReadLockAsync(Guid playerId, CancellationToken cancellationToken = default)
    {
        // linq2db's SingleOrDefaultAsync: EF's would throw on a linq2db query (no IAsyncQueryProvider).
        return LinqToDB.Async.AsyncExtensions.SingleOrDefaultAsync(db.Players
            .ToLinqToDB()
            .Where(player => player.Id == playerId && player.Status == PlayerStatus.Active)
            .Select(player => new Player
            {
                Id = player.Id, 
                Name = player.Name,  
                AuthId = player.AuthId,
                AvatarId = player.AvatarId,
                BackgroundId = player.BackgroundId,
                Status = player.Status,
                CanReceiveFriendRequests = player.CanReceiveFriendRequests,
                CanReceiveMessagesFromNonFriends = player.CanReceiveMessagesFromNonFriends,
                CanJoinToIndividualGroupChatRooms = player.CanJoinToIndividualGroupChatRooms,
                CanReceiveGroupInvites = player.CanReceiveGroupInvites,
                CanOtherPlayersSeeFriends = player.CanOtherPlayersSeeFriends
            })
            .SubQueryHint(PostgreSQLHints.ForShare), cancellationToken);
    }
    
    // Key selector "() => new Player { AuthId = authId }" for InsertOrUpdateAsync. Built by hand because
    // C# rejects an object initializer that leaves Player's other required members unset.
    // The value is read from a closure object so linq2db sends it as a query parameter.
    private static Expression<Func<Player>> AuthIdKey(string authId)
    {
        var holder = new AuthIdHolder(authId);
        return Expression.Lambda<Func<Player>>(
            Expression.MemberInit(
                Expression.New(typeof(Player)),
                Expression.Bind(
                    typeof(Player).GetProperty(nameof(Player.AuthId))!,
                    Expression.Property(Expression.Constant(holder), nameof(AuthIdHolder.AuthId)))));
    }

    private sealed record AuthIdHolder(string AuthId);

    private sealed class CachedPlayer
    {
        public required Guid Id { get; init; }
        public required string Name { get; init; }
        public required string AuthId { get; init; }
        // Required so entries cached before this field existed fail to deserialize and fall back to the database.
        public required PlayerStatus Status { get; init; }
        // Required for the same reason: entries cached before avatars existed are re-read from the database.
        public required string AvatarId { get; init; }
        public required string BackgroundId { get; init; }
        // Profiles cached before settings were included are reloaded from the database.
        public required bool CanReceiveFriendRequests { get; init; }
        public required bool CanReceiveMessagesFromNonFriends { get; init; }
        public required bool CanJoinToIndividualGroupChatRooms { get; init; }
        public required bool CanReceiveGroupInvites { get; init; }
        public required bool CanOtherPlayersSeeFriends { get; init; }

        public static CachedPlayer From(Player player) => new()
        {
            Id = player.Id, Name = player.Name, AuthId = player.AuthId, Status = player.Status,
            AvatarId = player.AvatarId, BackgroundId = player.BackgroundId,
            CanReceiveFriendRequests = player.CanReceiveFriendRequests,
            CanReceiveMessagesFromNonFriends = player.CanReceiveMessagesFromNonFriends,
            CanJoinToIndividualGroupChatRooms = player.CanJoinToIndividualGroupChatRooms,
            CanReceiveGroupInvites = player.CanReceiveGroupInvites,
            CanOtherPlayersSeeFriends = player.CanOtherPlayersSeeFriends
        };

        public Player ToPlayer() => new()
        {
            Id = Id, Name = Name, AuthId = AuthId, Status = Status,
            AvatarId = AvatarId, BackgroundId = BackgroundId,
            CanReceiveFriendRequests = CanReceiveFriendRequests,
            CanReceiveMessagesFromNonFriends = CanReceiveMessagesFromNonFriends,
            CanJoinToIndividualGroupChatRooms = CanJoinToIndividualGroupChatRooms,
            CanReceiveGroupInvites = CanReceiveGroupInvites,
            CanOtherPlayersSeeFriends = CanOtherPlayersSeeFriends
        };
    }
}

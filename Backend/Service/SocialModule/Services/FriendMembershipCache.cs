using System.Text.Json;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Service.SocialModule.Services;

public sealed class FriendMembershipCache(IDatabase redis, ILogger<FriendMembershipCache> logger)
{
    internal readonly record struct Lookup(RedisKey Key, HashSet<Guid>? Ids, string? Reservation);
    internal enum FillResult { Stored, ReservationLost, Unavailable }

    private const int TtlSeconds = 60;
    private const int ReservationSeconds = 5;

    // A pending token occupies the same key as the snapshot. DEL cancels an in-flight fill too.
    private const string Read = """
        -- KEYS: [1] player's friend or blacklist ID snapshot
        -- ARGV: [1] unique pending token, [2] reservation TTL (s)
        local value = redis.call('GET', KEYS[1])
        if value then return value end
        redis.call('SET', KEYS[1], ARGV[1], 'EX', ARGV[2])
        return ARGV[1]
        """;

    private const string Fill = """
        -- KEYS: [1] player's friend or blacklist ID snapshot
        -- ARGV: [1] expected pending token, [2] JSON array of player IDs, [3] snapshot TTL (s)
        if redis.call('GET', KEYS[1]) ~= ARGV[1] then return 0 end
        redis.call('SET', KEYS[1], ARGV[2], 'EX', ARGV[3])
        return 1
        """;

    private static RedisKey FriendKey(Guid playerId) => $"friend_service:player:{playerId:D}:friend";
    private static RedisKey BlacklistKey(Guid playerId) => $"friend_service:player:{playerId:D}:blacklist";

    internal Task<Lookup> ReadAsync(Guid playerId, CancellationToken token) =>
        ReadIdsAsync(FriendKey(playerId), token);

    internal Task<Lookup> ReadBlacklistAsync(Guid playerId, CancellationToken token) =>
        ReadIdsAsync(BlacklistKey(playerId), token);

    private async Task<Lookup> ReadIdsAsync(RedisKey key, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var pending = $"pending:{Guid.NewGuid():N}";
        try
        {
            var result = await redis.ScriptEvaluateAsync(Read, [key], [pending, ReservationSeconds]).WaitAsync(token);
            var value = result.ToString();
            if (value.StartsWith("pending:", StringComparison.Ordinal))
                return new(key, null, value == pending ? pending : null);

            var snapshot = JsonSerializer.Deserialize<HashSet<Guid>>(value)
                ?? throw new JsonException("Invalid player ID snapshot.");
            return new(key, snapshot, null);
        }
        catch (Exception ex) when (ex is RedisException or JsonException)
        {
            logger.LogWarning(ex, "Could not read player IDs from {Key}", key);
            return new(key, null, null);
        }
    }

    internal async Task<FillResult> TryFillAsync(Lookup lookup, HashSet<Guid> ids, CancellationToken token)
    {
        try
        {
            var filled = await redis.ScriptEvaluateAsync(Fill, [lookup.Key],
                [lookup.Reservation, JsonSerializer.Serialize(ids), TtlSeconds]).WaitAsync(token);
            return (long)filled == 1 ? FillResult.Stored : FillResult.ReservationLost;
        }
        catch (RedisException ex)
        {
            logger.LogWarning(ex, "Could not cache player IDs in {Key}", lookup.Key);
            return FillResult.Unavailable;
        }
    }

    internal Task InvalidateAsync(Guid playerId, Guid friendId) =>
        InvalidatePairAsync(FriendKey(playerId), FriendKey(friendId));

    internal Task InvalidateBlacklistAsync(Guid playerId, Guid otherId) =>
        InvalidatePairAsync(BlacklistKey(playerId), BlacklistKey(otherId));

    // Run after commit, independent of request cancellation. Pipeline single-key deletes across cluster slots.
    private async Task InvalidatePairAsync(RedisKey first, RedisKey second)
    {
        try
        {
            await Task.WhenAll(redis.KeyDeleteAsync(first), redis.KeyDeleteAsync(second));
        }
        catch (RedisException ex)
        {
            logger.LogWarning(ex, "Could not invalidate {FirstKey} and {SecondKey} after commit", first, second);
        }
    }
}

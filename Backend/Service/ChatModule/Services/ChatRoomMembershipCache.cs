using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Service.ChatModule.Services;

public sealed class ChatRoomMembershipCache(IDatabase redis, ILogger<ChatRoomMembershipCache> logger)
{
    private const string Member = "member";
    private const string NonMember = "non_member";
    private const int MemberTtlSeconds = 60;
    private const int NonMemberTtlSeconds = 5;
    private static readonly TimeSpan PendingTtl = TimeSpan.FromSeconds(5);

    private const string ConfirmMembership = """
        if redis.call('GET', KEYS[1]) == ARGV[1] then
            redis.call('SET', KEYS[1], ARGV[2], 'EX', ARGV[3])
        end
        return 0
        """;

    private const string ClearDenial = """
        local value = redis.call('GET', KEYS[1])
        if value and value ~= ARGV[1] then return redis.call('DEL', KEYS[1]) end
        return 0
        """;

    // Missing keys, pending lookups, and Redis failures all require a database check.
    internal async Task<bool?> IsMemberAsync(Guid roomId, Guid playerId, CancellationToken token)
    {
        try
        {
            var value = await redis.StringGetAsync(Key(roomId, playerId), CommandFlags.DemandMaster).WaitAsync(token);
            if (value == Member)
                return true;
            return value == NonMember ? false : null;
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not read chat membership for room {RoomId}", roomId);
            return null;
        }
    }

    // Reserve the key before reading PostgreSQL so membership changes can invalidate in-flight fills.
    internal async Task<string?> ReserveAsync(Guid roomId, Guid playerId, CancellationToken token)
    {
        var pending = Guid.NewGuid().ToString("N");
        try
        {
            return await redis.StringSetAsync(Key(roomId, playerId), pending, PendingTtl, when: When.NotExists)
                .WaitAsync(token) ? pending : null;
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not reserve chat membership for room {RoomId}", roomId);
            return null;
        }
    }

    internal async Task RememberAsync(Guid roomId, Guid playerId, string reservation, bool isMember, CancellationToken token)
    {
        try
        {
            await redis.ScriptEvaluateAsync(ConfirmMembership, [Key(roomId, playerId)],
                [reservation, isMember ? Member : NonMember, isMember ? MemberTtlSeconds : NonMemberTtlSeconds])
                .WaitAsync(token);
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not cache chat membership for room {RoomId}", roomId);
        }
    }

    // Run after joining commits. Preserve any grant a post-commit reader already filled.
    internal async Task InvalidateDenialAsync(Guid roomId, Guid playerId)
    {
        try
        {
            await redis.ScriptEvaluateAsync(ClearDenial, [Key(roomId, playerId)], [Member]);
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not clear the cached chat denial for room {RoomId}", roomId);
        }
    }

    internal async Task InvalidateAsync(Guid roomId, IReadOnlyCollection<Guid> playerIds, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            await Task.WhenAll(playerIds.Select(playerId => redis.KeyDeleteAsync(Key(roomId, playerId))))
                .WaitAsync(token);
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not revoke cached membership for room {RoomId}", roomId);
            throw new ServiceException(503, "Chat access could not be revoked. Try again.");
        }
    }

    private static RedisKey Key(Guid roomId, Guid playerId) => $"chat_service:room:{roomId:D}:member:{playerId:D}";
}

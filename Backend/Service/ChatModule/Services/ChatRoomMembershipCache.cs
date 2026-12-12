using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Service.ChatModule.Services;

public sealed class ChatRoomMembershipCache(IDatabase redis, ILogger<ChatRoomMembershipCache> logger)
{
    private const string Member = "member";
    private const int MemberTtlSeconds = 60;
    private static readonly TimeSpan PendingTtl = TimeSpan.FromSeconds(5);

    private const string ConfirmMembership = """
        if redis.call('GET', KEYS[1]) == ARGV[1] then
            redis.call('SET', KEYS[1], ARGV[2], 'EX', ARGV[3])
        end
        return 0
        """;

    // Null signals a Redis failure, so the caller can use the database alone.
    internal async Task<bool?> IsMemberAsync(Guid roomId, Guid playerId, CancellationToken token)
    {
        try
        {
            return await redis.StringGetAsync(Key(roomId, playerId), CommandFlags.DemandMaster).WaitAsync(token) == Member;
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not read chat membership for room {RoomId}", roomId);
            return null;
        }
    }

    // Called while the database holds the membership row against deletion. The token stops a delayed
    // confirmation from restoring a key after a concurrent revocation removed it.
    internal async Task RememberAsync(Guid roomId, Guid playerId, CancellationToken token)
    {
        var key = Key(roomId, playerId);
        var pending = Guid.NewGuid().ToString("N");
        try
        {
            if (await redis.StringSetAsync(key, pending, PendingTtl, when: When.NotExists).WaitAsync(token))
            {
                await redis.ScriptEvaluateAsync(ConfirmMembership, [key], [pending, Member, MemberTtlSeconds])
                    .WaitAsync(token);
            }
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not cache chat membership for room {RoomId}", roomId);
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

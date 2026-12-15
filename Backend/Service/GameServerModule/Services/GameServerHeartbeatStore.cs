using Microsoft.Extensions.Logging;
using Service.GameServerModule.Models;
using StackExchange.Redis;

namespace Service.GameServerModule.Services;

public sealed class GameServerHeartbeatStore(
    IDatabase redis,
    TimeoutOptions timeouts,
    ILogger<GameServerHeartbeatStore> logger)
{
    private const string RecordHeartbeatScript = """
        -- KEYS: [1] server credential, [2] last heartbeat timestamp
        -- ARGV: [1] expected credential (match ID and callback key hash), [2] heartbeat TTL (s)
        if redis.call('GET', KEYS[1]) ~= ARGV[1] then return 0 end
        local time = redis.call('TIME')
        local now = tonumber(time[1]) * 1000 + math.floor(tonumber(time[2]) / 1000)
        redis.call('SET', KEYS[2], now, 'EX', tonumber(ARGV[2]))
        return 1
        """;

    public Task RegisterAsync(GameServer server, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (server.MatchId is not { } matchId || string.IsNullOrEmpty(server.CallbackKeyHash))
            throw new InvalidOperationException("A game server needs an assigned match and callback verifier.");

        return redis.StringSetAsync(CredentialKey(server.ServerId), Credential(matchId, server.CallbackKeyHash),
            timeouts.ServerMaxLifetime).WaitAsync(cancellationToken);
    }

    public async Task<bool> RecordAsync(Guid matchId, Guid serverId, string callbackKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var credential = Credential(matchId, GameServerManager.HashServerKey(callbackKey));
        return (int)await redis.ScriptEvaluateAsync(RecordHeartbeatScript,
                [CredentialKey(serverId), HeartbeatKey(serverId)], [credential, timeouts.HeartbeatTtlSeconds])
            .WaitAsync(cancellationToken) == 1;
    }

    // True when the server is registered (credential present) but its heartbeat key has expired (HeartbeatTtl).
    // A missing credential (e.g. Redis was flushed) is treated as unknown, not lost.
    public async Task<bool> IsHeartbeatLostAsync(Guid serverId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var credential = redis.KeyExistsAsync(CredentialKey(serverId));
        var heartbeat = redis.KeyExistsAsync(HeartbeatKey(serverId));
        return await credential.WaitAsync(cancellationToken) && !await heartbeat.WaitAsync(cancellationToken);
    }

    public async Task RemoveAsync(Guid serverId, CancellationToken cancellationToken)
    {
        try
        {
            await redis.KeyDeleteAsync([CredentialKey(serverId), HeartbeatKey(serverId)])
                .WaitAsync(cancellationToken);
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not remove heartbeat keys for server {ServerId}", serverId);
        }
    }

    private static string Credential(Guid matchId, string hash) => $"{matchId:D}:{hash}";
    private static RedisKey CredentialKey(Guid serverId) => $"game_server:{{{serverId:D}}}:credential";
    private static RedisKey HeartbeatKey(Guid serverId) => $"game_server:{{{serverId:D}}}:heartbeat";
}

using Microsoft.Extensions.Logging;
using Service.GameServerModule.Models;
using StackExchange.Redis;

namespace Service.GameServerModule.Services;

public sealed class GameServerHeartbeatStore(IDatabase redis, ILogger<GameServerHeartbeatStore> logger)
{
    private static readonly TimeSpan CredentialLifetime = TimeSpan.FromHours(3);
    private const string RecordHeartbeatScript = """
        if redis.call('GET', KEYS[1]) ~= ARGV[1] then return 0 end
        local time = redis.call('TIME')
        local now = tonumber(time[1]) * 1000 + math.floor(tonumber(time[2]) / 1000)
        redis.call('SET', KEYS[2], now, 'EX', 30)
        return 1
        """;

    public Task RegisterAsync(GameServer server, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (server.MatchId is not { } matchId || string.IsNullOrEmpty(server.CallbackKeyHash))
            throw new InvalidOperationException("A game server needs an assigned match and callback verifier.");

        return redis.StringSetAsync(CredentialKey(server.ServerId), Credential(matchId, server.CallbackKeyHash),
            CredentialLifetime).WaitAsync(cancellationToken);
    }

    public async Task<bool> RecordAsync(Guid matchId, Guid serverId, string callbackKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var credential = Credential(matchId, GameServerManager.HashServerKey(callbackKey));
        return (int)await redis.ScriptEvaluateAsync(RecordHeartbeatScript,
                [CredentialKey(serverId), HeartbeatKey(serverId)], [credential])
            .WaitAsync(cancellationToken) == 1;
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

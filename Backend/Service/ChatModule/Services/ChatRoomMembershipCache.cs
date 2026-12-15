using System.Text.Json;
using Microsoft.Extensions.Logging;
using Service.ChatModule.Types;
using StackExchange.Redis;

namespace Service.ChatModule.Services;

public sealed class ChatRoomMembershipCache(IDatabase redis, ILogger<ChatRoomMembershipCache> logger)
{
    private const string Loaded = "__loaded__";
    private const int MemberTtlSeconds = 60;
    private const int PendingTtlSeconds = 5;

    // A loaded set is authoritative even when it contains only the marker.
    private const string Lookup = """
        -- KEYS: [1] player room set, [2] player load reservation
        -- ARGV: [1] loaded marker, [2] room ID, [3] reservation token, [4] reservation TTL (s)
        if redis.call('SISMEMBER', KEYS[1], ARGV[1]) == 1 then
            return redis.call('SISMEMBER', KEYS[1], ARGV[2])
        end
        if redis.call('SET', KEYS[2], ARGV[3], 'NX', 'EX', ARGV[4]) then
            return 2
        end
        return -1
        """;

    private const string ReadRooms = """
        -- KEYS: [1] player room set, [2] player load reservation
        -- ARGV: [1] loaded marker, [2] reservation token, [3] reservation TTL (s)
        if redis.call('SISMEMBER', KEYS[1], ARGV[1]) == 1 then
            return redis.call('SMEMBERS', KEYS[1])
        end
        if redis.call('SET', KEYS[2], ARGV[2], 'NX', 'EX', ARGV[3]) then
            return {ARGV[2]}
        end
        return {}
        """;

    // Publish the marker last. An expired or cancelled reservation must never restore a stale grant.
    private const string Fill = """
        -- KEYS: [1] player room set, [2] player load reservation
        -- ARGV: [1] reservation token, [2] loaded marker, [3] room set TTL (s), [4..] joined room IDs (may be empty)
        if redis.call('GET', KEYS[2]) ~= ARGV[1] then return 0 end
        redis.call('DEL', KEYS[1])
        for i = 4, #ARGV do
            redis.call('SADD', KEYS[1], ARGV[i])
        end
        redis.call('SADD', KEYS[1], ARGV[2])
        redis.call('EXPIRE', KEYS[1], ARGV[3])
        redis.call('DEL', KEYS[2])
        return 1
        """;

    private const string Grant = """
        -- KEYS: [1] player room set, [2] player load reservation
        -- ARGV: [1] loaded marker, [2] room ID, [3] player change channel, [4] change JSON
        redis.call('DEL', KEYS[2])
        if redis.call('SISMEMBER', KEYS[1], ARGV[1]) == 1 then
            redis.call('SADD', KEYS[1], ARGV[2])
        end
        return redis.call('PUBLISH', ARGV[3], ARGV[4])
        """;

    // Each pair contains a player's room set and full-load reservation.
    private const string RevokeBatch = """
        -- KEYS: [2i-1] room set and [2i] load reservation for player i, starting at i = 1
        -- ARGV: [1] room ID, [2] change JSON, [3..] player change channels in key-pair order
        local removed = 0
        local failure
        for i = 1, #KEYS, 2 do
            redis.call('DEL', KEYS[i + 1])
            local result = redis.pcall('SREM', KEYS[i], ARGV[1])
            redis.call('PUBLISH', ARGV[3 + (i - 1) / 2], ARGV[2])
            if type(result) == 'table' then
                failure = result
            else
                removed = removed + result
            end
        end
        return failure or removed
        """;

    internal async Task<(bool? IsMember, string? Reservation)> LookupAsync(Guid roomId, Guid playerId,
        CancellationToken token)
    {
        var pending = Guid.NewGuid().ToString("N");
        try
        {
            var result = await redis.ScriptEvaluateAsync(Lookup, Keys(playerId),
                [Loaded, roomId.ToString("D"), pending, PendingTtlSeconds], CommandFlags.DemandMaster).WaitAsync(token);
            return (long)result switch
            {
                1 => (true, null),
                0 => (false, null),
                2 => (null, pending),
                _ => (null, null)
            };
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not read chat membership for player {PlayerId}", playerId);
            return (null, null);
        }
    }

    internal async Task<(HashSet<Guid>? Rooms, string? Reservation)> ReadRoomsAsync(Guid playerId, CancellationToken token)
    {
        var pending = Guid.NewGuid().ToString("N");
        try
        {
            var result = await redis.ScriptEvaluateAsync(ReadRooms, Keys(playerId),
                [Loaded, pending, PendingTtlSeconds], CommandFlags.DemandMaster).WaitAsync(token);
            var values = (RedisValue[])result!;
            if (values.Length == 0) return (null, null);
            if (values.Length == 1 && values[0] == pending) return (null, pending);
            var rooms = new HashSet<Guid>();
            foreach (var value in values)
                if (value != Loaded)
                    rooms.Add(Guid.Parse(value.ToString()));
            return (rooms, null);
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not load chat rooms for player {PlayerId}", playerId);
            return (null, null);
        }
    }

    internal async Task<bool> RememberAsync(Guid playerId, string reservation, IReadOnlyList<Guid> roomIds,
        CancellationToken token)
    {
        var args = new RedisValue[roomIds.Count + 3];
        args[0] = reservation;
        args[1] = Loaded;
        args[2] = MemberTtlSeconds;
        for (var i = 0; i < roomIds.Count; i++)
            args[i + 3] = roomIds[i].ToString("D");

        try
        {
            var result = await redis.ScriptEvaluateAsync(Fill, Keys(playerId), args).WaitAsync(token);
            return (long)result == 1;
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not cache chat rooms for player {PlayerId}", playerId);
            return false;
        }
    }

    internal static string ChangeChannel(Guid playerId) => $"player:{playerId:D}:member_change";

    internal async Task AddRoomAsync(Guid roomId, Guid playerId, Guid? groupId = null)
    {
        try
        {
            var change = new ChatMembershipChange(roomId, true, groupId);
            await redis.ScriptEvaluateAsync(Grant, Keys(playerId),
                [Loaded, roomId.ToString("D"), ChangeChannel(playerId), JsonSerializer.Serialize(change, JsonSerializerOptions.Web)]);
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not update cached membership for room {RoomId}", roomId);
        }
    }

    internal async Task RemoveAccessAsync(Guid roomId, IReadOnlyCollection<Guid> playerIds, Guid groupId,
        ChatMessageSnapshot? deletion, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (playerIds.Count == 0)
            return;

        var change = JsonSerializer.Serialize(new ChatMembershipChange(roomId, false, groupId, deletion), JsonSerializerOptions.Web);
        Task RevokeAsync(IEnumerable<Guid> players)
        {
            var keys = players.SelectMany(Keys).ToArray();
            RedisValue[] args = [roomId.ToString("D"), change, .. players.Select(id => (RedisValue)ChangeChannel(id))];
            return redis.ScriptEvaluateAsync(RevokeBatch, keys, args);
        }

        try
        {
            // Redis Cluster requires all keys in a script to share a hash slot.
            if (playerIds.Count > 1 && redis.Multiplexer.GetServers().Any(s => s.ServerType == ServerType.Cluster))
            {
                var slots = playerIds.GroupBy(id => redis.Multiplexer.GetHashSlot(RoomsKey(id)));
                await Task.WhenAll(slots.Select(RevokeAsync)).WaitAsync(token);
            }
            else
            {
                await RevokeAsync(playerIds).WaitAsync(token);
            }
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not revoke cached membership for room {RoomId}", roomId);
            throw new ServiceException(503, "Membership changed, but cached chat access could not be revoked.");
        }
    }

    private static string RoomsKey(Guid playerId) => $"chat_service:player:{playerId:D}:room";

    private static RedisKey[] Keys(Guid playerId)
    {
        var rooms = RoomsKey(playerId);
        // Hash the full set key so the reservation shares its Redis Cluster slot.
        return [rooms, $"{{{rooms}}}:pending"];
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Service.ChatModule.Services;

public sealed class ChatRoomCounterCache(AppDbContext db, IDatabase redis, ILogger<ChatRoomCounterCache> logger)
{
    internal sealed record Counters(long LastSeqId, long LastMessageMutationSeqId, long LastReactionMutationSeqId);

    internal static RedisKey Key(Guid roomId) => $"{ChatRecentMessageCache.RoomTag(roomId)}:counters";

    // The last key is the room hash in all publication scripts. Compare decimal strings to
    // preserve bigint precision. Never extend the expiry on writes: a missed publication
    // must eventually be repaired from PostgreSQL, even if other counters keep advancing.
    internal const string Advance = """
        -- KEYS: [#KEYS] room counters (hash)
        -- ARGV: none directly. The caller passes the field name and decimal value to advanceCounter.
        local function advanceCounter(field, value)
            local key = KEYS[#KEYS]
            local old = redis.pcall('HGET', key, field)
            if type(old) == 'table' and old.err then
                if not string.find(old.err, 'WRONGTYPE', 1, true) then return end
                redis.call('DEL', key)
                old = false
            end
            if not old or not string.match(old, '^%d+$') or #old > 19
                or (#old == #value and old < value) or #old < #value then
                redis.pcall('HSET', key, field, value)
            end
            if redis.call('TTL', key) == -1 then redis.call('EXPIRE', key, 60) end
        end
        """ + "\n";

    private static readonly RedisValue[] Fields = ["lastMessageSeqId", "lastMessageMutationSeqId", "lastReactionMutationSeqId"];

    // A publication may race a cold read. Merge the snapshot with any newer committed values.
    private const string Fill = Advance + """
        -- KEYS: [1] room counters (hash)
        -- ARGV: [1..3] field names for message sequence, message mutation and reaction mutation
        --       [4..6] corresponding sequence values in the same order
        for i = 1, 3 do advanceCounter(ARGV[i], ARGV[i+3]) end
        return redis.call('HMGET', KEYS[1], ARGV[1], ARGV[2], ARGV[3])
        """;

    internal async Task<Counters> GetAsync(Guid roomId, CancellationToken token) =>
        (await GetManyAsync([roomId], token)).GetValueOrDefault(roomId)
        ?? throw new ChatException(404, "Chat room not found.");

    // Pipeline Redis reads, then load all misses in one query on the scoped DbContext.
    internal async Task<Dictionary<Guid, Counters>> GetManyAsync(Guid[] roomIds, CancellationToken token)
    {
        var values = await Task.WhenAll(roomIds.Select(id => ReadAsync(id, token)));
        var counters = new Dictionary<Guid, Counters>();
        var missing = new List<Guid>();
        for (var i = 0; i < roomIds.Length; i++)
        {
            if (values[i] is { } hit) counters[roomIds[i]] = hit;
            else missing.Add(roomIds[i]);
        }
        if (missing.Count == 0)
            return counters;

        var rows = await db.ChatRooms.Where(room => missing.Contains(room.Id))
            .Select(room => new
            {
                room.Id,
                Snapshot = new Counters(room.LastMessageSeqId, room.LastMessageMutationSeqId, room.LastReactionMutationSeqId)
            }).ToListAsync(token);
        var filled = await Task.WhenAll(rows.Select(row => FillAsync(row.Id, row.Snapshot, token)));
        for (var i = 0; i < rows.Count; i++)
            counters[rows[i].Id] = filled[i];
        return counters;
    }

    private async Task<Counters?> ReadAsync(Guid roomId, CancellationToken token)
    {
        var key = Key(roomId);
        try
        {
            var values = await redis.HashGetAsync(key, Fields, CommandFlags.DemandMaster).WaitAsync(token);
            return Read(values);
        }
        catch (RedisException ex)
        {
            logger.LogWarning(ex, "Could not read counters for room {RoomId}", roomId);
            return null;
        }
    }

    private async Task<Counters> FillAsync(Guid roomId, Counters snapshot, CancellationToken token)
    {
        try
        {
            var result = await redis.ScriptEvaluateAsync(Fill, [Key(roomId)],
                [.. Fields, snapshot.LastSeqId, snapshot.LastMessageMutationSeqId, snapshot.LastReactionMutationSeqId])
                .WaitAsync(token);
            return Read((RedisValue[])result!) ?? snapshot;
        }
        catch (RedisException ex)
        {
            logger.LogWarning(ex, "Could not cache counters for room {RoomId}", roomId);
            return snapshot;
        }
    }

    private static Counters? Read(RedisValue[] values) =>
        !values[0].IsNull && !values[1].IsNull && !values[2].IsNull &&
        values[0].TryParse(out long messages) && messages >= 0 &&
        values[1].TryParse(out long edits) && edits >= 0 &&
        values[2].TryParse(out long reactions) && reactions >= 0
            ? new Counters(messages, edits, reactions) : null;
}

using System.Text.Json;
using Microsoft.Extensions.Logging;
using Service.ChatModule.Models;
using Service.ChatModule.Types;
using StackExchange.Redis;

namespace Service.ChatModule.Services;

public sealed class ChatRecentMessageCache(IDatabase redis, ILogger<ChatRecentMessageCache> logger, int limit)
{
    private const string Pending = "pending";
    private const int RecentTtlSeconds = 600;
    private static readonly TimeSpan PendingTtl = TimeSpan.FromMinutes(1);
    private static readonly JsonSerializerOptions CacheJson = new(JsonSerializerDefaults.Web);
    private readonly int _limit = limit > 0 ? limit : throw new ArgumentOutOfRangeException(nameof(limit));

    private const string PublishSnapshot = """
        local function publishSnapshot(kind, payload, score)
            local message = cjson.decode(payload)
            if message.deletedAt and message.deletedAt ~= cjson.null then kind = 'deleted' end
            local event = '{"kind":' .. cjson.encode(kind) .. ',"message":' .. payload
                .. ',"lastSeqId":' .. score .. '}'
            return redis.call('PUBLISH', KEYS[3], event)
        end
        """ + "\n";

    private const string AddMessageScript = PublishSnapshot + """
        local function addToCache()
            local pending = redis.call('GET', KEYS[2])
            local score = ARGV[1]
            local cached = redis.call('ZRANGEBYSCORE', KEYS[1], score, score, 'LIMIT', 0, 1)[1]
            local payload = cached or ARGV[2]
            if not pending and ARGV[7] ~= 'system' then return payload end

            if not cached and pending and pending ~= ARGV[3] then
                local update = cjson.decode(pending)
                if update.id then
                    payload = pending
                else
                    -- A send in progress across a rollout may still have an older patch-only marker.
                    local message = cjson.decode(payload)
                    message.content = update.content
                    message.editedAt = update.editedAt
                    message.deletedAt = update.deletedAt
                    payload = cjson.encode(message)
                end
            end
            if not cached then redis.call('ZADD', KEYS[1], score, payload) end

            local excess = redis.call('ZCARD', KEYS[1]) - tonumber(ARGV[4])
            if excess > 0 then redis.call('ZREMRANGEBYRANK', KEYS[1], 0, excess - 1) end
            redis.call('EXPIRE', KEYS[1], ARGV[5])
            redis.call('DEL', KEYS[2])
            return payload
        end
        redis.call('SET', KEYS[4], ARGV[8], 'EX', ARGV[5])
        local ok, payload = pcall(addToCache)
        if ARGV[6] ~= '' then redis.call('PUBLISH', KEYS[3], ARGV[6]) end
        local delivered = publishSnapshot('new', ok and payload or ARGV[2], ARGV[1])
        if not ok then return redis.error_reply(payload) end
        return delivered
        """;

    private const string UpdateMessageScript = PublishSnapshot + """
        local function updateCache()
            local score = ARGV[1]
            local cached = redis.call('ZRANGEBYSCORE', KEYS[1], score, score, 'LIMIT', 0, 1)[1]
            local existing = cached or redis.call('GET', KEYS[2])
            if not existing then return true end

            local message = existing == ARGV[3] and {} or cjson.decode(existing)
            local patch = cjson.decode(ARGV[2])
            -- A repair can cache this exact database change before its live event is published.
            if message.deletedAt and message.deletedAt ~= cjson.null then return message.deletedAt == patch.deletedAt end
            if (not patch.deletedAt or patch.deletedAt == cjson.null) and message.editedAt and message.editedAt ~= cjson.null
                and message.editedAt > patch.editedAt then return false end

            if cached then
                local updated = ARGV[2]
                if updated ~= cached then
                    redis.call('ZADD', KEYS[1], score, updated)
                    redis.call('ZREM', KEYS[1], cached)
                end
            else
                -- Hold a change to an in-flight send without adding it to the sorted set.
                redis.call('SET', KEYS[2], ARGV[2], 'KEEPTTL')
            end
            return true
        end
        -- An edit or delete can race a repair even when its message is currently absent.
        redis.call('SET', KEYS[4], ARGV[4], 'EX', ARGV[5])
        local ok, updated = pcall(updateCache)
        if ok and not updated then return 0 end
        local delivered = publishSnapshot('edited', ARGV[2], ARGV[1])
        if not ok then return redis.error_reply(updated) end
        return delivered
        """;

    private const string ReadRecentScript = """
        local entries = redis.call('ZREVRANGE', KEYS[1], 0, tonumber(ARGV[1]) - 1)
        return {redis.call('GET', KEYS[2]) or '', entries}
        """;

    // A bounded DB page can replace its sequence range while retaining older cached rows.
    private const string RepairRecentScript = """
        if (redis.call('GET', KEYS[2]) or '') ~= ARGV[1] then return 0 end

        if ARGV[4] == 'complete' then
            redis.call('DEL', KEYS[1])
        elseif #ARGV >= 7 then
            redis.call('ZREMRANGEBYSCORE', KEYS[1], ARGV[#ARGV - 1], '+inf')
        end
        for i = 6, #ARGV, 2 do
            redis.call('ZADD', KEYS[1], ARGV[i], ARGV[i + 1])
        end

        local excess = redis.call('ZCARD', KEYS[1]) - tonumber(ARGV[5])
        if excess > 0 then redis.call('ZREMRANGEBYRANK', KEYS[1], 0, excess - 1) end
        redis.call('EXPIRE', KEYS[1], ARGV[3])
        redis.call('SET', KEYS[2], ARGV[2], 'EX', ARGV[3])
        return 1
        """;

    internal async Task PrepareSendAsync(Guid roomId, Guid messageId, CancellationToken token)
    {
        try
        {
            await redis.StringSetAsync(PendingKey(RecentKey(roomId), messageId), Pending, PendingTtl)
                .WaitAsync(token);
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not prepare the recent-message cache for room {RoomId}", roomId);
        }
    }

    internal Task AddAsync(Guid roomId, Message message) => AddAsync(roomId, message, null);

    internal Task AddAsync(Guid roomId, Message message, ChatRoomSignal? membershipEvent) => RunAsync(roomId, message.Id, AddMessageScript,
        [message.SeqId, SerializeMessage(roomId, message), Pending, _limit, RecentTtlSeconds,
            membershipEvent is null ? string.Empty : JsonSerializer.Serialize(membershipEvent, CacheJson),
            message.Type == MessageType.System ? "system" : "user", NewRevision()]);

    internal Task UpdateAsync(Guid roomId, Message message) => RunAsync(roomId, message.Id, UpdateMessageScript,
        [message.SeqId, SerializeMessage(roomId, message), Pending, NewRevision(), RecentTtlSeconds]);

    internal async Task<int> GetLatestSequenceAsync(Guid roomId, CancellationToken token)
    {
        var latest = await redis.SortedSetRangeByRankWithScoresAsync(RecentKey(roomId), 0, 0, Order.Descending)
            .WaitAsync(token);
        return latest.Length == 0 ? 0 : (int)latest[0].Score;
    }

    internal static ChatRoomSignal? DecodeEvent(RedisValue payload) =>
        JsonSerializer.Deserialize<ChatRoomSignal>(payload.ToString(), CacheJson);

    internal sealed record Snapshot(string Revision, List<Message> Messages);

    internal async Task<Snapshot?> GetRecentAsync(Guid roomId, int count, CancellationToken token)
    {
        var recent = RecentKey(roomId);
        string? revision = null;
        try
        {
            var result = await redis.ScriptEvaluateAsync(ReadRecentScript, [recent, RevisionKey(recent)], [count])
                .WaitAsync(token);
            var snapshot = (RedisResult[])result!;
            revision = snapshot[0].ToString();
            var entries = (RedisResult[])snapshot[1]!;
            var messages = new List<Message>(entries.Length);
            foreach (var entry in entries)
            {
                var message = JsonSerializer.Deserialize<ChatMessageSnapshot>(entry.ToString(), CacheJson);
                if (message is null || message.RoomId != roomId || message.SeqId <= 0 ||
                    (message.DeletedAt is null && message.Content is null))
                    return new Snapshot(revision, []);
                messages.Add(message.ToMessage());
            }
            return new Snapshot(revision, messages);
        }
        catch (Exception exception) when (exception is RedisException or JsonException or FormatException)
        {
            logger.LogWarning(exception, "Could not read the recent-message cache for room {RoomId}", roomId);
            return revision is null ? null : new Snapshot(revision, []);
        }
    }

    internal async Task RepairAsync(Guid roomId, Snapshot observed, IReadOnlyList<Message> messages,
        bool complete, CancellationToken token)
    {
        var recent = RecentKey(roomId);
        var arguments = new List<RedisValue>
        {
            observed.Revision, NewRevision(), RecentTtlSeconds, complete ? "complete" : "prefix", _limit,
        };
        foreach (var message in messages.Take(_limit))
        {
            arguments.Add(message.SeqId);
            arguments.Add(SerializeMessage(roomId, message));
        }

        try
        {
            await redis.ScriptEvaluateAsync(RepairRecentScript, [recent, RevisionKey(recent)], arguments.ToArray())
                .WaitAsync(token);
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not repair the recent-message cache for room {RoomId}", roomId);
        }
    }

    private static string SerializeMessage(Guid roomId, Message message) =>
        JsonSerializer.Serialize(ChatMessageSnapshot.From(roomId, message), CacheJson);

    private async Task RunAsync(Guid roomId, Guid messageId, string script, RedisValue[] arguments)
    {
        var recent = RecentKey(roomId);
        try
        {
            await redis.ScriptEvaluateAsync(script,
                [recent, PendingKey(recent, messageId), EventChannel(roomId), RevisionKey(recent)], arguments);
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not update the recent-message cache for room {RoomId}", roomId);
        }
    }

    private static string RecentKey(Guid roomId) => $"chat_service:room:{roomId:D}:recent_msg";

    private static string NewRevision() => Guid.NewGuid().ToString("N");

    private static RedisKey RevisionKey(string recent) => $"{{{recent}}}:revision";

    internal static string EventChannel(Guid roomId) => $"{{{RecentKey(roomId)}}}:events";

    // Hash the pending key with the full sorted-set key so both are in the same Redis Cluster slot.
    private static RedisKey PendingKey(string recent, Guid messageId) => $"{{{recent}}}:pending:{messageId:D}";
}

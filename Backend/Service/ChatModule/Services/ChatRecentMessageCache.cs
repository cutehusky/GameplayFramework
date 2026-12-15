using System.Text.Json;
using Microsoft.Extensions.Logging;
using Service.ChatModule.Models;
using Service.ChatModule.Types;
using StackExchange.Redis;

namespace Service.ChatModule.Services;

public sealed class ChatRecentMessageCache(IDatabase redis, ILogger<ChatRecentMessageCache> logger, int limit)
{
    private const int TtlSeconds = 600;
    private static readonly JsonSerializerOptions CacheJson = new(JsonSerializerDefaults.Web);
    private readonly int _limit = limit > 0 ? limit : throw new ArgumentOutOfRangeException(nameof(limit));

    // JSON numbers decoded by Lua lose precision above 2^53. Compare the original
    // decimal digits so two consecutive bigint mutation sequences stay distinct.
    private const string CompareMutation = """
        -- KEYS: none
        -- ARGV: none directly. The caller passes cached JSON and the incoming mutation sequence to newer.
        local function newer(current, incoming)
            local old = string.match(current, '"mutationSeqId":(%d+)')
            return old and (#old > #incoming or (#old == #incoming and old > incoming))
        end
        """ + "\n";

    // Keys: recent IDs, message payload, event channel, counters.
    private const string Publish = ChatRoomCounterCache.Advance + CompareMutation + """
        -- KEYS: [1] recent message IDs, [2] message payload, [3] room event channel, [4] room counters
        -- ARGV: [1] sequence, [2] message ID, [3] message JSON, [4] event kind (new, edited or deleted)
        --       [5] recent message limit, [6] TTL (s), [7] mutation sequence
        local score, id, payload, kind = ARGV[1], ARGV[2], ARGV[3], ARGV[4]
        local isNew = kind == 'new'
        if isNew then
            advanceCounter('lastMessageSeqId', score)
        else
            advanceCounter('lastMessageMutationSeqId', ARGV[7])
        end

        local function write()
            local current = redis.call('GET', KEYS[2])
            if current then
                local ok, old = pcall(cjson.decode, current)
                local incoming = cjson.decode(payload)
                if ok and type(old) == 'table' and old.id == id and old.roomId == incoming.roomId then
                    local deleted = old.deletedAt and old.deletedAt ~= cjson.null
                    local edited = old.editedAt and old.editedAt ~= cjson.null
                    if isNew then
                        if deleted or edited or newer(current, ARGV[7]) then payload = current end
                        if deleted then kind = 'deleted' end
                    elseif newer(current, ARGV[7]) or (deleted and old.deletedAt ~= incoming.deletedAt) then
                        return false
                    elseif kind == 'edited' and edited and old.editedAt > incoming.editedAt then
                        return false
                    end
                end
            end
            redis.call('SET', KEYS[2], payload, 'EX', ARGV[6])
            if isNew then
                redis.call('ZADD', KEYS[1], score, id)
                local excess = redis.call('ZCARD', KEYS[1]) - tonumber(ARGV[5])
                if excess > 0 then redis.call('ZREMRANGEBYRANK', KEYS[1], 0, excess - 1) end
                redis.call('EXPIRE', KEYS[1], ARGV[6])
            end
            return true
        end

        local ok, changed = pcall(write)
        if ok and not changed then return 0 end
        local event = '{"kind":' .. cjson.encode(kind) .. ',"message":' .. payload
            .. ',"lastSeqId":' .. score .. '}'
        local delivered = redis.call('PUBLISH', KEYS[3], event)
        if not ok then return redis.error_reply(changed) end
        return delivered
        """;

    private const string ReadRecent = """
        -- KEYS: [1] recent message IDs (sorted set), [2] room counters (hash)
        -- ARGV: [1] maximum message count, [2] payload key prefix to append each message ID to
        local head = redis.call('HGET', KEYS[2], 'lastMessageSeqId') or false
        local ids = redis.call('ZREVRANGE', KEYS[1], 0, tonumber(ARGV[1]) - 1)
        if #ids == 0 then return {head, ids, {}} end
        local keys = {}
        for i, id in ipairs(ids) do keys[i] = ARGV[2] .. id end
        return {head, ids, redis.call('MGET', unpack(keys))}
        """;

    // Edits and soft deletions leave the sequence ordering unchanged.
    private const string RepairIndex = """
        -- KEYS: [1] recent message IDs (sorted set), [2] room counters (hash)
        -- ARGV: [1] expected last message sequence, [2] TTL (s), [3] index limit, [4] mode (complete or prefix)
        --       [5..] repeated (sequence, message ID) pairs, newest first
        if redis.call('HGET', KEYS[2], 'lastMessageSeqId') ~= ARGV[1] then return 0 end
        local head = redis.call('ZREVRANGE', KEYS[1], 0, 0, 'WITHSCORES')
        if head[2] and tonumber(head[2]) > tonumber(ARGV[5] or '0') then return 0 end
        if ARGV[4] == 'complete' then
            redis.call('DEL', KEYS[1])
        elseif #ARGV > 4 then
            redis.call('ZREMRANGEBYSCORE', KEYS[1], ARGV[#ARGV - 1], '+inf')
        end
        for i = 5, #ARGV, 2 do
            redis.call('ZADD', KEYS[1], ARGV[i], ARGV[i+1])
        end
        local excess = redis.call('ZCARD', KEYS[1]) - tonumber(ARGV[3])
        if excess > 0 then redis.call('ZREMRANGEBYRANK', KEYS[1], 0, excess - 1) end
        redis.call('EXPIRE', KEYS[1], ARGV[2])
        return 1
        """;

    // Compare and replace each payload independently, including messages outside the ZSET.
    private const string RepairPayloads = CompareMutation + """
        -- KEYS: [i] payload key for message i, starting at i = 1
        -- ARGV: [1] TTL (s), [2i] mutation sequence and [2i+1] message JSON for KEYS[i]
        for i, key in ipairs(KEYS) do
            local current = redis.call('GET', key)
            local version, payload = ARGV[2*i], ARGV[2*i+1]
            if current ~= payload and (not current or not newer(current, version)) then
                redis.call('SET', key, payload, 'EX', ARGV[1])
            end
        end
        """;

    internal Task AddAsync(Guid roomId, Message message) =>
        PublishAsync(roomId, message, "new");

    internal Task UpdateAsync(Guid roomId, Message message) =>
        PublishAsync(roomId, message, message.DeletedAt == null ? "edited" : "deleted");

    private async Task PublishAsync(Guid roomId, Message message, string kind)
    {
        try
        {
            await redis.ScriptEvaluateAsync(Publish,
                [RecentIds(roomId), Payload(roomId, message.Id), EventChannel(roomId), ChatRoomCounterCache.Key(roomId)],
                [message.SeqId, message.Id.ToString("D"), SerializeMessage(roomId, message), kind, _limit,
                    TtlSeconds, message.MutationSeqId]);
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not update the message cache for room {RoomId}", roomId);
        }
    }

    internal static ChatRoomSignal? DecodeEvent(RedisValue payload) =>
        JsonSerializer.Deserialize<ChatRoomSignal>(payload.ToString(), CacheJson);

    internal sealed record Snapshot(long? LastMessageSeqId, Guid[] Ids, List<Message> Messages);

    internal async Task<Snapshot?> GetRecentAsync(Guid roomId, int count, CancellationToken token)
    {
        try
        {
            var result = await redis.ScriptEvaluateAsync(ReadRecent, [RecentIds(roomId), ChatRoomCounterCache.Key(roomId)],
                    [count, PayloadPrefix(roomId)])
                .WaitAsync(token);
            var snapshot = (RedisResult[])result!;
            long? head = long.TryParse(snapshot[0].ToString(), out var seq) ? seq : null;
            var entries = (RedisResult[])snapshot[1]!;
            var values = (RedisValue[])snapshot[2]!;
            var ids = new Guid[entries.Length];
            for (var i = 0; i < entries.Length; i++)
                if (!Guid.TryParse(entries[i].ToString(), out ids[i]))
                    return new Snapshot(head, [], []);

            var messages = new List<Message>(ids.Length);
            for (var i = 0; i < ids.Length; i++)
            {
                // Preserve the index even when a missing payload makes the page unusable.
                if (ReadMessage(roomId, ids[i], values[i]) is not { } message)
                    return new Snapshot(head, ids, []);
                messages.Add(message);
            }
            return new Snapshot(head, ids, messages);
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not read recent messages for room {RoomId}", roomId);
            return null;
        }
    }

    internal async Task<List<Message>?> GetManyAsync(Guid roomId, Guid[] ids, CancellationToken token)
    {
        var keys = ids.Select(id => Payload(roomId, id)).ToArray();
        try
        {
            var values = await redis.StringGetAsync(keys, CommandFlags.DemandMaster).WaitAsync(token);
            var messages = new List<Message>(ids.Length);
            for (var i = 0; i < ids.Length; i++)
                if (ReadMessage(roomId, ids[i], values[i]) is { } message)
                    messages.Add(message);
            return messages;
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not read messages for room {RoomId}", roomId);
            return null;
        }
    }

    private Message? ReadMessage(Guid roomId, Guid id, RedisValue value)
    {
        if (value.IsNull)
            return null;
        try
        {
            var item = JsonSerializer.Deserialize<ChatMessageSnapshot>(value.ToString(), CacheJson);
            if (item == null || item.Id != id || item.RoomId != roomId || item.SeqId <= 0 ||
                (item.DeletedAt == null) != (item.Content != null))
                return null;
            return item.ToMessage();
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            logger.LogWarning(ex, "Invalid cached message {MessageId}", id);
            return null;
        }
    }

    internal async Task RepairIndexAsync(Guid roomId, Snapshot observed, IReadOnlyList<Message> messages,
        bool complete, CancellationToken token)
    {
        if (observed.LastMessageSeqId is not { } head ||
            observed.Ids.SequenceEqual(messages.Take(_limit).Select(m => m.Id)))
            return;

        var args = new List<RedisValue> { head, TtlSeconds, _limit, complete ? "complete" : "prefix" };
        foreach (var message in messages.Take(_limit))
        {
            args.Add(message.SeqId);
            args.Add(message.Id.ToString("D"));
        }
        try
        {
            await redis.ScriptEvaluateAsync(RepairIndex, [RecentIds(roomId), ChatRoomCounterCache.Key(roomId)],
                args.ToArray()).WaitAsync(token);
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not repair recent message IDs for room {RoomId}", roomId);
        }
    }

    internal async Task RepairPayloadsAsync(Guid roomId, IReadOnlyList<Message> messages, CancellationToken token)
    {
        if (messages.Count == 0)
            return;
        var keys = new RedisKey[messages.Count];
        var args = new RedisValue[1 + 2 * messages.Count];
        args[0] = TtlSeconds;
        for (var i = 0; i < messages.Count; i++)
        {
            var message = messages[i];
            keys[i] = Payload(roomId, message.Id);
            args[2 * i + 1] = message.MutationSeqId;
            args[2 * i + 2] = SerializeMessage(roomId, message);
        }
        try
        {
            await redis.ScriptEvaluateAsync(RepairPayloads, keys, args).WaitAsync(token);
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not repair message payloads for room {RoomId}", roomId);
        }
    }

    private static string SerializeMessage(Guid roomId, Message message) =>
        JsonSerializer.Serialize(ChatMessageSnapshot.From(roomId, message), CacheJson);

    // Preserve the event channel and cluster slot. The old JSON-member ZSET expires independently.
    internal static string RoomTag(Guid roomId) => $"{{chat_service:room:{roomId:D}:recent_msg}}";
    internal static string EventChannel(Guid roomId) => $"{RoomTag(roomId)}:events";
    private static RedisKey RecentIds(Guid roomId) => $"{RoomTag(roomId)}:ids";
    private static string PayloadPrefix(Guid roomId) => $"{RoomTag(roomId)}:messages:";
    private static RedisKey Payload(Guid roomId, Guid id) => $"{PayloadPrefix(roomId)}{id:D}";
}

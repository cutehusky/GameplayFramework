using System.Text.Json;
using Microsoft.Extensions.Logging;
using Service.ChatModule.Types;
using Service.ChatModule.Views;
using StackExchange.Redis;

namespace Service.ChatModule.Services;

public sealed class ChatReactionCacheOptions
{
    public bool Enabled { get; init; } = true;
    public int TtlSeconds { get; init; } = 600;
    public int EmptyTtlSeconds { get; init; } = 120;
    public int VersionTtlSeconds { get; init; } = 900;
    public int MaxBatchSize { get; init; } = 100;
    public int MaxCachedReactionsPerMessage { get; init; } = 500;

    internal void Validate()
    {
        if (TtlSeconds <= 0 || EmptyTtlSeconds <= 0 || VersionTtlSeconds <= Math.Max(TtlSeconds, EmptyTtlSeconds)
            || MaxBatchSize is < 1 or > 100 || MaxCachedReactionsPerMessage <= 0)
            throw new InvalidOperationException("Invalid Chat:ReactionCache limits or expiration times.");
    }
}

public sealed class ChatReactionCache(IDatabase redis, ILogger<ChatReactionCache> logger, ChatReactionCacheOptions options)
{
    internal int MaxBatchSize => options.MaxBatchSize;
    private sealed record Entry(Guid PlayerId, string Reaction, long Timestamp);

    internal sealed class Lookup
    {
        internal Dictionary<Guid, MessageReactions> Hits { get; } = new();
        internal Dictionary<Guid, RedisValue> Versions { get; } = new();
    }

    // A single MGET observes each value and its version together, including for empty lists.
    internal async Task<Lookup> GetManyAsync(Guid roomId, Guid[] ids, CancellationToken token)
    {
        var lookup = new Lookup();
        if (!options.Enabled)
            return lookup;

        var keys = new RedisKey[ids.Length * 2];
        for (var i = 0; i < ids.Length; i++)
        {
            keys[2 * i] = DataKey(roomId, ids[i]);
            keys[2 * i + 1] = VersionKey(roomId, ids[i]);
        }

        RedisValue[] values;
        try
        {
            values = await redis.StringGetAsync(keys, CommandFlags.DemandMaster).WaitAsync(token);
        }
        catch (RedisException ex)
        {
            // Without an observed version it isn't safe to fill from this read.
            logger.LogWarning(ex, "Reaction cache unavailable for room {RoomId}", roomId);
            return lookup;
        }

        for (var i = 0; i < ids.Length; i++)
        {
            var value = values[2 * i];
            if (!value.IsNull)
            {
                try
                {
                    var entries = JsonSerializer.Deserialize<Entry[]>(value.ToString(), JsonSerializerOptions.Web);
                    if (entries != null && entries.Length <= options.MaxCachedReactionsPerMessage &&
                        entries.All(e => e != null && e.PlayerId != Guid.Empty && !string.IsNullOrEmpty(e.Reaction)))
                    {
                        lookup.Hits[ids[i]] = new MessageReactions(ids[i], entries.Select(e =>
                            new ReactionInfo(e.PlayerId, e.Reaction, DateTimeOffset.FromUnixTimeMilliseconds(e.Timestamp).UtcDateTime)).ToList());
                        continue;
                    }
                }
                catch (Exception ex) when (ex is JsonException or ArgumentOutOfRangeException)
                {
                    logger.LogWarning(ex, "Invalid cached reactions for message {MessageId}", ids[i]);
                }
            }
            lookup.Versions[ids[i]] = values[2 * i + 1];
        }
        return lookup;
    }

    // Both adds and removals change the version, even when the room's addition sequence stays the same.
    private const string Fill = """
        -- KEYS: [2i-1] reaction data and [2i] version for message i, starting at i = 1
        -- ARGV: repeated triples in key-pair order: observed version (empty if missing), reactions JSON, data TTL (s)
        for i = 1, #KEYS, 2 do
            local j = (i - 1) / 2 * 3 + 1
            if (redis.call('GET', KEYS[i+1]) or '') == ARGV[j] then
                redis.call('SET', KEYS[i], ARGV[j+1], 'EX', ARGV[j+2])
            end
        end
        """;

    internal async Task StoreManyAsync(Guid roomId, Lookup lookup, List<MessageReactions> groups, CancellationToken token)
    {
        var keys = new List<RedisKey>();
        var args = new List<RedisValue>();
        foreach (var group in groups)
        {
            if (group.Reactions.Count > options.MaxCachedReactionsPerMessage ||
                !lookup.Versions.TryGetValue(group.MessageId, out var observed))
                continue;
            keys.Add(DataKey(roomId, group.MessageId));
            keys.Add(VersionKey(roomId, group.MessageId));
            args.Add(observed.IsNull ? RedisValue.EmptyString : observed);
            args.Add(JsonSerializer.Serialize(group.Reactions.Select(r =>
                new Entry(r.PlayerId, r.Reaction, new DateTimeOffset(r.Timestamp).ToUnixTimeMilliseconds())), JsonSerializerOptions.Web));
            args.Add(group.Reactions.Count == 0 ? options.EmptyTtlSeconds : options.TtlSeconds);
        }
        if (keys.Count == 0)
            return;
        try
        {
            await redis.ScriptEvaluateAsync(Fill, keys.ToArray(), args.ToArray()).WaitAsync(token);
        }
        catch (RedisException ex)
        {
            logger.LogWarning(ex, "Could not fill reaction cache for room {RoomId}", roomId);
        }
    }

    private const string Invalidate = ChatRoomCounterCache.Advance + """
        -- KEYS: [1] reaction data, [2] version, [3] room event channel, [4] room counters
        -- ARGV: [1] new version token, [2] version TTL (s), [3] event JSON or empty, [4] reaction mutation sequence
        redis.call('DEL', KEYS[1])
        redis.call('SET', KEYS[2], ARGV[1], 'EX', ARGV[2])
        if ARGV[3] ~= '' then
            advanceCounter('lastReactionMutationSeqId', ARGV[4])
            redis.call('PUBLISH', KEYS[3], ARGV[3])
        end
        """;

    internal Task InvalidateAndPublishAsync(Guid roomId, Guid messageId, long reactionSeqId, bool added)
    {
        var kind = added ? ChatRoomSignal.ReactionSet : ChatRoomSignal.ReactionUnset;
        var payload = JsonSerializer.Serialize(new { kind, messageId, reactionSeqId });
        return InvalidateAsync(roomId, messageId, payload, reactionSeqId);
    }

    // A committed mutation must invalidate even if the HTTP request was canceled or this host disables reads.
    internal async Task InvalidateAsync(Guid roomId, Guid messageId, string payload = "", long reactionSeqId = 0)
    {
        RedisKey[] keys = [DataKey(roomId, messageId), VersionKey(roomId, messageId),
            ChatRecentMessageCache.EventChannel(roomId), ChatRoomCounterCache.Key(roomId)];
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await redis.ScriptEvaluateAsync(Invalidate, keys,
                    [Guid.NewGuid().ToString("N"), options.VersionTtlSeconds, payload, reactionSeqId]);
                return;
            }
            catch (RedisException ex)
            {
                if (attempt >= 3)
                {
                    logger.LogError(ex, "Reaction invalidation failed for message {MessageId} after retries", messageId);
                    return;
                }
                await Task.Delay(100 * attempt);
            }
        }
    }

    private static RedisKey DataKey(Guid roomId, Guid id) => $"{ChatRecentMessageCache.RoomTag(roomId)}:msg:{id:D}:reactions";
    private static RedisKey VersionKey(Guid roomId, Guid id) => $"{ChatRecentMessageCache.RoomTag(roomId)}:msg:{id:D}:reaction_version";
}

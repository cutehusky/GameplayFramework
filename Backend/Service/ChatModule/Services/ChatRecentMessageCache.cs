using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Service.ChatModule.Models;
using StackExchange.Redis;

namespace Service.ChatModule.Services;

public sealed class ChatRecentMessageCache(IDatabase redis, ILogger<ChatRecentMessageCache> logger, int limit)
{
    private const string Pending = "pending";
    private const int RecentTtlSeconds = 600;
    private static readonly TimeSpan PendingTtl = TimeSpan.FromMinutes(1);
    private readonly int _limit = limit > 0 ? limit : throw new ArgumentOutOfRangeException(nameof(limit));

    private const string AddMessageScript = """
        local pending = redis.call('GET', KEYS[2])
        if not pending then return 0 end

        local score = ARGV[1]
        if #redis.call('ZRANGEBYSCORE', KEYS[1], score, score, 'LIMIT', 0, 1) == 0 then
            local payload = ARGV[2]
            if pending ~= ARGV[3] then
                local message = cjson.decode(payload)
                local patch = cjson.decode(pending)
                message.content = patch.content
                message.editedAt = patch.editedAt
                message.deletedAt = patch.deletedAt
                payload = cjson.encode(message)
            end
            redis.call('ZADD', KEYS[1], score, payload)
        end

        local excess = redis.call('ZCARD', KEYS[1]) - tonumber(ARGV[4])
        if excess > 0 then redis.call('ZREMRANGEBYRANK', KEYS[1], 0, excess - 1) end
        redis.call('EXPIRE', KEYS[1], ARGV[5])
        redis.call('DEL', KEYS[2])
        return 1
        """;

    private const string UpdateMessageScript = """
        local score = ARGV[1]
        local cached = redis.call('ZRANGEBYSCORE', KEYS[1], score, score, 'LIMIT', 0, 1)[1]
        local existing = cached or redis.call('GET', KEYS[2])
        if not existing then return 0 end

        local message = existing == ARGV[3] and {} or cjson.decode(existing)
        local patch = cjson.decode(ARGV[2])
        if message.deletedAt and message.deletedAt ~= cjson.null then return 0 end
        if (not patch.deletedAt or patch.deletedAt == cjson.null) and message.editedAt and message.editedAt ~= cjson.null
            and message.editedAt >= patch.editedAt then return 0 end

        if cached then
            message.content = patch.content
            message.editedAt = patch.editedAt
            message.deletedAt = patch.deletedAt
            local updated = cjson.encode(message)
            if updated ~= cached then
                redis.call('ZADD', KEYS[1], score, updated)
                redis.call('ZREM', KEYS[1], cached)
            end
        else
            -- Hold a change to an in-flight send without adding it to the sorted set.
            redis.call('SET', KEYS[2], ARGV[2], 'KEEPTTL')
        end
        return 1
        """;

    internal async Task<bool> PrepareSendAsync(Guid roomId, Guid messageId, CancellationToken token)
    {
        try
        {
            return await redis.StringSetAsync(PendingKey(RecentKey(roomId), messageId), Pending, PendingTtl)
                .WaitAsync(token);
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not prepare the recent-message cache for room {RoomId}", roomId);
            return false;
        }
    }

    internal Task AddAsync(Guid roomId, Message message) => RunAsync(roomId, message.Id, AddMessageScript,
        [message.SeqId, JsonSerializer.Serialize(new
        {
            id = message.Id,
            roomId,
            seqId = message.SeqId,
            type = message.Type,
            contentType = message.ContentType,
            content = message.Content,
            timestamp = message.Timestamp,
            senderId = message.SenderId,
            editedAt = FormatTime(message.EditedAt),
            deletedAt = FormatTime(message.DeletedAt),
        }), Pending, _limit, RecentTtlSeconds]);

    internal Task UpdateAsync(Guid roomId, Guid messageId, int seqId, string? content, DateTime? editedAt,
        DateTime? deletedAt) => RunAsync(roomId, messageId, UpdateMessageScript,
        [seqId, JsonSerializer.Serialize(new
        {
            content,
            editedAt = FormatTime(editedAt),
            deletedAt = FormatTime(deletedAt),
        }), Pending]);

    private async Task RunAsync(Guid roomId, Guid messageId, string script, RedisValue[] arguments)
    {
        var recent = RecentKey(roomId);
        try
        {
            await redis.ScriptEvaluateAsync(script, [recent, PendingKey(recent, messageId)], arguments);
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not update the recent-message cache for room {RoomId}", roomId);
        }
    }

    // Fixed-width UTC timestamps let Lua compare edits without losing sub-millisecond precision.
    private static string? FormatTime(DateTime? timestamp) =>
        timestamp?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static string RecentKey(Guid roomId) => $"chat_service:room:{roomId:D}:recent_msg";

    // Hash the pending key with the full sorted-set key so both are in the same Redis Cluster slot.
    private static RedisKey PendingKey(string recent, Guid messageId) => $"{{{recent}}}:pending:{messageId:D}";
}

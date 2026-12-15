using System.Collections.Concurrent;
using System.Threading.Channels;
using StackExchange.Redis;

namespace Service.ChatModule.Services;

// One player stream owns its own subscriptions, even when other devices share the Redis connection.
internal sealed class ChatSubscriptions : IAsyncDisposable
{
    internal sealed record Incoming(Guid? RoomId, ChannelMessageQueue Source, RedisValue Payload);

    private readonly IConnectionMultiplexer _redis;
    private readonly ISubscriber _subscriber;
    private readonly ConcurrentDictionary<Guid, ChannelMessageQueue> _rooms = new();
    private readonly Channel<Incoming> _events = Channel.CreateBounded<Incoming>(128);
    private ChannelMessageQueue? _changes;

    internal ChatSubscriptions(IConnectionMultiplexer redis)
    {
        _redis = redis;
        _subscriber = redis.GetSubscriber();
        redis.ConnectionFailed += ConnectionFailed;
    }

    internal ChannelReader<Incoming> Events => _events.Reader;
    internal Guid[] Rooms => _rooms.Keys.ToArray();

    internal async Task WatchPlayerAsync(Guid playerId) =>
        _changes = await SubscribeAsync(ChatRoomMembershipCache.ChangeChannel(playerId), null);

    internal async Task AddAsync(Guid roomId)
    {
        if (_rooms.ContainsKey(roomId))
            return;
        var subscription = await SubscribeAsync(ChatRecentMessageCache.EventChannel(roomId), roomId);
        if (!_rooms.TryAdd(roomId, subscription))
            await UnsubscribeAsync(subscription);
    }

    internal async Task RemoveAsync(Guid roomId)
    {
        if (_rooms.TryRemove(roomId, out var subscription))
            await UnsubscribeAsync(subscription);
    }

    // Drop messages queued before a leave, including messages from a previous subscription after rejoining.
    internal bool IsCurrent(Guid roomId, ChannelMessageQueue source) =>
        _rooms.TryGetValue(roomId, out var current) && ReferenceEquals(current, source);

    private async Task<ChannelMessageQueue> SubscribeAsync(string channel, Guid? roomId)
    {
        try
        {
            var source = await _subscriber.SubscribeAsync(RedisChannel.Literal(channel));
            source.OnMessage(message =>
            {
                if (!_events.Writer.TryWrite(new Incoming(roomId, source, message.Message)))
                    _events.Writer.TryComplete();
            });
            return source;
        }
        catch (RedisException)
        {
            throw new ChatException(503, "The chat stream is temporarily unavailable.");
        }
    }

    private void ConnectionFailed(object? sender, ConnectionFailedEventArgs args)
    {
        if (args.ConnectionType == ConnectionType.Subscription)
            _events.Writer.TryComplete();
    }

    private static async Task UnsubscribeAsync(ChannelMessageQueue subscription)
    {
        try { await subscription.UnsubscribeAsync(); }
        catch (RedisException) { }
    }

    public async ValueTask DisposeAsync()
    {
        _redis.ConnectionFailed -= ConnectionFailed;
        _events.Writer.TryComplete();
        if (_changes != null)
            await UnsubscribeAsync(_changes);
        await Task.WhenAll(_rooms.Values.Select(UnsubscribeAsync));
    }
}

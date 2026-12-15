using System.Globalization;
using System.Text.Json;
using Medallion.Threading;
using Medallion.Threading.Redis;
using Service.MatchmakingModule.Models;
using Service.MatchmakingModule.Types;
using StackExchange.Redis;

namespace Service.MatchmakingModule.Services;

public sealed class RedisMatchmakingStore(IDatabase redis) : IMatchmakingStore
{
    private const string Prefix = "matchmaking:v3:{matchmaking}:";
    private const string ConfirmDeadlinesKey = Prefix + "confirm-deadlines";
    private const string StartQueueKey = Prefix + "start-queue";
    private const string StartingDeadlinesKey = Prefix + "starting-deadlines";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private const string EnqueueScript = """
        -- KEYS: [1] ticket, [2] queue (sorted set)
        -- ARGV: [1] ticket ID, [2] ticket JSON, [3] ticket lifetime (ms)
        if redis.call('EXISTS', KEYS[1]) ~= 0 then return 0 end
        redis.call('ZSCORE', KEYS[2], ARGV[1])

        local time = redis.call('TIME')
        local now = tonumber(time[1]) * 1000 + math.floor(tonumber(time[2]) / 1000)
        local ticket = cjson.decode(ARGV[2])
        ticket.enqueuedAt = now
        local payload = cjson.encode(ticket)

        redis.call('SET', KEYS[1], payload, 'PX', ARGV[3])
        redis.call('ZADD', KEYS[2], now, ARGV[1])
        return 1
        """;

    private const string ReadCandidatesScript = """
        -- KEYS: [1] queue (sorted set), [2..] candidate ticket keys
        -- ARGV: [1] queue ID, [2..] ticket IDs in candidate key order
        local candidates = {}
        local stale = {}
        for i = 2, #KEYS do
            local payload = redis.call('GET', KEYS[i])
            local ticket = payload and cjson.decode(payload)
            if ticket and ticket.status == 'enqueued' and ticket.queueId == ARGV[1]
                and ticket.id == ARGV[i] then
                candidates[#candidates + 1] = payload
            else
                stale[#stale + 1] = ARGV[i]
            end
        end
        for _, id in ipairs(stale) do redis.call('ZREM', KEYS[1], id) end
        return candidates
        """;

    private const string GroupScript = """
        -- KEYS: [1] queue, [2] match, [3] roster set, [4] confirmation deadlines, [5..] roster ticket keys
        -- ARGV: [1] match ID, [2] queue ID, [3] confirmation timeout (ms), [4] ticket TTL (ms)
        --       [5] match JSON, [6..] ticket IDs matching KEYS[5..]
        if redis.call('EXISTS', KEYS[2], KEYS[3]) ~= 0
            or redis.call('ZSCORE', KEYS[4], ARGV[1]) then return 0 end

        local lifetime = tonumber(ARGV[3]) + tonumber(ARGV[4])
        local match = cjson.decode(ARGV[5])
        local tickets = {}
        local seenTickets = {}
        local seenPlayers = {}

        -- The lease or tickets can expire after the peek. Revalidate the full roster.
        for i = 5, #KEYS do
            local id = ARGV[i + 1]
            if seenTickets[id] then return 0 end
            local payload = redis.call('GET', KEYS[i])
            if not payload or not redis.call('ZSCORE', KEYS[1], id) then return 0 end
            local ticket = cjson.decode(payload)
            if ticket.id ~= id or type(ticket.playerId) ~= 'string' or seenPlayers[ticket.playerId]
                or ticket.queueId ~= ARGV[2] or ticket.status ~= 'enqueued' then return 0 end
            seenTickets[id] = true
            seenPlayers[ticket.playerId] = true

            ticket.status = 'matched'
            ticket.matchId = ARGV[1]
            ticket.matchedAt = match.createdAt
            tickets[i] = cjson.encode(ticket)
        end

        redis.call('SET', KEYS[2], ARGV[5], 'PX', lifetime)
        for i = 5, #KEYS do
            local id = ARGV[i + 1]
            redis.call('SET', KEYS[i], tickets[i], 'PX', lifetime)
            redis.call('SADD', KEYS[3], id)
            redis.call('ZREM', KEYS[1], id)
        end
        redis.call('PEXPIRE', KEYS[3], lifetime)
        redis.call('ZADD', KEYS[4], match.confirmDeadline, ARGV[1])
        return 1
        """;

    private const string ConfirmTicketScript = """
        -- KEYS: [1] ticket, [2] match, [3] roster set, [4] confirmation deadlines
        --       [5] start queue, [6] start deadlines, [7..] roster ticket keys
        -- ARGV: [1] ticket ID, [2] player ID, [3] queue ID, [4] match ID
        --       [5] allocation timeout (ms), [6] ticket TTL (ms), [7..] ticket IDs matching KEYS[7..]
        local payload = redis.call('GET', KEYS[1])
        if not payload then return 0 end
        local ticket = cjson.decode(payload)
        if ticket.id ~= ARGV[1] or ticket.playerId ~= ARGV[2] or ticket.queueId ~= ARGV[3] then return 0 end
        if ticket.status == 'confirmed' then return 1 end
        if ticket.status ~= 'matched' or ticket.matchId ~= ARGV[4] then return 0 end

        local matchPayload = redis.call('GET', KEYS[2])
        if not matchPayload then return 0 end
        local match = cjson.decode(matchPayload)
        local time = redis.call('TIME')
        local now = tonumber(time[1]) * 1000 + math.floor(tonumber(time[2]) / 1000)
        if match.id ~= ARGV[4] or match.queueId ~= ARGV[3] or match.status ~= 'Waiting'
            or type(match.confirmDeadline) ~= 'number' or now >= match.confirmDeadline then return 0 end
        if redis.call('SCARD', KEYS[3]) ~= #KEYS - 6
            or redis.call('SISMEMBER', KEYS[3], ticket.id) == 0 then return 0 end

        local allConfirmed = true
        for i = 7, #KEYS do
            local id = ARGV[i]
            if redis.call('SISMEMBER', KEYS[3], id) == 0 then return 0 end
            if id ~= ticket.id then
                local memberPayload = redis.call('GET', KEYS[i])
                if not memberPayload then return 0 end
                local member = cjson.decode(memberPayload)
                if member.id ~= id or member.queueId ~= ARGV[3] or member.matchId ~= match.id
                    or (member.status ~= 'matched' and member.status ~= 'confirmed') then return 0 end
                if member.status ~= 'confirmed' then allConfirmed = false end
            end
        end

        if allConfirmed then
            redis.call('ZSCORE', KEYS[4], match.id)
            redis.call('ZSCORE', KEYS[5], match.id)
            redis.call('ZSCORE', KEYS[6], match.id)
            match.status = 'Ready'
            match.readyAt = now
            match.startDeadlineAt = now + tonumber(ARGV[5])
            matchPayload = cjson.encode(match)
        end
        ticket.status = 'confirmed'
        ticket.confirmedAt = now
        redis.call('SET', KEYS[1], cjson.encode(ticket), 'KEEPTTL')
        if allConfirmed then
            local lifetime = tonumber(ARGV[5]) + tonumber(ARGV[6])
            redis.call('SET', KEYS[2], matchPayload, 'KEEPTTL')
            redis.call('PEXPIRE', KEYS[2], lifetime, 'GT')
            redis.call('PEXPIRE', KEYS[3], lifetime, 'GT')
            for i = 7, #KEYS do redis.call('PEXPIRE', KEYS[i], lifetime, 'GT') end
            redis.call('ZREM', KEYS[4], match.id)
            -- start-queue: allocation to-do. starting-deadlines: the start deadline, owned by the
            -- deadline scan and removed only once the timeout or a terminal state is processed.
            redis.call('ZADD', KEYS[5], match.startDeadlineAt, match.id)
            redis.call('ZADD', KEYS[6], match.startDeadlineAt, match.id)
        end
        return 1
        """;

    private const string CancelTicketScript = """
        -- KEYS: [1] ticket, [2] queue if enqueued or match if matched
        --       Matched only: [3] roster set, [4] confirmation deadlines, [5..] roster ticket keys
        -- ARGV: [1] ticket ID, [2] player ID, [3] queue ID
        --       Matched only: [4] match ID, [5..] ticket IDs matching KEYS[5..]
        local payload = redis.call('GET', KEYS[1])
        if not payload then return 0 end
        local ticket = cjson.decode(payload)
        if ticket.id ~= ARGV[1] or ticket.playerId ~= ARGV[2] or ticket.queueId ~= ARGV[3] then return 0 end

        local time = redis.call('TIME')
        local now = tonumber(time[1]) * 1000 + math.floor(tonumber(time[2]) / 1000)
        local function cancelledTicket(record, reason)
            record.status = 'cancel'
            record.cancelledAt = now
            record.cancelReason = reason
            return cjson.encode(record)
        end

        if ticket.status == 'enqueued' and #KEYS == 2 then
            if ticket.matchId ~= cjson.null and ticket.matchId ~= nil then return 0 end
            redis.call('ZSCORE', KEYS[2], ticket.id)
            redis.call('SET', KEYS[1], cancelledTicket(ticket, 'player cancel'), 'KEEPTTL')
            redis.call('ZREM', KEYS[2], ticket.id)
            return 1
        end
        if ticket.status ~= 'matched' or #KEYS < 5 or ticket.matchId ~= ARGV[4] then return 0 end

        local matchPayload = redis.call('GET', KEYS[2])
        if not matchPayload then return 0 end
        local match = cjson.decode(matchPayload)
        if match.id ~= ARGV[4] or match.queueId ~= ARGV[3] or match.status ~= 'Waiting' then return 0 end
        if redis.call('SCARD', KEYS[3]) ~= #KEYS - 4
            or redis.call('SISMEMBER', KEYS[3], ticket.id) == 0 then return 0 end
        redis.call('ZSCORE', KEYS[4], match.id)

        local cancelledMembers = {}
        for i = 5, #KEYS do
            local id = ARGV[i]
            if redis.call('SISMEMBER', KEYS[3], id) == 0 then return 0 end
            if id ~= ticket.id then
                local memberPayload = redis.call('GET', KEYS[i])
                if memberPayload then
                    local member = cjson.decode(memberPayload)
                    if member.id ~= id or member.queueId ~= ARGV[3] or member.matchId ~= match.id then return 0 end
                    cancelledMembers[i] = cancelledTicket(member, 'match canceled')
                end
            end
        end

        match.status = 'Cancelled'
        match.cancelReason = 'some player cancel'
        matchPayload = cjson.encode(match)
        redis.call('SET', KEYS[1], cancelledTicket(ticket, 'player cancel'), 'KEEPTTL')
        redis.call('SET', KEYS[2], matchPayload, 'KEEPTTL')
        for i, memberPayload in pairs(cancelledMembers) do
            redis.call('SET', KEYS[i], memberPayload, 'KEEPTTL')
        end
        redis.call('ZREM', KEYS[4], match.id)
        return 1
        """;

    private const string PeekDueConfirmationDeadlinesScript = """
        -- KEYS: [1] confirmation deadlines (sorted set)
        -- ARGV: [1] maximum number of due matches
        local time = redis.call('TIME')
        local now = tonumber(time[1]) * 1000 + math.floor(tonumber(time[2]) / 1000)
        return redis.call('ZRANGEBYSCORE', KEYS[1], '-inf', now, 'LIMIT', 0, ARGV[1])
        """;

    private const string CancelExpiredConfirmationScript = """
        -- KEYS: [1] confirmation deadlines, [2] match, [3] roster set, [4..] roster ticket keys
        -- ARGV: [1] match ID, [2..] ticket IDs matching KEYS[4..]
        local score = redis.call('ZSCORE', KEYS[1], ARGV[1])
        if not score then return 0 end

        local time = redis.call('TIME')
        local now = tonumber(time[1]) * 1000 + math.floor(tonumber(time[2]) / 1000)
        if tonumber(score) > now then return 0 end

        local matchPayload = redis.call('GET', KEYS[2])
        local match = matchPayload and cjson.decode(matchPayload)
        if not match or match.status ~= 'Waiting' then
            redis.call('ZREM', KEYS[1], ARGV[1])
            return 0
        end
        if match.id ~= ARGV[1] or type(match.confirmDeadline) ~= 'number' then return 0 end
        if match.confirmDeadline > now then
            redis.call('ZADD', KEYS[1], match.confirmDeadline, match.id)
            return 0
        end

        local rosterSize = #KEYS - 3
        if rosterSize == 0 or redis.call('SCARD', KEYS[3]) ~= rosterSize then return 0 end
        local cancelledTickets = {}
        for i = 4, #KEYS do
            local id = ARGV[i - 2]
            if redis.call('SISMEMBER', KEYS[3], id) == 0 then return 0 end
            local payload = redis.call('GET', KEYS[i])
            if payload then
                local ticket = cjson.decode(payload)
                if ticket.id ~= id or ticket.queueId ~= match.queueId or ticket.matchId ~= match.id then return 0 end
                ticket.status = 'cancel'
                ticket.cancelledAt = now
                ticket.cancelReason = 'confirm timeout'
                cancelledTickets[i] = cjson.encode(ticket)
            end
        end

        match.status = 'Cancelled'
        match.cancelReason = 'confirm timeout'
        redis.call('SET', KEYS[2], cjson.encode(match), 'KEEPTTL')
        for i, payload in pairs(cancelledTickets) do
            redis.call('SET', KEYS[i], payload, 'KEEPTTL')
        end
        redis.call('ZREM', KEYS[1], match.id)
        return 1
        """;

    private const string SetGameServerEndpointOnceLua = """
        -- KEYS: none
        -- ARGV: none directly. The caller passes the match, address and port to setGameServerEndpointOnce.
        local function setGameServerEndpointOnce(match, address, port)
            if (match.gameServerIp == nil or match.gameServerIp == cjson.null)
                and type(address) == 'string' and address ~= '' then
                match.gameServerIp = address
            end
            if (match.gameServerPort == nil or match.gameServerPort == cjson.null)
                and type(port) == 'string' and port ~= '' then
                match.gameServerPort = port
            end
        end
        """ + "\n";

    private const string PublishStartingMatchScript = SetGameServerEndpointOnceLua + """
        -- KEYS: [1] match, [2] start queue
        -- ARGV: [1] match ID, [2] server address, [3] port, [4] start deadline (Unix ms), [5] join deadline (Unix ms)
        -- starting-deadlines already holds this match from the confirm script; publish only clears the to-do entry.
        local payload = redis.call('GET', KEYS[1])
        if not payload then
            redis.call('ZREM', KEYS[2], ARGV[1])
            return 0
        end
        local match = cjson.decode(payload)
        if match.id ~= ARGV[1] then return 0 end
        if match.status ~= 'Ready' and match.status ~= 'Starting' then
            redis.call('ZREM', KEYS[2], ARGV[1])
            return 0
        end
        redis.call('ZSCORE', KEYS[2], match.id)
        match.status = 'Starting'
        setGameServerEndpointOnce(match, ARGV[2], ARGV[3])
        match.startDeadlineAt = tonumber(ARGV[4])
        if match.joinDeadlineAt == nil or match.joinDeadlineAt == cjson.null then
            match.joinDeadlineAt = tonumber(ARGV[5])
        end
        redis.call('SET', KEYS[1], cjson.encode(match), 'KEEPTTL')
        redis.call('ZREM', KEYS[2], match.id)
        return 1
        """;

    private const string RemoveStaleStartEntryScript = """
        -- KEYS: [1] start queue
        -- ARGV: [1] match ID to remove
        return redis.call('ZREM', KEYS[1], ARGV[1])
        """;

    // Ready and Starting matches: both are added to starting-deadlines when the match becomes Ready.
    private const string PeekDueStartDeadlinesScript = """
        -- KEYS: [1] start deadlines (sorted set)
        -- ARGV: [1] maximum number of due matches
        local time = redis.call('TIME')
        local now = tonumber(time[1]) * 1000 + math.floor(tonumber(time[2]) / 1000)
        return redis.call('ZRANGEBYSCORE', KEYS[1], '-inf', now, 'LIMIT', 0, ARGV[1])
        """;

    private const string SyncStartMatchScript = SetGameServerEndpointOnceLua + """
        -- KEYS: [1] start queue, [2] start deadlines, [3] match, [4] roster set, [5..] optional roster ticket keys
        -- ARGV: [1] match ID, [2] persisted snapshot JSON or empty, [3..] ticket IDs matching KEYS[5..]
        local id = ARGV[1]
        local readyScore = tonumber(redis.call('ZSCORE', KEYS[1], id) or '')
        local startingScore = tonumber(redis.call('ZSCORE', KEYS[2], id) or '')
        local persisted = ARGV[2] ~= ''
        local snapshot = persisted and cjson.decode(ARGV[2])
        local payload = redis.call('GET', KEYS[3])
        local match = payload and cjson.decode(payload)
        local function removeDeadlines()
            redis.call('ZREM', KEYS[1], id)
            redis.call('ZREM', KEYS[2], id)
        end
        local function currentTime()
            local time = redis.call('TIME')
            return tonumber(time[1]) * 1000 + math.floor(tonumber(time[2]) / 1000)
        end

        if match and match.id ~= id then return 0 end
        if persisted then
            if snapshot.id ~= id or (match and match.queueId ~= snapshot.queueId) then return 0 end
            if snapshot.status ~= 'Cancelled' and snapshot.status ~= 'InProgress'
                and snapshot.status ~= 'Completed' then return 0 end
        else
            local now = currentTime()
            if (not readyScore or readyScore > now) and (not startingScore or startingScore > now) then return 0 end
            if not match or (match.status ~= 'Ready' and match.status ~= 'Starting') then
                removeDeadlines()
                return 0
            end
            if type(match.startDeadlineAt) ~= 'number' then return 0 end
            if match.startDeadlineAt > now then
                if readyScore then redis.call('ZADD', KEYS[1], match.startDeadlineAt, id) end
                if startingScore then redis.call('ZADD', KEYS[2], match.startDeadlineAt, id) end
                return 0
            end
            snapshot = {status = 'Cancelled', queueId = match.queueId, cancelledAt = now, cancelReason = 'start timeout'}
        end

        local cancelledTickets = {}
        if snapshot.status == 'Cancelled' then
            local rosterSize = #KEYS - 4
            if (not persisted and rosterSize == 0) or redis.call('SCARD', KEYS[4]) ~= rosterSize then return 0 end
            local cancelledAt = snapshot.cancelledAt
            if type(cancelledAt) ~= 'number' then
                cancelledAt = match and match.cancelledAt
                if type(cancelledAt) ~= 'number' then cancelledAt = currentTime() end
            end
            snapshot.cancelledAt = cancelledAt
            for i = 5, #KEYS do
                local ticketId = ARGV[i - 2]
                if redis.call('SISMEMBER', KEYS[4], ticketId) == 0 then return 0 end
                local ticketPayload = redis.call('GET', KEYS[i])
                if ticketPayload then
                    local ticket = cjson.decode(ticketPayload)
                    if ticket.id ~= ticketId or ticket.matchId ~= id or ticket.queueId ~= snapshot.queueId then return 0 end
                    ticket.status = 'cancel'
                    ticket.cancelledAt = cancelledAt
                    ticket.cancelReason = snapshot.cancelReason
                    cancelledTickets[i] = cjson.encode(ticket)
                end
            end
        end

        if match then
            if snapshot.status ~= 'Cancelled' then
                setGameServerEndpointOnce(match, snapshot.gameServerIp, snapshot.gameServerPort)
            end
            snapshot.gameServerIp = nil
            snapshot.gameServerPort = nil
            for field, value in pairs(snapshot) do match[field] = value end
            redis.call('SET', KEYS[3], cjson.encode(match), 'KEEPTTL')
        end
        for i, ticketPayload in pairs(cancelledTickets) do
            redis.call('SET', KEYS[i], ticketPayload, 'KEEPTTL')
        end
        removeDeadlines()
        return 1
        """;

    public async Task<bool> TryEnqueueTicketAsync(Guid ticketId, Guid playerId, string queue,
        Dictionary<string, string> matchData, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        var ticket = new TicketRecord(ticketId, playerId, queue, matchData, "enqueued",
            0, null, null, null, null, null);
        return (int)await redis.ScriptEvaluateAsync(EnqueueScript,
                [TicketKey(ticketId.ToString()), QueueKey(queue)],
                [ticketId.ToString(), JsonSerializer.Serialize(ticket, Json), (long)lifetime.TotalMilliseconds])
            .WaitAsync(cancellationToken) == 1;
    }

    public Task<TicketRecord?> GetTicketAsync(Guid ticketId, CancellationToken cancellationToken) =>
        ReadAsync<TicketRecord>(TicketKey(ticketId.ToString()), cancellationToken);

    public Task<MatchRecord?> GetMatchAsync(Guid ticketMatchId, CancellationToken cancellationToken) =>
        ReadAsync<MatchRecord>(MatchKey(ticketMatchId), cancellationToken);

    public Task<bool> ConfirmTicketAsync(TicketRecord ticket, QueueRules rules, CancellationToken cancellationToken) =>
        ticket.MatchId is { } matchId
            ? EvaluateMatchTicketScriptAsync(ConfirmTicketScript, ticket, matchId, [StartQueueKey, StartingDeadlinesKey],
                [rules.AllocationTimeoutSeconds * 1000L, rules.TicketTtlSeconds * 1000L], cancellationToken)
            : Task.FromResult(false);

    public async Task<bool> CancelTicketAsync(TicketRecord ticket, CancellationToken cancellationToken)
    {
        if (ticket.MatchId is { } matchId)
            return await EvaluateMatchTicketScriptAsync(CancelTicketScript, ticket, matchId, [], [], cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();
        return (int)await redis.ScriptEvaluateAsync(CancelTicketScript,
                [TicketKey(ticket.Id.ToString()), QueueKey(ticket.QueueId)],
                [ticket.Id.ToString(), ticket.PlayerId.ToString(), ticket.QueueId])
            .WaitAsync(cancellationToken) == 1;
    }

    public async Task<IReadOnlyList<Guid>> PeekDueConfirmationDeadlinesAsync(
        int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        cancellationToken.ThrowIfCancellationRequested();
        var result = await redis.ScriptEvaluateAsync(PeekDueConfirmationDeadlinesScript,
                [ConfirmDeadlinesKey], [count])
            .WaitAsync(cancellationToken);
        return ((RedisResult[])result!).Select(id => Guid.Parse(id.ToString())).ToArray();
    }

    public async Task<bool> CancelExpiredConfirmationAsync(Guid matchId, CancellationToken cancellationToken)
    {
        var rosterKey = MatchTicketsKey(matchId);
        var roster = await redis.SetMembersAsync(rosterKey).WaitAsync(cancellationToken);
        RedisKey[] keys = [ConfirmDeadlinesKey, MatchKey(matchId), rosterKey, .. roster.Select(id => TicketKey(id.ToString()))];
        RedisValue[] args = [matchId.ToString(), .. roster];
        cancellationToken.ThrowIfCancellationRequested();
        return (int)await redis.ScriptEvaluateAsync(CancelExpiredConfirmationScript, keys, args)
            .WaitAsync(cancellationToken) == 1;
    }

    public async Task<IReadOnlyList<Guid>> PeekStartingMatchesAsync(int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        var ids = await redis.SortedSetRangeByRankAsync(StartQueueKey, 0, count - 1).WaitAsync(cancellationToken);
        return ids.Select(id => Guid.Parse(id.ToString())).ToArray();
    }

    public async Task<IReadOnlyList<Guid>> PeekDueStartDeadlinesAsync(int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        cancellationToken.ThrowIfCancellationRequested();
        var result = await redis.ScriptEvaluateAsync(PeekDueStartDeadlinesScript,
                [StartingDeadlinesKey], [count])
            .WaitAsync(cancellationToken);
        return ((RedisResult[])result!).Select(id => Guid.Parse(id.ToString())).ToArray();
    }

    public Task CancelExpiredStartAsync(Guid matchId, CancellationToken cancellationToken) =>
        SyncMatchAsync(matchId, "", includeRoster: true, cancellationToken);

    public Task SyncStaleMatchAsync(Match match, CancellationToken cancellationToken)
    {
        var server = match.Server;
        var snapshot = JsonSerializer.Serialize(new
        {
            Id = match.MatchId,
            match.QueueId,
            Status = match.Status.ToString(),
            ReadyAt = UnixMilliseconds(match.ReadyAt),
            StartDeadlineAt = UnixMilliseconds(match.StartDeadlineAt),
            StartedAt = UnixMilliseconds(match.StartedAt),
            CompleteDeadlineAt = UnixMilliseconds(match.CompleteDeadlineAt),
            CompletedAt = UnixMilliseconds(match.CompletedAt),
            CancelledAt = UnixMilliseconds(match.CancelledAt),
            match.CancelReason,
            GameServerIp = string.IsNullOrWhiteSpace(server?.IpAddress) ? null : server.IpAddress,
            GameServerPort = server?.Port is >= 1 and <= 65535
                ? server.Port.Value.ToString(CultureInfo.InvariantCulture)
                : null
        }, Json);
        return SyncMatchAsync(match.MatchId, snapshot, match.Status == MatchStatus.Cancelled, cancellationToken);
    }

    private async Task SyncMatchAsync(Guid matchId, string snapshot, bool includeRoster,
        CancellationToken cancellationToken)
    {
        var rosterKey = MatchTicketsKey(matchId);
        var roster = includeRoster ? await redis.SetMembersAsync(rosterKey).WaitAsync(cancellationToken) : [];
        RedisKey[] keys =
        [
            StartQueueKey, StartingDeadlinesKey, MatchKey(matchId), rosterKey,
            .. roster.Select(id => TicketKey(id.ToString()))
        ];
        RedisValue[] args = [matchId.ToString(), snapshot, .. roster];
        cancellationToken.ThrowIfCancellationRequested();
        await redis.ScriptEvaluateAsync(SyncStartMatchScript, keys, args).WaitAsync(cancellationToken);
    }

    private static long? UnixMilliseconds(DateTime? value) =>
        value is { } timestamp ? new DateTimeOffset(timestamp, TimeSpan.Zero).ToUnixTimeMilliseconds() : null;

    public async Task<IReadOnlyList<TicketRecord>> GetMatchTicketsAsync(Guid matchId, CancellationToken cancellationToken)
    {
        var ids = await redis.SetMembersAsync(MatchTicketsKey(matchId)).WaitAsync(cancellationToken);
        if (ids.Length == 0)
            return [];

        var values = await redis.StringGetAsync(ids.Select(id => TicketKey(id.ToString())).ToArray())
            .WaitAsync(cancellationToken);
        var roster = new List<TicketRecord>(ids.Length);
        for (var i = 0; i < ids.Length; i++)
        {
            if (values[i].IsNull || JsonSerializer.Deserialize<TicketRecord>(values[i].ToString(), Json) is not { } ticket
                || ticket.Id.ToString() != ids[i].ToString() || ticket.MatchId != matchId || ticket.Status != "confirmed")
                return [];

            roster.Add(ticket);
        }
        return roster;
    }

    public Task PublishStartingMatchAsync(Guid matchId, string address, int port, long deadline, long joinDeadline,
        CancellationToken cancellationToken) =>
        redis.ScriptEvaluateAsync(PublishStartingMatchScript, [MatchKey(matchId), StartQueueKey],
                [matchId.ToString(), address, port, deadline, joinDeadline])
            .WaitAsync(cancellationToken);

    public Task RemoveStaleStartEntryAsync(Guid matchId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return redis.ScriptEvaluateAsync(RemoveStaleStartEntryScript, [StartQueueKey], [matchId.ToString()])
            .WaitAsync(cancellationToken);
    }

    public async ValueTask<IDistributedSynchronizationHandle?> TryLockMatchAsync(
        Guid matchId, CancellationToken cancellationToken) =>
        await new RedisDistributedLock(Prefix + $"lock:lifecycle:{matchId}", redis)
            .TryAcquireAsync(cancellationToken: cancellationToken);

    public async ValueTask<IDistributedSynchronizationHandle?> TryLockQueueAsync(
        string queue, CancellationToken cancellationToken, TimeSpan timeout = default) =>
        await new RedisDistributedLock(QueueLockKey(queue), redis)
            .TryAcquireAsync(timeout, cancellationToken);

    public async Task<IReadOnlyList<TicketRecord>> PeekTicketAsync(
        string queue, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        var queueKey = QueueKey(queue);
        var ids = await redis.SortedSetRangeByRankAsync(queueKey, 0, count - 1)
            .WaitAsync(cancellationToken);
        if (ids.Length == 0)
            return [];

        var keys = new RedisKey[ids.Length + 1];
        var args = new RedisValue[ids.Length + 1];
        keys[0] = queueKey;
        args[0] = queue;
        for (var i = 0; i < ids.Length; i++)
        {
            keys[i + 1] = TicketKey(ids[i].ToString());
            args[i + 1] = ids[i];
        }

        cancellationToken.ThrowIfCancellationRequested();
        var result = await redis.ScriptEvaluateAsync(ReadCandidatesScript, keys, args).WaitAsync(cancellationToken);
        return ((RedisResult[])result!).Select(value =>
            JsonSerializer.Deserialize<TicketRecord>(value.ToString(), Json)!).ToArray();
    }

    public async Task<bool> InitialMatchAsync(
        string queue, QueueRules rules, IReadOnlyList<TicketRecord> group,
        CancellationToken cancellationToken)
    {
        if (group.Count != rules.GroupSize)
            return false;

        var matchId = Guid.CreateVersion7();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var confirmationTimeout = rules.ConfirmationTimeoutSeconds * 1000L;
        var deadline = now + confirmationTimeout;
        var match = new MatchRecord(matchId, queue, now, deadline, null, null, null, null, null,
            RedisMatchStatus.Waiting, null,  null,null, null);
        var keys = new RedisKey[4 + group.Count];
        keys[0] = QueueKey(queue);
        keys[1] = MatchKey(matchId);
        keys[2] = MatchTicketsKey(matchId);
        keys[3] = ConfirmDeadlinesKey;
        var args = new RedisValue[5 + group.Count];
        args[0] = matchId.ToString();
        args[1] = queue;
        args[2] = confirmationTimeout;
        args[3] = rules.TicketTtlSeconds * 1000L;
        args[4] = JsonSerializer.Serialize(match, Json);
        for (var i = 0; i < group.Count; i++)
        {
            var ticketId = group[i].Id.ToString();
            keys[i + 4] = TicketKey(ticketId);
            args[i + 5] = ticketId;
        }

        cancellationToken.ThrowIfCancellationRequested();
        return (int)await redis.ScriptEvaluateAsync(GroupScript, keys, args).WaitAsync(cancellationToken) == 1;
    }

    private async Task<bool> EvaluateMatchTicketScriptAsync(string script, TicketRecord ticket, Guid matchId,
        RedisKey[] additionalKeys, RedisValue[] additionalArguments, CancellationToken cancellationToken)
    {
        var rosterKey = MatchTicketsKey(matchId);
        var roster = await redis.SetMembersAsync(rosterKey).WaitAsync(cancellationToken);
        RedisKey[] keys =
        [
            TicketKey(ticket.Id.ToString()), MatchKey(matchId), rosterKey, ConfirmDeadlinesKey,
            .. additionalKeys, .. roster.Select(id => TicketKey(id.ToString()))
        ];
        RedisValue[] args =
        [
            ticket.Id.ToString(), ticket.PlayerId.ToString(), ticket.QueueId, matchId.ToString(),
            .. additionalArguments, .. roster
        ];
        cancellationToken.ThrowIfCancellationRequested();
        return (int)await redis.ScriptEvaluateAsync(script, keys, args).WaitAsync(cancellationToken) == 1;
    }

    private async Task<T?> ReadAsync<T>(RedisKey key, CancellationToken cancellationToken) where T : class
    {
        var value = await redis.StringGetAsync(key).WaitAsync(cancellationToken);
        return value.IsNull ? null : JsonSerializer.Deserialize<T>(value.ToString(), Json);
    }

    private static RedisKey QueueKey(string queue) => Prefix + "queue:" + queue;
    private static RedisKey QueueLockKey(string queue) => Prefix + "lock:queue:" + queue;
    private static RedisKey TicketKey(string id) => Prefix + "ticket:" + id;
    private static RedisKey MatchKey(Guid id) => Prefix + "match:" + id;
    private static RedisKey MatchTicketsKey(Guid id) => Prefix + $"match:{id}:tickets";
}

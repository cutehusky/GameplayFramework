using Microsoft.EntityFrameworkCore;
using Npgsql;
using Service.GameServerModule.Models;
using Service.GameServerModule.Services;
using Service.MatchmakingModule.Models;
using Service.MatchmakingModule.Types;

namespace Service.MatchmakingModule.Services;

public sealed class MatchStartService(
    AppDbContext db,
    IMatchmakingStore tickets,
    GameServerManager servers,
    GameServerHeartbeatStore heartbeats,
    MatchmakingServiceOptions options)
{
    private const string StartTimeoutReason = "start timeout";

    public async Task ProcessAsync(Guid matchId, CancellationToken cancellationToken)
    {
        await using var matchLock = await tickets.TryLockMatchAsync(matchId, cancellationToken);
        if (matchLock is null)
            return;

        using var processing = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, matchLock.HandleLostToken);
        var token = processing.Token;
        var match = await FindMatchAsync(matchId, token);
        if (match is null)
        {
            var proposal = await tickets.GetMatchAsync(matchId, token);
            if (proposal?.Status != RedisMatchStatus.Ready)
            {
                await tickets.RemoveStaleStartEntryAsync(matchId, token);
                return;
            }
            // Past the deadline: the starting-deadlines scan cancels it.
            if (proposal.StartDeadlineAt is { } deadline && deadline <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
                return;

            var rules = GetRules(proposal.QueueId);
            var roster = await tickets.GetMatchTicketsAsync(matchId, token);
            match = await PersistReadyMatchAsync(proposal, roster, rules, token);
        }

        if (match.Status is not (MatchStatus.Ready or MatchStatus.Starting))
        {
            await tickets.SyncStaleMatchAsync(match, token);
            return;
        }
        // Too late to allocate or publish; the starting-deadlines scan cancels it.
        if (match.StartDeadlineAt <= DateTime.UtcNow)
            return;

        var finalizeDeadline = new DateTimeOffset(match.StartDeadlineAt, TimeSpan.Zero);
        var joinDeadline = GetRules(match.QueueId).JoinDeadline(
            new DateTimeOffset(match.ReadyAt, TimeSpan.Zero), finalizeDeadline);
        var server = match.Server;
        if (match.Status == MatchStatus.Ready)
        {
            if (server?.Status != GameServerStatus.Running)
            {
                // Replace a server that never became Running; detaching releases its MatchId for the new one.
                if (server is not null)
                    await servers.DetachServerAsync(server.ServerId, "replaced: not running", token);
                var playerIds = await db.Set<MatchingPlayer>().Where(player => player.MatchId == matchId)
                    .OrderBy(player => player.PlayerId).Select(player => player.PlayerId).ToArrayAsync(token);
                var settings = new GameServerMatchSettings(playerIds, joinDeadline, finalizeDeadline);
                server = await servers.AllocateServerAsync(matchId, match.MatchData, settings, token);
            }

            var runningServer = RequireRunningServer(server);
            var updated = await db.Matches
                .Where(m => m.MatchId == matchId && m.Status == MatchStatus.Ready && m.StartDeadlineAt > DateTime.UtcNow &&
                    db.GameServers.Any(s => s.ServerId == runningServer.ServerId &&
                        s.MatchId == matchId && s.Status == GameServerStatus.Running))
                .ExecuteUpdateAsync(setters => setters.SetProperty(m => m.Status, MatchStatus.Starting), token);
            if (updated == 0)
                return;
        }

        var endpoint = RequireRunningServer(server);
        await heartbeats.RegisterAsync(endpoint, token);
        token.ThrowIfCancellationRequested();
        await tickets.PublishStartingMatchAsync(matchId, endpoint.IpAddress!, endpoint.Port!.Value,
            finalizeDeadline.ToUnixTimeMilliseconds(), joinDeadline.ToUnixTimeMilliseconds(), token);
    }

    public async Task ProcessTimeoutAsync(Guid matchId, CancellationToken cancellationToken)
    {
        await using var matchLock = await tickets.TryLockMatchAsync(matchId, cancellationToken);
        if (matchLock is null)
            return;

        // Driven by starting-deadlines, which holds every Ready and Starting match. The entry is
        // removed only by the Redis sync below, after the timeout (or a terminal state) is processed;
        // any earlier return or failure leaves it for the next tick.
        using var processing = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, matchLock.HandleLostToken);
        var token = processing.Token;
        var match = await FindMatchAsync(matchId, token);
        if (match is null)
        {
            // Redis-only Ready match (never persisted).
            await tickets.CancelExpiredStartAsync(matchId, token);
            return;
        }

        if (match.Status is MatchStatus.Ready or MatchStatus.Starting)
        {
            var now = DateTime.UtcNow;
            if (match.StartDeadlineAt > now || !await PersistTimeoutAsync(match, now, token))
                return;
            match.Cancel(now, StartTimeoutReason);
        }
        await tickets.SyncStaleMatchAsync(match, token);
        // Only a match cancelled here or earlier: a repaired InProgress match keeps its running server.
        // match.Server is the snapshot from before PersistTimeoutAsync, so a server it just scheduled
        // (now Disposing in the database) still reads Running/Pending and is removed right away.
        if (match.Status == MatchStatus.Cancelled &&
            match.Server is { Status: not (GameServerStatus.Removed or GameServerStatus.Disposing) })
            await servers.ForceRemoveServerAsync(match.Server.ServerId, token);
    }

    public async Task<IReadOnlyList<Guid>> PeekPersistedStartTimeoutsAsync(int count, CancellationToken cancellationToken) =>
        await db.Matches.AsNoTracking()
            .Where(match => ((match.Status == MatchStatus.Ready || match.Status == MatchStatus.Starting) &&
                    match.StartDeadlineAt <= DateTime.UtcNow))
            .OrderBy(match => match.StartDeadlineAt)
            .ThenBy(match => match.MatchId)
            .Select(match => match.MatchId)
            .Take(count)
            .ToArrayAsync(cancellationToken);

    private async Task<bool> PersistTimeoutAsync(
        Match match, DateTime now, CancellationToken cancellationToken)
    {
        var matchId = match.MatchId;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var updated = await db.Matches
            .Where(m => m.MatchId == matchId && m.StartDeadlineAt <= now &&
                (m.Status == MatchStatus.Ready || m.Status == MatchStatus.Starting))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(m => m.Status, MatchStatus.Cancelled)
                .SetProperty(m => m.CancelledAt, now)
                .SetProperty(m => m.CancelReason, StartTimeoutReason), cancellationToken);
        if (updated == 0)
            return false;

        await db.Set<MatchingPlayer>()
            .Where(player => player.MatchId == matchId &&
                (player.Status == MatchingPlayerStatus.Pending || player.Status == MatchingPlayerStatus.Joined))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(player => player.Status, MatchingPlayerStatus.Leave)
                .SetProperty(player => player.LeftAt, now)
                .SetProperty(player => player.LeaveReason, StartTimeoutReason), cancellationToken);
        // Any attached server, including a Pending one left by a failed allocation attempt.
        if (match.Server is not null && match.Server.Status != GameServerStatus.Removed && match.Server.Status != GameServerStatus.Disposing)
            await servers.ScheduleRemoveServerAsync(match.Server.ServerId, StartTimeoutReason, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task<Match> PersistReadyMatchAsync(
        MatchRecord proposal, IReadOnlyList<TicketRecord> roster, QueueRules rules, CancellationToken cancellationToken)
    {
        if (proposal.ReadyAt is not { } readyAt || proposal.StartDeadlineAt is not { } deadline ||
            roster.Count == 0 || roster.Any(ticket => ticket.QueueId != proposal.QueueId) ||
            roster.Select(ticket => ticket.PlayerId).Distinct().Count() != roster.Count)
            throw new InvalidOperationException($"Ready match {proposal.Id} has an incomplete roster or deadlines.");

        var match = new Match
        {
            MatchId = proposal.Id,
            QueueId = proposal.QueueId,
            Status = MatchStatus.Ready,
            ReadyAt = DateTimeOffset.FromUnixTimeMilliseconds(readyAt).UtcDateTime,
            StartDeadlineAt = DateTimeOffset.FromUnixTimeMilliseconds(deadline).UtcDateTime,
            GroupSize = roster.Count,
            MinPlayers = Math.Min(rules.MinPlayersToStart, roster.Count),
            MatchData = new Dictionary<string, string>(roster.MinBy(ticket => (ticket.EnqueuedAt, ticket.Id))!.MatchData)
        };
        foreach (var ticket in roster)
            match.AddMember(ticket.PlayerId, ticket.MatchData);

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            db.Matches.Add(match);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return match;
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "PK_Matches" })
        {
            db.ChangeTracker.Clear();
            return await FindMatchAsync(proposal.Id, cancellationToken) ?? throw new InvalidOperationException(
                $"Match {proposal.Id} disappeared after a duplicate insert.", exception);
        }
    }

    private Task<Match?> FindMatchAsync(Guid matchId, CancellationToken cancellationToken) =>
        db.Matches.AsNoTracking().Include(match => match.Server)
            .SingleOrDefaultAsync(match => match.MatchId == matchId, cancellationToken);

    private Task<GameServer?> FindServerAsync(Guid matchId, CancellationToken cancellationToken) =>
        db.GameServers.AsNoTracking().SingleOrDefaultAsync(server => server.MatchId == matchId, cancellationToken);

    private QueueRules GetRules(string queueId) =>
        options.Queues.TryGetValue(queueId, out var rules)
            ? rules
            : throw new InvalidOperationException($"Matchmaking queue '{queueId}' is missing from worker configuration.");

    private static GameServer RequireRunningServer(GameServer? server) =>
        server is { Status: GameServerStatus.Running, Port: >= 1 and <= 65535 } &&
        !string.IsNullOrWhiteSpace(server.IpAddress)
            ? server
            : throw new InvalidOperationException("Match has no running game server with a valid endpoint.");
}

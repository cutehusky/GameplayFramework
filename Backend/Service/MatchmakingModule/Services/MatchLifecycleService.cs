using System.Text.Json;
using LinqToDB;
using LinqToDB.DataProvider.PostgreSQL;
using LinqToDB.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using Service.GameServerModule.Models;
using Service.GameServerModule.Services;
using Service.MatchmakingModule.Models;
using Service.MatchmakingModule.Policies;
using Service.MatchmakingModule.Types;

namespace Service.MatchmakingModule.Services;

public sealed class MatchLifecycleService(
    AppDbContext db,
    GameServerManager servers,
    IMatchmakingStore tickets,
    IMatchStartPolicy matchStartPolicy,
    GameServerHeartbeatStore heartbeats,
    TimeoutOptions timeouts,
    MatchmakingServiceOptions matchmakingOptions,
    ILogger<MatchLifecycleService> logger)
{
    private const string CompleteTimeout = "complete timeout";
    private const string MaxLifetimeExceeded = "max lifetime exceeded";
    private const string HeartbeatLost = "game server heartbeat lost";
    private const string ServerStopped = "game server stopped";
    private const string InsufficientPlayers = "insufficient players";
    private const string NotJoined = "not joined game server";
    private const string MatchCanceled = "match canceled";
    private const int MaxCancelReasonLength = 200;

    public async Task<MatchStatus> FinalizeAsync(Guid matchId, string callbackKey,
        IReadOnlyCollection<Guid> joinedPlayerIds, CancellationToken cancellationToken)
    {
        var joined = joinedPlayerIds.ToHashSet();
        if (joined.Contains(Guid.Empty) || joined.Count != joinedPlayerIds.Count)
            throw new MatchmakingException(400, "Joined player IDs must be distinct and non-empty.");

        var match = await WithAssignedMatchAsync(matchId, callbackKey,
            (assignedMatch, token) => FinalizeMatchAsync(assignedMatch, joined, token),
            // A cancelled decision schedules the server for removal; a retry must still see that decision.
            publishMatchState: true, cancellationToken, allowTerminalReplay: true);
        return match.Status;
    }

    // Late join: a roster player who was not connected at finalize joins an in-progress match.
    // Late join or rejoin after leaving, while the match is in progress.
    public async Task JoinAsync(Guid matchId, Guid playerId, string callbackKey, CancellationToken cancellationToken)
    {
        try
        {
            await WithAssignedMatchAsync(matchId, callbackKey,
                (match, token) => JoinMatchAsync(match, playerId, token),
                publishMatchState: false, cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "IX_MatchingPlayer_ActivePlayerId" })
        {
            // A player who left may already be active in another match.
            throw new MatchmakingException(409, "The player is active in another match.");
        }
    }

    public Task LeaveAsync(Guid matchId, Guid playerId, string callbackKey, string? reason,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new MatchmakingException(400, "A leave reason is required.");

        return WithAssignedMatchAsync(matchId, callbackKey,
            (match, token) => LeaveMatchAsync(match, playerId, reason, token),
            publishMatchState: false, cancellationToken);
    }

    public Task CancelAsync(Guid matchId, string callbackKey, string? reason, CancellationToken cancellationToken)
    {
        reason = reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > MaxCancelReasonLength)
            throw new MatchmakingException(400, $"A cancel reason of 1 to {MaxCancelReasonLength} characters is required.");

        return WithAssignedMatchAsync(matchId, callbackKey,
            (assignedMatch, token) => ForceCancelMatchAsync(assignedMatch, reason, token),
            publishMatchState: true, cancellationToken, allowTerminalReplay: true);
    }

    public async Task CompleteAsync(Guid matchId, string callbackKey, JsonElement? results,
        CancellationToken cancellationToken)
    {
        await WithAssignedMatchAsync(matchId, callbackKey,
            (assignedMatch, token) => CompleteMatchAsync(assignedMatch, results, token),
            publishMatchState: true, cancellationToken, allowTerminalReplay: true);
    }

    private async Task<Match> WithAssignedMatchAsync(Guid matchId, string callbackKey,
        Func<Match, CancellationToken, Task> update, bool publishMatchState, CancellationToken cancellationToken,
        bool allowTerminalReplay = false)
    {
        var serverId = await servers.VerifyMatchCallbackKeyAsync(matchId, callbackKey, cancellationToken, allowTerminalReplay);
        if (serverId is null)
            throw new MatchmakingException(401, "Invalid game server credential for this match.");

        await using var matchLock = await tickets.TryLockMatchAsync(matchId, cancellationToken);
        if (matchLock is null)
            throw new MatchmakingException(503, "Match is busy. Retry the callback.");

        var lockLost = matchLock.HandleLostToken;
        using var processing = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lockLost);
        try
        {
            var token = processing.Token;
            Match match;
            await using (var transaction = await db.Database.BeginTransactionAsync(token))
            {
                match = await LoadAssignedMatchAsync(matchId, serverId.Value, allowTerminalReplay, token);
                await update(match, token);
                await db.SaveChangesAsync(token);
                await transaction.CommitAsync(token);
            }
            if (publishMatchState)
                await tickets.SyncStaleMatchAsync(match, token);
            return match;
        }
        catch (OperationCanceledException) when (lockLost.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new MatchmakingException(503, "Match lock was lost. Retry the callback.");
        }
    }

    // Locks the match row (SELECT ... FOR UPDATE through linq2db) until the current transaction ends, then
    // loads it through EF so changes to it are tracked and saved. Null if there is no such match.
    private async Task<Match?> LoadMatchForUpdateAsync(Guid matchId, CancellationToken cancellationToken)
    {
        var locked = await LinqToDB.Async.AsyncExtensions.ToListAsync(db.Matches
            .ToLinqToDB()
            .SubQueryHint(PostgreSQLHints.ForUpdate)
            .Where(m => m.MatchId == matchId)
            .Select(m => m.MatchId), cancellationToken);
        if (locked.Count == 0)
            return null;
        return await db.Matches.SingleAsync(m => m.MatchId == matchId, cancellationToken);
    }

    private async Task<Match> LoadAssignedMatchAsync(Guid matchId, Guid serverId, bool allowTerminalReplay,
        CancellationToken cancellationToken)
    {
        var match = await LoadMatchForUpdateAsync(matchId, cancellationToken);
        if (match is null)
            throw new MatchmakingException(404, "Match not found.");

        await db.Entry(match).Reference(value => value.Server).LoadAsync(cancellationToken);
        if (match.Server is not { } server || server.ServerId != serverId ||
            (server.Status != GameServerStatus.Running &&
                !(allowTerminalReplay && match.Status is (MatchStatus.Completed or MatchStatus.Cancelled) &&
                    (server.Status is GameServerStatus.Disposing or GameServerStatus.Removed))))
            throw new MatchmakingException(401, "Invalid game server credential for this match.");

        return match;
    }

    private async Task FinalizeMatchAsync(Match match, HashSet<Guid> joined, CancellationToken cancellationToken)
    {
        await db.Entry(match).Collection(value => value.Players).LoadAsync(cancellationToken);
        if (!joined.IsSubsetOf(match.Players.Select(player => player.PlayerId)))
            throw new MatchmakingException(400, "A joined player is outside the match roster.");

        if (match.Status == MatchStatus.Starting)
        {
            var now = DateTime.UtcNow;
            if (now >= match.StartDeadlineAt)
                throw new MatchmakingException(409, "The match start deadline has passed.");

            ApplyDecision(match, joined, now);
            // The server exits on a cancelled decision; schedule its container for cleanup.
            if (match.Status == MatchStatus.Cancelled && match.Server is not null)
                await servers.ScheduleRemoveServerAsync(match.Server.ServerId, InsufficientPlayers, cancellationToken);
        }
        else
        {
            var wasFinalized = match.Status is MatchStatus.InProgress or MatchStatus.Completed
                || (match.Status == MatchStatus.Cancelled && match.CancelReason == InsufficientPlayers);
            // Compare with the roster decided at finalize; late joiners have JoinedAt after StartedAt.
            if (!wasFinalized || !joined.SetEquals(match.Players
                    .Where(player => player.JoinedAt.HasValue &&
                        (match.StartedAt is null || player.JoinedAt <= match.StartedAt))
                    .Select(player => player.PlayerId)))
                throw new MatchmakingException(409, "Match cannot be finalized with this roster.");
        }
    }

    private async Task JoinMatchAsync(Match match, Guid playerId, CancellationToken cancellationToken)
    {
        if (match.Status != MatchStatus.InProgress)
            throw new MatchmakingException(409, "The match is not in progress.");

        var player = await db.Set<MatchingPlayer>()
            .SingleOrDefaultAsync(player => player.MatchId == match.MatchId && player.PlayerId == playerId,
                cancellationToken);
        if (player is null)
            throw new MatchmakingException(404, "Player is not on the match roster.");
        player.Join(DateTime.UtcNow);
    }

    private async Task LeaveMatchAsync(Match match, Guid playerId, string reason, CancellationToken cancellationToken)
    {
        if (match.Status != MatchStatus.InProgress)
            throw new MatchmakingException(409, "The match is not in progress.");

        var player = await db.Set<MatchingPlayer>()
            .SingleOrDefaultAsync(player => player.MatchId == match.MatchId && player.PlayerId == playerId,
                cancellationToken);
        if (player is null)
            throw new MatchmakingException(404, "Player is not on the match roster.");
        if (!player.TryLeave(DateTime.UtcNow, reason))
            throw new MatchmakingException(409, "The player has not joined the match.");
    }

    private async Task CompleteMatchAsync(Match match, JsonElement? results, CancellationToken cancellationToken)
    {
        if (match.Status == MatchStatus.Completed)
        {
            var submitted = results?.GetRawText() ?? "null";
            var sameResults = await db.Database.SqlQueryRaw<bool>($$"""
                SELECT COALESCE("{{nameof(Match.Results)}}", 'null'::jsonb) = CAST({0} AS jsonb) AS "Value"
                FROM "{{nameof(AppDbContext.Matches)}}" WHERE "{{nameof(Match.MatchId)}}" = {1}
                """, submitted, match.MatchId).SingleAsync(cancellationToken);
            if (!sameResults)
                throw new MatchmakingException(409, "The match already has different results.");
        }
        else
        {
            if (match.Status != MatchStatus.InProgress)
                throw new MatchmakingException(409, "The match is not in progress.");

            await db.Entry(match).Collection(value => value.Players).LoadAsync(cancellationToken);
            match.Complete(DateTime.UtcNow, results?.Clone());
        }
        
        if (match.Server is not null)
            await servers.ScheduleRemoveServerAsync(match.Server.ServerId, "match completed", cancellationToken);
    }

    /// <summary>
    /// Force-cancels in-progress matches that no longer have a live game server, releasing the players'
    /// active membership: the server is no longer Running (removed by cleanup, the orphan scan or by hand),
    /// is past its maximum lifetime, or stopped sending heartbeats (crashed or killed without calling /cancel).
    /// Independent of the server cleanup worker: whichever runs first, the match is cancelled.
    /// </summary>
    public async Task<int> CancelMatchesOfLostServersAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var maxAgeCutoff = now - timeouts.ServerMaxLifetime;
        // A new server may not have sent its first heartbeat yet.
        var heartbeatCutoff = now - timeouts.HeartbeatStartupGrace;
        var candidates = await db.Matches.AsNoTracking()
            .Where(match => match.Status == MatchStatus.InProgress)
            .Select(match => new
            {
                match.MatchId,
                ServerId = match.Server == null ? (Guid?)null : match.Server.ServerId,
                Running = match.Server != null && match.Server.Status == GameServerStatus.Running,
                AllocatedAt = match.Server == null ? null : match.Server.AllocatedAt
            })
            .ToListAsync(cancellationToken);

        var cancelled = 0;
        foreach (var candidate in candidates)
        {
            string reason;
            if (!candidate.Running)
                reason = ServerStopped;
            else if (candidate.AllocatedAt < maxAgeCutoff)
                reason = MaxLifetimeExceeded;
            else if (candidate.AllocatedAt < heartbeatCutoff &&
                     await heartbeats.IsHeartbeatLostAsync(candidate.ServerId!.Value, cancellationToken))
                reason = HeartbeatLost;
            else
                continue;

            // Re-check under the lock that the server is still in the state that was judged lost.
            if (!await ForceCancelInProgressAsync(candidate.MatchId, reason,
                    locked => (locked.Server is { Status: GameServerStatus.Running } server &&
                               server.ServerId == candidate.ServerId) == candidate.Running,
                    cancellationToken))
                continue;
            cancelled++;

            // A silent or aged-out server is not going to exit cleanly, so skip the dispose grace period and
            // remove it now (outside the match lock and transaction). On failure it stays Disposing and the
            // ServerCleanup worker removes it after ServerDisposeTimeoutMinutes.
            if (candidate.Running)
            {
                try
                {
                    await servers.ForceRemoveServerAsync(candidate.ServerId!.Value, cancellationToken);
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
                {
                    logger.LogWarning(exception, "Could not remove lost game server {ServerId}; cleanup will retry",
                        candidate.ServerId);
                }
            }
        }
        return cancelled;
    }

    /// <summary>
    /// Force-cancels in-progress matches whose CompleteDeadlineAt has passed without the server reporting
    /// completion ("complete timeout"). Players move to Leave and the server is scheduled for removal.
    /// </summary>
    public async Task<int> CancelMatchesPastCompleteDeadlineAsync(int count, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var due = await db.Matches.AsNoTracking()
            .Where(match => match.Status == MatchStatus.InProgress && match.CompleteDeadlineAt <= now)
            .OrderBy(match => match.CompleteDeadlineAt)
            .Select(match => match.MatchId)
            .Take(count)
            .ToListAsync(cancellationToken);

        var cancelled = 0;
        foreach (var matchId in due)
        {
            if (await ForceCancelInProgressAsync(matchId, CompleteTimeout,
                    locked => locked.CompleteDeadlineAt <= DateTime.UtcNow, cancellationToken))
                cancelled++;
        }
        return cancelled;
    }

    // Locks the match, re-checks that it is still InProgress and that stillApplies holds, then force-cancels it
    // and syncs Redis. Returns false when the match is busy (retried next scan) or no longer qualifies.
    private async Task<bool> ForceCancelInProgressAsync(Guid matchId, string reason, Func<Match, bool> stillApplies,
        CancellationToken cancellationToken)
    {
        await using var matchLock = await tickets.TryLockMatchAsync(matchId, cancellationToken);
        if (matchLock is null)
            return false;
        using var processing = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,
            matchLock.HandleLostToken);
        var token = processing.Token;
        try
        {
            Match match;
            await using (var transaction = await db.Database.BeginTransactionAsync(token))
            {
                if (await LoadMatchForUpdateAsync(matchId, token) is not { Status: MatchStatus.InProgress } locked)
                    return false;
                await db.Entry(locked).Reference(value => value.Server).LoadAsync(token);
                if (!stillApplies(locked))
                    return false;
                await ForceCancelMatchAsync(locked, reason, token);
                await db.SaveChangesAsync(token);
                await transaction.CommitAsync(token);
                match = locked;
            }
            await tickets.SyncStaleMatchAsync(match, token);
            return true;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    private async Task ForceCancelMatchAsync(Match match, string reason, CancellationToken cancellationToken)
    {
        // A retry after a committed cancel is a no-op; a completed match keeps its results.
        if (match.Status == MatchStatus.Cancelled)
            return;
        if (match.Status == MatchStatus.Completed)
            throw new MatchmakingException(409, "The match has already completed.");

        await db.Entry(match).Collection(value => value.Players).LoadAsync(cancellationToken);
        match.ForceCancel(DateTime.UtcNow, reason);
        if (match.Server is { Status: GameServerStatus.Running } server)
            await servers.ScheduleRemoveServerAsync(server.ServerId, $"match cancelled: {reason}", cancellationToken);
    }

    private void ApplyDecision(Match match, IReadOnlySet<Guid> joined, DateTime now)
    {
        var canContinue = matchStartPolicy.Decision(match, joined);
        if (canContinue)
        {
            var maxDuration = matchmakingOptions.Queues.TryGetValue(match.QueueId, out var rules)
                ? rules.MaxMatchDurationSeconds
                : 0;
            match.Start(now, maxDuration > 0 ? now.AddSeconds(maxDuration) : null);
        }
        else
            match.Cancel(now, InsufficientPlayers);

        foreach (var player in match.Players)
        {
            var hasJoined = joined.Contains(player.PlayerId);
            player.JoinedAt = hasJoined ? now : null;
            if (canContinue)
            {
                // Players who missed finalize stay Pending: their tickets keep working and the
                // game server may still admit them later (POST /matches/{id}/players/{playerId}/join).
                player.Status = hasJoined ? MatchingPlayerStatus.Joined : MatchingPlayerStatus.Pending;
                player.LeftAt = null;
                player.LeaveReason = null;
            }
            else
            {
                player.Status = MatchingPlayerStatus.Leave;
                player.LeftAt = now;
                player.LeaveReason = hasJoined ? MatchCanceled : NotJoined;
            }
        }
    }
}

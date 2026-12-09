using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Service.GameServerModule.Models;
using Service.GameServerModule.Services;
using Service.MatchmakingModule.Models;

namespace Service.MatchmakingModule.Services;

public sealed class MatchLifecycleService(
    AppDbContext db,
    GameServerManager servers,
    IMatchmakingStore tickets,
    IMatchStart matchStart)
{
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

    private async Task<Match> LoadAssignedMatchAsync(Guid matchId, Guid serverId, bool allowTerminalReplay,
        CancellationToken cancellationToken)
    {
        var matches = await db.Matches
            .FromSqlInterpolated($"""SELECT * FROM "Matches" WHERE "MatchId" = {matchId} FOR UPDATE""")
            .ToListAsync(cancellationToken);
        var match = matches.SingleOrDefault();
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
            var sameResults = await db.Database.SqlQuery<bool>($"""
                SELECT COALESCE("Results", 'null'::jsonb) = CAST({submitted} AS jsonb) AS "Value"
                FROM "Matches" WHERE "MatchId" = {match.MatchId}
                """).SingleAsync(cancellationToken);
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
        var canContinue = matchStart.Decision(match, joined);
        if (canContinue)
            match.Start(now);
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

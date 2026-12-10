using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Service.MatchmakingModule.Models;
using Service.MatchmakingModule.Types;
using StackExchange.Redis;

namespace Service.MatchmakingModule.Services;

public sealed class MatchmakingException(int statusCode, string message) : ServiceException(statusCode, message);

public class QueueRules
{
    public int GroupSize { get; set; } = 4;
    public int ScanSize { get; set; } = 100;
    public int TicketTtlSeconds { get; set; } = 60;
    public int ConfirmationTimeoutSeconds { get; set; } = 30;
    public int AllocationTimeoutSeconds { get; set; } = 60;
    public int FinalizeGraceSeconds { get; set; } = 15;
    public int MinPlayersToStart { get; set; } = 1;
    // Longest a match may stay InProgress before it is cancelled ("complete timeout"); 0 = no limit
    // (the server's maximum lifetime still applies).
    public int MaxMatchDurationSeconds { get; set; } = 0;

    public DateTimeOffset JoinDeadline(DateTimeOffset readyAt, DateTimeOffset finalizeDeadline)
    {
        var grace = Math.Min(FinalizeGraceSeconds, Math.Max(0, (finalizeDeadline - readyAt).TotalSeconds / 2));
        return finalizeDeadline.AddSeconds(-grace);
    }
}

public class MatchmakingServiceOptions
{
    public int ConfirmDeadlineBatchSize { get; set; } = 100;
    public int StartBatchSize { get; set; } = 100;
    public Dictionary<string, QueueRules> Queues { get; set; } = new();

    public void Validate()
    {
        if (ConfirmDeadlineBatchSize < 1)
            throw new InvalidOperationException("Matchmaking confirmation deadline batch size must be positive.");
        if (StartBatchSize < 1)
            throw new InvalidOperationException("Matchmaking start batch size must be positive.");

        foreach (var (queue, rules) in Queues)
        {
            if (rules.GroupSize < 1 || rules.ScanSize < rules.GroupSize
                || rules.TicketTtlSeconds < 1 || rules.ConfirmationTimeoutSeconds < 1 || rules.AllocationTimeoutSeconds < 1
                || rules.FinalizeGraceSeconds < 1 || rules.MinPlayersToStart < 1 || rules.MinPlayersToStart > rules.GroupSize
                || rules.MaxMatchDurationSeconds < 0)
                throw new InvalidOperationException($"Invalid matchmaking rules for queue '{queue}'. Set positive lifetimes, MaxMatchDurationSeconds >= 0 and 1 <= MinPlayersToStart <= GroupSize <= ScanSize.");
        }
    }
}

public sealed class MatchmakingService(
    IMatchmakingStore tickets,
    IQueueSelector queueSelector,
    IMatchmaking matchmaking,
    MatchmakingServiceOptions options,
    TimeoutOptions timeouts,
    AppDbContext db,
    ILogger<MatchmakingService> logger)
{
    public async Task ScanConfirmationDeadlinesAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> dueMatches;
        try
        {
            dueMatches = await tickets.PeekDueConfirmationDeadlinesAsync(
                options.ConfirmDeadlineBatchSize, cancellationToken);
        }
        catch (RedisException exception)
        {
            logger.LogWarning(exception, "Could not read matchmaking confirmation deadlines");
            return;
        }

        foreach (var matchId in dueMatches)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await tickets.CancelExpiredConfirmationAsync(matchId, cancellationToken);
            }
            catch (RedisException exception)
            {
                logger.LogWarning(exception, "Could not process confirmation deadline for match {MatchId}", matchId);
            }
        }
    }

    public async Task ScanQueueAsync(CancellationToken cancellationToken)
    {
        foreach (var (queue, rules) in options.Queues)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var lockLost = CancellationToken.None;
            try
            {
                await using var queueLock = await tickets.TryLockQueueAsync(queue, cancellationToken);
                if (queueLock is null)
                    continue;

                lockLost = queueLock.HandleLostToken;
                using var scanCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lockLost);
                var scanToken = scanCancellation.Token;
                scanToken.ThrowIfCancellationRequested();
                var batch = await tickets.PeekTicketAsync(queue, rules.ScanSize, scanToken);
                foreach (var group in matchmaking.Match(batch, rules.GroupSize))
                {
                    scanToken.ThrowIfCancellationRequested();
                    await tickets.InitialMatchAsync(queue, rules, group, scanToken);
                }
            }
            catch (OperationCanceledException) when (lockLost.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning("Matchmaking queue lock was lost for queue {Queue}", queue);
            }
            catch (RedisException exception)
            {
                logger.LogWarning(exception, "Matchmaking scan failed for queue {Queue}", queue);
            }
        }
    }

    public async Task<Guid> EnqueueAsync(Guid playerId, Dictionary<string, string>? matchData, CancellationToken cancellationToken)
    {
        if (matchData is null || matchData.Count > 32 || matchData.Any(field => field.Key.Length is < 1 or > 80
                || field.Value is null || field.Value.Length > 1024))
            throw new MatchmakingException(400, "Invalid matchmaking data.");

        await EnsureNoActiveMatchAsync(playerId, cancellationToken);
        var queue = await queueSelector.SelectQueueAsync(matchData, cancellationToken);
        if (!options.Queues.TryGetValue(queue, out var rules))
            throw new MatchmakingException(400, "Unknown matchmaking queue.");

        var ticketId = Guid.CreateVersion7();
        if (!await tickets.TryEnqueueTicketAsync(ticketId, playerId, queue, matchData,
                TimeSpan.FromSeconds(rules.TicketTtlSeconds), cancellationToken))
            throw new MatchmakingException(409, "Matchmaking ticket already exists.");

        return ticketId;
    }
    
    // A player still Pending/Joined in a match would make any new match fail to persist
    // (IX_MatchingPlayer_ActivePlayerId), timing it out for everyone in it.
    private async Task EnsureNoActiveMatchAsync(Guid playerId, CancellationToken cancellationToken)
    {
        if (await db.Set<MatchingPlayer>().AnyAsync(member => member.PlayerId == playerId &&
                (member.Status == MatchingPlayerStatus.Pending || member.Status == MatchingPlayerStatus.Joined),
                cancellationToken))
            throw new MatchmakingException(409, "The player is still in an active match. Rejoin or leave it first.");
    }

    public async Task ConfirmTicketAsync(Guid playerId, Guid ticketId, CancellationToken cancellationToken)
    {
        var ticket = await GetOwnedTicketAsync(playerId, ticketId, cancellationToken);
        if (ticket.Status == "confirmed")
            return;

        if (ticket.Status != "matched" || !options.Queues.TryGetValue(ticket.QueueId, out var rules)
            || !await tickets.ConfirmTicketAsync(ticket, rules, cancellationToken))
            throw new MatchmakingException(409, "Ticket cannot be confirmed.");
    }

    public async Task CancelTicketAsync(Guid playerId, Guid ticketId, CancellationToken cancellationToken)
    {
        var ticket = await GetOwnedTicketAsync(playerId, ticketId, cancellationToken);
        if (ticket.Status == "enqueued")
        {
            await using var queueLock = await tickets.TryLockQueueAsync(
                ticket.QueueId, cancellationToken, timeouts.QueueLockTimeout);
            if (queueLock is null)
                throw new MatchmakingException(503, "Matchmaking queue is busy. Retry cancellation.");

            var lockLost = queueLock.HandleLostToken;
            using var lockedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lockLost);
            try
            {
                ticket = await GetOwnedTicketAsync(playerId, ticketId, lockedCancellation.Token);
                if (ticket.Status == "enqueued")
                {
                    await CancelEligibleTicketAsync(ticket, lockedCancellation.Token);
                    return;
                }
            }
            catch (OperationCanceledException) when (lockLost.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw new MatchmakingException(503, "Matchmaking queue lock was lost. Retry cancellation.");
            }
        }

        if (ticket.Status != "matched")
            throw new MatchmakingException(409, "Ticket cannot be canceled.");

        await CancelEligibleTicketAsync(ticket, cancellationToken);
    }

    private async Task CancelEligibleTicketAsync(TicketRecord ticket, CancellationToken cancellationToken)
    {
        if (!await tickets.CancelTicketAsync(ticket, cancellationToken))
            throw new MatchmakingException(409, "Ticket cannot be canceled.");
    }

    public async Task<MatchmakingTicket> PollTicketAsync(
        Guid playerId, Guid ticketId, ConnectionTokenService tokens, CancellationToken cancellationToken)
    {
        var ticket = await GetOwnedTicketAsync(playerId, ticketId, cancellationToken);

        if (ticket.MatchId is not { } matchId
            || await tickets.GetMatchAsync(matchId, cancellationToken) is not { } match)
            return new MatchmakingTicket(ticket, null);

        var confirmed = ticket.Status == "confirmed";
        string? connectToken = null;
        if (confirmed && match is { GameServerIp: not null, GameServerPort: not null })
        {
            // Starting: tokens are valid only inside the join window (a Starting match always carries joinDeadlineAt).
            if (match is { Status: RedisMatchStatus.Starting, JoinDeadlineAt: { } joinDeadline })
            {
                var cutoff = DateTimeOffset.FromUnixTimeMilliseconds(joinDeadline);
                if (cutoff.ToUnixTimeSeconds() > DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                    connectToken = tokens.CreateToken(playerId.ToString(), matchId.ToString(), cutoff);
            }
            // InProgress: a roster player may still late-join. The game server's late-join policy and the
            // join callback decide; players who already joined or left are rejected there.
            else if (match.Status == RedisMatchStatus.InProgress)
                connectToken = tokens.CreateToken(playerId.ToString(), matchId.ToString());
        }

        return new MatchmakingTicket(ticket, new MatchInfo(match, connectToken, includeServer: confirmed));
    }

    private async Task<TicketRecord> GetOwnedTicketAsync(
        Guid playerId, Guid ticketId, CancellationToken cancellationToken)
    {
        var ticket = await tickets.GetTicketAsync(ticketId, cancellationToken);
        if (ticket is null || ticket.PlayerId != playerId)
            throw new MatchmakingException(404, "Matchmaking ticket not found.");

        return ticket;
    }
}

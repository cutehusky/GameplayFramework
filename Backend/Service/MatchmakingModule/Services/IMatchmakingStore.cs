using Medallion.Threading;
using Service.MatchmakingModule.Models;
using Service.MatchmakingModule.Types;

namespace Service.MatchmakingModule.Services;

public interface IMatchmakingStore
{
    Task<bool> TryEnqueueTicketAsync(
        Guid ticketId, 
        Guid playerId, 
        string queue, 
        Dictionary<string, string> matchData,
        TimeSpan lifetime, CancellationToken cancellationToken);

    Task<TicketRecord?> GetTicketAsync(Guid ticketId, CancellationToken cancellationToken);
    Task<MatchRecord?> GetMatchAsync(Guid ticketMatchId, CancellationToken cancellationToken);
    Task<bool> ConfirmTicketAsync(TicketRecord ticket, QueueRules rules, CancellationToken cancellationToken);
    Task<bool> CancelTicketAsync(TicketRecord ticket, CancellationToken cancellationToken);
    Task<IReadOnlyList<Guid>> PeekDueConfirmationDeadlinesAsync(int count, CancellationToken cancellationToken);
    Task<bool> CancelExpiredConfirmationAsync(Guid matchId, CancellationToken cancellationToken);
    Task<IReadOnlyList<Guid>> PeekStartingMatchesAsync(int count, CancellationToken cancellationToken);
    Task<IReadOnlyList<Guid>> PeekDueStartDeadlinesAsync(int count, CancellationToken cancellationToken);
    Task CancelExpiredStartAsync(Guid matchId, CancellationToken cancellationToken);
    Task SyncStaleMatchAsync(Match match, CancellationToken cancellationToken);
    Task<IReadOnlyList<TicketRecord>> GetMatchTicketsAsync(Guid matchId, CancellationToken cancellationToken);
    Task PublishStartingMatchAsync(
        Guid matchId, string address, int port, long deadline, long joinDeadline, CancellationToken cancellationToken);
    Task RemoveStaleStartEntryAsync(Guid matchId, CancellationToken cancellationToken);
    ValueTask<IDistributedSynchronizationHandle?> TryLockMatchAsync(Guid matchId, CancellationToken cancellationToken);
    ValueTask<IDistributedSynchronizationHandle?> TryLockQueueAsync(
        string queue, CancellationToken cancellationToken, TimeSpan timeout = default);
    Task<IReadOnlyList<TicketRecord>> PeekTicketAsync(
        string queue, int count, CancellationToken cancellationToken);
    Task<bool> InitialMatchAsync(
        string queue, QueueRules rules, IReadOnlyList<TicketRecord> group,
        CancellationToken cancellationToken);
}

using Cysharp.Threading.Tasks;

using System;
using System.Threading;

namespace Frameworks.Scripts.Core.Networks
{
    public interface IMatchmakingService
    {
        bool IsMatchmaking { get; }
        // Ticket of the active search, once the backend has accepted it.
        Guid? CurrentTicketId { get; }
        UniTask<ServerInfo> StartMatch<T>(T matchData, CancellationToken cancellationToken = default) where T : struct;
        // Stops the active search and cancels its ticket.
        UniTask CancelMatchmakingAsync();
        // Cancels a specific ticket on the backend; stops the active search too if it owns that ticket.
        UniTask CancelTicketAsync(Guid ticketId, CancellationToken cancellationToken = default);
        // Ticket of the last search that produced a server, kept (also on disk) for rejoining that match.
        Guid? LastMatchedTicketId { get; }
        // Fetches a fresh connection token for the last matched ticket. Fails once the match is cancelled or ended.
        UniTask<ServerInfo> RejoinAsync(CancellationToken cancellationToken = default);
        // Checks the ticket saved by a previous app session once. Returns the server if the ticket still exists
        // and has game server IP/port/token; returns null otherwise (and forgets tickets that are gone).
        UniTask<ServerInfo?> TryRejoinSavedMatchAsync(CancellationToken cancellationToken = default);
        // Forgets the last matched ticket, in memory and on disk.
        void ClearLastMatchedTicket();
    }
}

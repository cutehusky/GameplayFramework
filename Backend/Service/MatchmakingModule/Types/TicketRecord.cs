namespace Service.MatchmakingModule.Types;

public record TicketRecord(
    Guid Id, 
    Guid PlayerId, 
    string QueueId, 
    Dictionary<string, string> MatchData,
    string Status, // enqueued, matched, cancel, confirmed
    
    long EnqueuedAt, 
    
    Guid? MatchId, 
    long? MatchedAt,
    
    long? ConfirmedAt, 
    
    long? CancelledAt,
    string? CancelReason
);
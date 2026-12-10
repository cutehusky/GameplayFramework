namespace Service.MatchmakingModule.Services;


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
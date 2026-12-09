namespace Service.MatchmakingModule.Types;



[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<RedisMatchStatus>))]
public enum RedisMatchStatus
{
    Waiting,
    Ready,
    Starting,
    InProgress,
    Completed,
    Cancelled
}

public record MatchRecord(
    Guid Id, 
    string QueueId, 
    long CreatedAt, 
    [property: System.Text.Json.Serialization.JsonPropertyName("confirmDeadline")] 
    long? ConfirmDeadlineAt,
    
    long? ReadyAt,
    long? StartDeadlineAt, 
    
    long? StartedAt,
    long? CompleteDeadlineAt,
    
    long? CompletedAt,
    RedisMatchStatus Status, 
    
    long? CancelledAt,
    string? CancelReason,
    
    string ? GameServerIp,
    string ? GameServerPort)
{
    public long? JoinDeadlineAt { get; init; }
}

using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Service.GameServerModule.Models;

namespace Service.MatchmakingModule.Models;


public enum MatchStatus
{
    Ready,
    Starting,
    InProgress,
    Completed,
    Cancelled,
}

public class Match
{
    [Key]
    public Guid MatchId { get; set; }

    public required MatchStatus Status { get; set; } = MatchStatus.Starting;
    
    // Status = Ready: the match is waiting for players to join.
    public string QueueId { get; set; } = "default";
    public int GroupSize { get; set; }
    public int MinPlayers { get; set; }
    public required DateTime ReadyAt { get; set; } = DateTime.UtcNow;
    public required DateTime StartDeadlineAt { get; set; }
    [Column(TypeName = "jsonb")]
    public Dictionary<string, string> MatchData { get; set; } = new();
    
    
    // Status = InProgress: the match is running on the server. The match will be automatically cancelled if the server does not report completion before CompleteDeadlineAt.
    public DateTime? StartedAt { get; set; }
    public DateTime? CompleteDeadlineAt { get; set; }
    
    // Status = Completed: the match has completed successfully and the results are available.
    public DateTime? CompletedAt { get; set; }
    [Column(TypeName = "jsonb")]
    public System.Text.Json.JsonElement? Results { get; set; }
    
    // Status = Cancelled: the match has been cancelled due to a timeout or an error.
    public DateTime? CancelledAt { get; set; }
    public string? CancelReason { get; set; }
    
    
    public List<MatchingPlayer> Players { get; set; } = new();
    
    
    public GameServer? Server { get; set; }
    
    
    public void Starting()
    {
        if (Status != MatchStatus.Ready)
            throw new InvalidOperationException("Match can only be started from Initial state.");
        Status = MatchStatus.Starting;
    }
    
    public void Complete(DateTime now, System.Text.Json.JsonElement? results)
    {
        if (Status != MatchStatus.InProgress)
            throw new InvalidOperationException("Match can only be completed from InProgress state.");
        Status = MatchStatus.Completed;
        CompletedAt = now;
        Results = results;
        foreach (var player in Players.Where(player => player.Status != MatchingPlayerStatus.Leave))
        {
            // Pending players never joined; release them too so they can matchmake again.
            var reason = player.Status == MatchingPlayerStatus.Joined ? "match completed" : "not joined game server";
            player.Status = MatchingPlayerStatus.Leave;
            player.LeftAt = now;
            player.LeaveReason = reason;
        }
    }
    
    public void Start(DateTime now, DateTime? completeDeadline = null)
    {
        if (now > StartDeadlineAt)
            throw new InvalidOperationException("Match cannot be started after the starting deadline.");
        if (Status != MatchStatus.Starting)
            throw new InvalidOperationException("Match can only be started from Starting state.");
        if (Server is not { Status: GameServerStatus.Running })
            throw new InvalidOperationException("Match cannot be started without an allocated server.");
        Status = MatchStatus.InProgress;
        StartedAt = now;
        CompleteDeadlineAt = completeDeadline;
    }

    public void Cancel(DateTime now, string reason)
    {
        if (Status is MatchStatus.InProgress or MatchStatus.Completed)
            throw new InvalidOperationException("A running or completed match cannot be cancelled.");
        Status = MatchStatus.Cancelled;
        CancelledAt = now;
        CancelReason = reason;
    }
    
    // Server-initiated abort (crash, unexpected exit, unrecoverable error). Unlike Cancel, this also ends a running match.
    public void ForceCancel(DateTime now, string reason)
    {
        if (Status == MatchStatus.Completed)
            throw new InvalidOperationException("A completed match cannot be cancelled.");
        Status = MatchStatus.Cancelled;
        CancelledAt = now;
        CancelReason = reason;
        foreach (var player in Players.Where(player => player.Status != MatchingPlayerStatus.Leave))
        {
            player.Status = MatchingPlayerStatus.Leave;
            player.LeftAt = now;
            player.LeaveReason = reason;
        }
    }

    public void AddMember(Guid playerId, IReadOnlyDictionary<string, string> matchData)
    {
        Players.Add(new MatchingPlayer
        {
            Match = this,
            MatchId = MatchId,
            PlayerId = playerId,
            MatchData = new Dictionary<string, string>(matchData),
        });
    }
}

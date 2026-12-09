using System.ComponentModel.DataAnnotations.Schema;
using Service.PlayerModule.Models;

namespace Service.MatchmakingModule.Models;

public enum MatchingPlayerStatus
{
    Pending, 
    Joined, 
    Leave
}

public class MatchingPlayer
{
    public DateTime? LeftAt { get; set; }
    public string? LeaveReason { get; set; }
    
    public DateTime? JoinedAt { get; set; }
    public MatchingPlayerStatus Status { get; set; }
    
    [Column(TypeName = "jsonb")]
    public Dictionary<string, string> MatchData { get; set; } = new();

    public Guid MatchId { get; set; }
    public Match Match { get; set; } = null!;

    public Guid PlayerId { get; set; }
    public Player Player { get; set; } = null!;

    // Pending (late join) or Leave (rejoin) -> Joined. Callers check that the match is in progress.
    public void Join(DateTime joinedAt)
    {
        if (Status == MatchingPlayerStatus.Joined)
            return;

        Status = MatchingPlayerStatus.Joined;
        // Keep the first join time: finalize replays compare it with the match start time.
        JoinedAt ??= joinedAt;
        LeftAt = null;
        LeaveReason = null;
    }

    public bool TryLeave(DateTime leftAt, string reason)
    {
        if (Status == MatchingPlayerStatus.Leave)
            return true;
        if (Status != MatchingPlayerStatus.Joined)
            return false;

        Status = MatchingPlayerStatus.Leave;
        LeftAt = leftAt;
        LeaveReason = reason;
        return true;
    }
}

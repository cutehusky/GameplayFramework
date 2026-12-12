using System.ComponentModel.DataAnnotations;
using Service.MatchmakingModule.Models;

namespace Service.GameServerModule.Models;

public enum GameServerStatus
{
    Pending,
    Running,
    Disposing,
    Removed,
}

public enum ContainerRuntime {
    Docker,
    K8S
}

public class GameServer
{
    [Key]
    public required Guid ServerId { get; set; }
    public Guid? MatchId { get; set; }
    public Match Match { get; set; } = null!;
    
    public required DateTime InitializedAt { get; set; }
    
    public string? ContainerId { get; set; }
    public string? CallbackKeyHash { get; set; }
    public string? IpAddress { get; set; }
    public int? Port { get; set; }
    
    public required Dictionary<string, string> MatchData { get; set; } = new();
    
    public GameServerStatus Status { get; set; } = GameServerStatus.Pending;
    public DateTime? AllocatedAt { get; set; }
    public DateTime? DisposedAt { get; set; }
    public DateTime? RemovedAt { get; set; }
    // Why the server was stopped; the first reason recorded wins.
    public string? StopReason { get; set; }
    public required ContainerRuntime Runtime { get; set; }
}

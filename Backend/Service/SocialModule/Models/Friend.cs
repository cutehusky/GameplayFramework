using System.ComponentModel.DataAnnotations;
using Service.PlayerModule.Models;

namespace Service.SocialModule.Models;

public class Friend
{
    public required Guid PlayerId { get; set; }
    public Player Player { get; set; } = null!;
    
    public required Guid FriendId { get; set; }
    public Player FriendPlayer { get; set; } = null!;
    
    public required DateTime CreatedAt { get; set; }
    
    public required Guid FromRequestId { get; set; }
    public FriendRequest FromRequest { get; set; } = null!;

    // Private notes: PlayerNote is written and seen only by PlayerId (about FriendId),
    // FriendNote only by FriendId (about PlayerId). See FriendService.SetFriendNoteAsync.
    [MaxLength(FriendLimits.NoteMaxLength)]
    public string? PlayerNote { get; set; }
    [MaxLength(FriendLimits.NoteMaxLength)]
    public string? FriendNote { get; set; }
}

public static class FriendLimits
{
    public const int RequestMessageMaxLength = 200;
    public const int NoteMaxLength = 200;
}

public class BlacklistEntry
{
    public required Guid PlayerId { get; set; }
    public Player Player { get; set; } = null!;
    
    public required Guid BlockedPlayerId { get; set; }
    public Player BlockedPlayer { get; set; } = null!;
    
    public required DateTime CreatedAt { get; set; }
}

public class FriendRequest
{
    [Key]
    public required Guid Id { get; set; }
    public required Guid RequesterId { get; set; }
    public Player Requester { get; set; } = null!;
    
    public required Guid ReceiverId { get; set; }
    public Player Receiver { get; set; } = null!;
    
    public required DateTime CreatedAt { get; set; }
    // Optional text from the requester, shown to the receiver.
    [MaxLength(FriendLimits.RequestMessageMaxLength)]
    public string? Message { get; set; }
    public DateTime? AcceptedAt { get; set; }
    public DateTime? RejectedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
}
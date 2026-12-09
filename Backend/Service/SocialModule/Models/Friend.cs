using System.ComponentModel.DataAnnotations;
using Service.PlayerModule.Models;

namespace Service.SocialModule.Models;

public class Friend
{
    public required Guid PlayerId { get; set; }
    public required Player Player { get; set; }
    
    public required Guid FriendId { get; set; }
    public required Player FriendPlayer { get; set; }
    
    public required DateTime CreatedAt { get; set; }
    
    public required Guid FromRequestId { get; set; }
    public required FriendRequest FromRequest { get; set; }
}

public class FriendRequest
{
    [Key]
    public required Guid Id { get; set; }
    public required Guid RequesterId { get; set; }
    public required Player Requester { get; set; }
    
    public required Guid ReceiverId { get; set; }
    public required Player Receiver { get; set; }
    
    public required DateTime CreatedAt { get; set; }
}
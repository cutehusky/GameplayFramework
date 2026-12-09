using Service.PlayerModule.Models;

namespace Service.ChatModule.Models;

public class Message
{
    public Guid Id { get; set; }
    public required string Content { get; set; }
    public DateTime Timestamp { get; set; }
    
    public Guid SenderId { get; set; }
    public required Player Sender { get; set; }
    
    public Guid ReceiverId { get; set; }
    public required Player Receiver { get; set; }
    
    
    public Guid RoomId { get; set; }
    public required ChatRoom Room { get; set; }
}
using System.ComponentModel.DataAnnotations;
using Service.PlayerModule.Models;

namespace Service.ChatModule.Models;

public enum MessageType
{
    User,
    System,
}

public enum MessageContentType
{
    Text,
}

public class Message
{
    [Key]
    public Guid Id { get; set; }
    
    // Monotonically increasing within a room.
    public int SeqId { get; set; }

    public required MessageType Type { get; set; }
    public required MessageContentType ContentType { get; set; }
    
    [MaxLength(ChatModelLimits.MessageMaxLength)]
    public required string Content { get; set; }
    public DateTime Timestamp { get; set; }
    
    public Guid? SenderId { get; set; }
    public Player? Sender { get; set; }
    
    public Guid? RoomId { get; set; }
    public ChatRoom? Room { get; set; }
    
    public DateTime? DeletedAt { get; set; }
    
    public DateTime? EditedAt { get; set; }
}

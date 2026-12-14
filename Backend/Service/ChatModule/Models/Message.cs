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
    public long SeqId { get; set; }
    // Latest edit or deletion in this room. New messages start at zero.
    public long MutationSeqId { get; set; }

    public required MessageType Type { get; set; }
    public required MessageContentType ContentType { get; set; }
    
    public Guid? ReplyToMessageId { get; set; }
    public Message? ReplyToMessage { get; set; }
    
    [MaxLength(ChatModelLimits.MessageMaxLength)]
    public required string Content { get; set; }
    public DateTime Timestamp { get; set; }
    
    public Guid? SenderId { get; set; }
    public Player? Sender { get; set; }
    
    public Guid RoomId { get; set; }
    public ChatRoom Room { get; set; } = null!;
    
    public DateTime? DeletedAt { get; set; }
    
    public DateTime? EditedAt { get; set; }
    
    public IList<MessageReaction> Reactions { get; set; } = new List<MessageReaction>();
}

public class MessageReaction
{
    [Key]
    public Guid Id { get; set; }
    
    // Latest add or removal in this room. Zero predates sequence tracking.
    public long MutationSeqId { get; set; }
    public DateTime? DeletedAt { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    [MaxLength(64)]
    public required string Emoji { get; set; }
    
    public required Guid MessageId { get; set; }
    public Message Message { get; set; } = null!;
    
    public required Guid PlayerId { get; set; }
    public Player Player { get; set; } = null!;
}

public class MessageReport
{
    [Key]
    public Guid Id { get; set; }
    
    public required Guid MessageId { get; set; }
    public Message Message { get; set; } = null!;
    
    public required Guid ReporterId { get; set; }
    public Player Reporter { get; set; } = null!;
    
    [MaxLength(ChatModelLimits.ReportReasonMaxLength)]
    public required string Reason { get; set; }
    
    public DateTime Timestamp { get; set; }
}
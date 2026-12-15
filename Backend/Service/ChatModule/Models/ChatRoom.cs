using System.ComponentModel.DataAnnotations;
using Service.PlayerModule.Models;
using Service.SocialModule.Models;

namespace Service.ChatModule.Models;

public enum ChatRoomType
{
    DirectMessage,
    Group
}

// A direct message room has PlayerId1 and PlayerId2 (PlayerId1 is the smaller ID); a group room has GroupId.
public class ChatRoom 
{
    public Guid Id { get; set; }
    
    public Guid? PlayerId1 { get; set; }
    public Player? Player1 { get; set; }
    public Guid? PlayerId2 { get; set; }
    public Player? Player2 { get; set; }
    
    public required ChatRoomType Type { get; set; }
    
    public List<Message> Messages { get; set; } = [];
    
    public Guid? GroupId { get; set; }
    public Group? Group { get; set; }
    
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    // When the newest message was sent (CreatedAt until then); rooms are listed by it.
    public DateTime LastActivityAt { get; set; } = DateTime.UtcNow;
    public long LastMessageMutationSeqId { get; set; }
    public long LastReactionMutationSeqId { get; set; }
    public long LastMessageSeqId { get; set; } = 0;
    // Blocking a direct chat disables writes but preserves access to history.
    public DateTime? DeactivatedAt { get; set; }
    // A deleted room retains its history but is no longer visible to players.
    public DateTime? DeletedAt { get; set; }
}

public class ChatRoomMemberLastSeen
{
    public Guid RoomId { get; set; }
    public ChatRoom ChatRoom { get; set; } = null!;
    
    public Guid PlayerId { get; set; }
    public Player Player { get; set; } = null!;
    
    public DateTime LastSeenAt { get; set; } = DateTime.UtcNow;
    public long LastSeenMessageSeqId { get; set; } = 0;
}
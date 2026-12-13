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
// DeactivatedAt is set while the two players of a direct room block each other: the history stays readable
// but nobody can post.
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
    public DateTime? DeactivatedAt { get; set; }
}
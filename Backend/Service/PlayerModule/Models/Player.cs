using Service.ChatModule.Models;
using Service.SocialModule.Models;

namespace Service.PlayerModule.Models;


public class Player
{
    public Guid Id { get; set; }
    public required string AuthId { get; set; }
    public required string Name { get; set; }
    
    public List<GroupMember> GroupMemberships { get; set; } = new();
    
    public required PlayerStatus Status { get; set; } = PlayerStatus.Active;
    public List<ChatRoom> ChatRooms { get; set; } = new();
}

public enum PlayerStatus
{
    Active,
    Banned,
}
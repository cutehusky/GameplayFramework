using Service.ChatModule.Models;
using Service.SocialModule.Models;

namespace Service.PlayerModule.Models;


public class Player
{
    public Guid Id { get; set; }
    public required string AuthId { get; set; }
    public required string Name { get; set; }
    public Guid? GroupId { get; set; }
    public Group? Group { get; set; }
    
    public List<ChatRoom> ChatRooms { get; set; } = new();
}
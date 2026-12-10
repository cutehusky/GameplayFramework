using Service.PlayerModule.Models;
using Service.SocialModule.Models;

namespace Service.ChatModule.Models;

public class ChatRoom 
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public List<Player> Participants { get; set; } = [];
    public List<Message> Messages { get; set; } = [];
    
    public Group? Group;
}
using Service.PlayerModule.Models;

namespace Service.SocialModule.Models;

public class Group
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public List<Player> Members { get; set; } = [];
}
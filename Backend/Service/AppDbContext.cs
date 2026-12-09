using Microsoft.EntityFrameworkCore;
using Service.ChatModule.Models;
using Service.GameServerModule.Models;
using Service.PlayerModule.Models;
using Service.MatchmakingModule.Models;
using Service.SocialModule.Models;

namespace Service;

public class AppDbContext(
    DbContextOptions<AppDbContext> options
) : DbContext(options)
{
    public DbSet<Player> Players => Set<Player>();
    public DbSet<Group> Groups => Set<Group>();
    public DbSet<ChatRoom> ChatRooms => Set<ChatRoom>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<GameServer> GameServers => Set<GameServer>();
    public DbSet<Match> Matches => Set<Match>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.ApplyConfigurationsFromAssembly(
            typeof(AppDbContext).Assembly
        );
        
        builder.Entity<Friend>()
            .HasOne(f => f.Player)
            .WithMany()
            .HasForeignKey(f => f.PlayerId);
        builder.Entity<Friend>()
            .HasOne(f => f.FriendPlayer)
            .WithMany()
            .HasForeignKey(f => f.FriendId);
        
        builder.Entity<Player>()
            .HasAlternateKey(p => p.AuthId);
        
        builder.Entity<Friend>()
            .HasKey(f => new { f.PlayerId, f.FriendId });
        
        builder.Entity<Group>()
            .HasMany(g => g.Members)
            .WithOne(u => u.Group)
            .HasForeignKey(u => u.GroupId);
        
        builder.Entity<ChatRoom>()
            .HasMany(c => c.Participants)
            .WithMany(p => p.ChatRooms);
        
        builder.Entity<Message>().HasOne(m => m.Sender).WithMany().HasForeignKey(m => m.SenderId);
        builder.Entity<Message>().HasOne(m => m.Receiver).WithMany().HasForeignKey(m => m.ReceiverId);
        builder.Entity<Message>().HasOne(m => m.Room).WithMany(r => r.Messages).HasForeignKey(m => m.RoomId);
        
        
        
        builder.Entity<MatchingPlayer>()
            .HasOne(p => p.Player)
            .WithMany()
            .HasForeignKey(p => p.PlayerId);
        builder.Entity<MatchingPlayer>()
            .HasOne(p => p.Match)
            .WithMany(m => m.Players)
            .HasForeignKey(p => p.MatchId);
        builder.Entity<MatchingPlayer>()
            .HasKey(p => new { p.MatchId, p.PlayerId });
        builder.Entity<MatchingPlayer>().HasIndex(p => p.PlayerId, "IX_MatchingPlayer_ActivePlayerId")
            .IsUnique().HasFilter("\"Status\" IN (0, 1)");
        builder.Entity<Match>().HasIndex(m => new { Queue = m.QueueId, m.Status });
        
        
        builder.Entity<GameServer>()
            .HasOne(s => s.Match)
            .WithOne(m => m.Server)
            .HasForeignKey<GameServer>(s => s.MatchId);
        builder.Entity<GameServer>().HasIndex(s => s.MatchId).IsUnique();
        builder.Entity<GameServer>().HasIndex(s => s.CallbackKeyHash).IsUnique();
        builder.Entity<GameServer>().HasIndex(s => s.Status);
        builder.Entity<GameServer>().HasIndex(s => s.InitializedAt).HasFilter("\"Status\" = 0");
        builder.Entity<GameServer>().HasIndex(s => s.AllocatedAt).HasFilter("\"AllocatedAt\" IS NOT NULL AND \"Status\" = 1");
        builder.Entity<GameServer>().HasIndex(s => s.DisposedAt).HasFilter("\"DisposedAt\" IS NOT NULL AND \"Status\" = 2");
    }
}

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
    public DbSet<GroupMember> GroupMembers => Set<GroupMember>();
    public DbSet<GroupInvitation> GroupInvitations => Set<GroupInvitation>();
    public DbSet<GroupJoinRequest> GroupJoinRequests => Set<GroupJoinRequest>();
    public DbSet<ChatRoom> ChatRooms => Set<ChatRoom>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<GameServer> GameServers => Set<GameServer>();
    public DbSet<Match> Matches => Set<Match>();
    public DbSet<Friend> Friends => Set<Friend>();
    public DbSet<FriendRequest> FriendRequests => Set<FriendRequest>();
    public DbSet<BlacklistEntry> BlacklistEntries => Set<BlacklistEntry>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.ApplyConfigurationsFromAssembly(
            typeof(AppDbContext).Assembly
        );
        
        builder.Entity<BlacklistEntry>()
            .HasOne(b => b.Player)
            .WithMany()
            .HasForeignKey(b => b.PlayerId);
        builder.Entity<BlacklistEntry>()
            .HasOne(b => b.BlockedPlayer)
            .WithMany()
            .HasForeignKey(b => b.BlockedPlayerId);
        builder.Entity<Friend>()
            .HasOne(f => f.Player)
            .WithMany()
            .HasForeignKey(f => f.PlayerId);
        builder.Entity<Friend>()
            .HasOne(f => f.FriendPlayer)
            .WithMany()
            .HasForeignKey(f => f.FriendId);
        builder.Entity<Friend>()
            .HasOne(fr => fr.FromRequest)
            .WithMany()
            .HasForeignKey(fr => fr.FromRequestId);
        builder.Entity<FriendRequest>()
            .HasOne(fr => fr.Requester)
            .WithMany()
            .HasForeignKey(fr => fr.RequesterId);
        builder.Entity<FriendRequest>()
            .HasOne(fr => fr.Receiver)
            .WithMany()
            .HasForeignKey(fr => fr.ReceiverId);
        builder.Entity<FriendRequest>()
            .HasIndex(fr => new { fr.RequesterId, fr.ReceiverId })
            .IsUnique().HasFilter("\"AcceptedAt\" IS NULL AND \"RejectedAt\" IS NULL AND \"CancelledAt\" IS NULL");
        builder.Entity<BlacklistEntry>()
            .HasKey(b => new { b.PlayerId, b.BlockedPlayerId });

        builder.Entity<Player>()
            .HasAlternateKey(p => p.AuthId);
        builder.Entity<Player>()
            .HasIndex(p => p.Status);

        builder.Entity<Friend>()
            .HasKey(f => new { f.PlayerId, f.FriendId });
        
        builder.Entity<GroupMember>()
            .HasKey(m => new { m.GroupId, m.PlayerId });
        // "Groups I'm in" lookups.
        builder.Entity<GroupMember>()
            .HasIndex(m => m.PlayerId);
        builder.Entity<GroupMember>()
            .HasOne(g => g.Group)
            .WithMany(u => u.Members)
            .HasForeignKey(u => u.GroupId);
        builder.Entity<GroupMember>()
            .HasOne(g => g.Player)
            .WithMany(u => u.GroupMemberships)
            .HasForeignKey(u => u.PlayerId);
        
        builder.Entity<GroupInvitation>()
            .HasOne(g => g.Group)
            .WithMany()
            .HasForeignKey(u => u.GroupId);
        builder.Entity<GroupInvitation>()
            .HasOne(g => g.Inviter)
            .WithMany()
            .HasForeignKey(u => u.InviterId);
        builder.Entity<GroupInvitation>()
            .HasOne(g => g.Invitee)
            .WithMany()
            .HasForeignKey(u => u.InviteeId);
        builder.Entity<GroupInvitation>()
            .HasIndex(g => new { g.GroupId, g.InviteeId })
            .IsUnique().HasFilter("\"AcceptedAt\" IS NULL AND \"RejectedAt\" IS NULL AND \"CancelledAt\" IS NULL");
        
        builder.Entity<GroupJoinRequest>()
            .HasOne(g => g.Group)
            .WithMany()
            .HasForeignKey(u => u.GroupId);
        builder.Entity<GroupJoinRequest>()
            .HasOne(g => g.Requester)
            .WithMany()
            .HasForeignKey(u => u.RequesterId);
        builder.Entity<GroupJoinRequest>()
            .HasIndex(g => new { g.GroupId, g.RequesterId })
            .IsUnique().HasFilter("\"AcceptedAt\" IS NULL AND \"RejectedAt\" IS NULL AND \"CancelledAt\" IS NULL");

        builder.Entity<Group>()
            .HasOne(g => g.Owner)
            .WithMany()
            .HasForeignKey(g => g.OwnerId);
        builder.Entity<GroupMember>()
            .HasIndex(g => new { g.GroupId, g.Role })
            .IsUnique().HasFilter("\"Role\" = 'Owner'");
        
        builder.Entity<ChatRoom>()
            .HasMany(c => c.Participants)
            .WithMany(p => p.ChatRooms);
        builder.Entity<Group>()
            .HasOne(c => c.ChatRoom)
            .WithOne(cr => cr.Group)
            .HasForeignKey<Group>(c => c.ChatRoomId);
        
        builder.Entity<Message>().HasOne(m => m.Sender)
            .WithMany()
            .HasForeignKey(m => m.SenderId);
        builder.Entity<Message>().HasOne(m => m.Receiver)
            .WithMany()
            .HasForeignKey(m => m.ReceiverId);
        builder.Entity<Message>().HasOne(m => m.Room)
            .WithMany(r => r.Messages)
            .HasForeignKey(m => m.RoomId);
        
        
        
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

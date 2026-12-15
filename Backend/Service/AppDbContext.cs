using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;
using Service.ChatModule.Models;
using Service.GameServerModule.Models;
using Service.PlayerModule.Models;
using Service.MatchmakingModule.Models;
using Service.Shared;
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
    public DbSet<ChatRoomMemberLastSeen> ChatRoomMemberLastSeens => Set<ChatRoomMemberLastSeen>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<GameServer> GameServers => Set<GameServer>();
    public DbSet<Match> Matches => Set<Match>();
    public DbSet<Friend> Friends => Set<Friend>();
    public DbSet<FriendRequest> FriendRequests => Set<FriendRequest>();
    public DbSet<BlacklistEntry> BlacklistEntries => Set<BlacklistEntry>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasPostgresExtension("pg_trgm");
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
            .IsUnique().HasFilter($"\"{nameof(FriendRequest.AcceptedAt)}\" IS NULL "
                + $"AND \"{nameof(FriendRequest.RejectedAt)}\" IS NULL AND \"{nameof(FriendRequest.CancelledAt)}\" IS NULL");
        builder.Entity<FriendRequest>()
            .HasIndex(fr => new { fr.RequesterId, fr.CreatedAt, fr.Id });
        builder.Entity<FriendRequest>()
            .HasIndex(fr => new { fr.ReceiverId, fr.CreatedAt, fr.Id });
        builder.Entity<BlacklistEntry>()
            .HasKey(b => new { b.PlayerId, b.BlockedPlayerId });
        builder.Entity<BlacklistEntry>()
            .HasIndex(b => new { b.PlayerId, b.CreatedAt, b.BlockedPlayerId });

        builder.Entity<Player>()
            .HasAlternateKey(p => p.AuthId);
        builder.Entity<Player>()
            .HasIndex(p => p.Status);
        builder.Entity<Player>()
            .HasIndex(p => new { p.Status, p.Name, p.Id });
        builder.Entity<Player>()
            .HasIndex(p => p.Name, "IX_Players_Name_Trigram")
            .HasMethod("gin").HasOperators("gin_trgm_ops");
        builder.Entity<Player>()
            .Property<NpgsqlTsVector>(SearchText.VectorProperty)
            .IsRequired().HasComputedColumnSql(SearchText.VectorSql, stored: true);
        builder.Entity<Player>()
            .HasIndex(SearchText.VectorProperty).HasMethod("gin");

        builder.Entity<Friend>()
            .HasKey(f => new { f.PlayerId, f.FriendId });
        
        builder.Entity<Friend>()
            .HasIndex(f => new { f.PlayerId, f.CreatedAt, f.FriendId });
        builder.Entity<Friend>()
            .HasIndex(f => new { f.FriendId, f.CreatedAt, f.PlayerId });

        builder.Entity<GroupMember>()
            .HasKey(m => new { m.GroupId, m.PlayerId });
        // Keyset paging for a player's groups and a group's members, ordered by join date.
        builder.Entity<GroupMember>()
            .HasIndex(m => new { m.PlayerId, m.JoinedAt, m.GroupId });
        builder.Entity<GroupMember>()
            .HasIndex(m => new { m.GroupId, m.JoinedAt, m.PlayerId });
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
            .IsUnique().HasFilter($"\"{nameof(GroupInvitation.AcceptedAt)}\" IS NULL "
                + $"AND \"{nameof(GroupInvitation.RejectedAt)}\" IS NULL AND \"{nameof(GroupInvitation.CancelledAt)}\" IS NULL");
        builder.Entity<GroupInvitation>()
            .HasIndex(i => new { i.GroupId, i.Id });
        builder.Entity<GroupInvitation>()
            .HasIndex(i => new { i.InviteeId, i.Id });
        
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
            .IsUnique().HasFilter($"\"{nameof(GroupJoinRequest.AcceptedAt)}\" IS NULL "
                + $"AND \"{nameof(GroupJoinRequest.RejectedAt)}\" IS NULL AND \"{nameof(GroupJoinRequest.CancelledAt)}\" IS NULL");
        builder.Entity<GroupJoinRequest>()
            .HasIndex(r => new { r.GroupId, r.Id });
        builder.Entity<GroupJoinRequest>()
            .HasIndex(r => new { r.RequesterId, r.Id });

        builder.Entity<Group>().HasQueryFilter(g => g.DeletedAt == null);
        builder.Entity<Group>()
            .HasOne(g => g.Owner)
            .WithMany()
            .HasForeignKey(g => g.OwnerId);
        builder.Entity<Group>()
            .HasIndex(g => new { g.Visibility, g.Id });
        builder.Entity<Group>()
            .HasIndex(g => new { g.Visibility, g.CreatedAt, g.Id });
        builder.Entity<Group>()
            .HasIndex(g => new { g.CreatedAt });
        builder.Entity<Group>()
            .HasIndex(g => g.Name, "IX_Groups_Name_Trigram")
            .HasMethod("gin").HasOperators("gin_trgm_ops");
        builder.Entity<Group>()
            .Property<NpgsqlTsVector>(SearchText.VectorProperty)
            .IsRequired().HasComputedColumnSql(SearchText.VectorSql, stored: true);
        builder.Entity<Group>()
            .HasIndex(SearchText.VectorProperty).HasMethod("gin");
        builder.Entity<GroupMember>()
            .HasIndex(g => new { g.GroupId, g.Role })
            .IsUnique().HasFilter($"\"{nameof(GroupMember.Role)}\" = 'Owner'");
        
        builder.Entity<ChatRoom>().HasQueryFilter(room => room.DeletedAt == null);
        builder.Entity<ChatRoom>()
            .ToTable(t =>
                t.HasCheckConstraint("CK_ChatRoom_Type",
                    $"(\"{nameof(ChatRoom.Type)}\" = {(int)ChatRoomType.DirectMessage} AND \"{nameof(ChatRoom.GroupId)}\" IS NULL "
                    + $"AND \"{nameof(ChatRoom.PlayerId1)}\" IS NOT NULL AND \"{nameof(ChatRoom.PlayerId2)}\" IS NOT NULL) OR "
                    + $"(\"{nameof(ChatRoom.Type)}\" = {(int)ChatRoomType.Group} AND \"{nameof(ChatRoom.GroupId)}\" IS NOT NULL "
                    + $"AND \"{nameof(ChatRoom.PlayerId1)}\" IS NULL AND \"{nameof(ChatRoom.PlayerId2)}\" IS NULL)"));
        builder.Entity<ChatRoom>()
            .HasOne(c => c.Player1)
            .WithMany()
            .HasForeignKey(c => c.PlayerId1);
        builder.Entity<ChatRoom>()
            .HasOne(c => c.Player2)
            .WithMany()
            .HasForeignKey(c => c.PlayerId2);
        builder.Entity<ChatRoom>()
            .HasIndex(c => new { c.PlayerId1, c.PlayerId2 })
            .IsUnique();
        builder.Entity<ChatRoom>()
            .HasIndex(c => new { c.GroupId })
            .IsUnique();
        // Direct-room pagination uses the same activity cursor for either participant.
        builder.Entity<ChatRoom>()
            .HasIndex(c => new { c.PlayerId1, c.LastActivityAt, c.Id })
            .HasFilter("\"PlayerId1\" IS NOT NULL AND \"DeactivatedAt\" IS NULL");
        builder.Entity<ChatRoom>()
            .HasIndex(c => new { c.PlayerId2, c.LastActivityAt, c.Id })
            .HasFilter("\"PlayerId2\" IS NOT NULL AND \"DeactivatedAt\" IS NULL");
        builder.Entity<ChatRoom>()
            .HasIndex(c => new { c.Id, c.LastActivityAt })
            .HasFilter("\"GroupId\" IS NOT NULL AND \"DeactivatedAt\" IS NULL");
        builder.Entity<ChatRoomMemberLastSeen>()
            .HasKey(m => new { m.RoomId, m.PlayerId });
        builder.Entity<ChatRoomMemberLastSeen>()
            .HasOne(m => m.ChatRoom)
            .WithMany()
            .HasForeignKey(m => m.RoomId);
        builder.Entity<ChatRoomMemberLastSeen>()
            .HasOne(m => m.Player)
            .WithMany()
            .HasForeignKey(m => m.PlayerId);
        
        builder.Entity<Message>()
            .ToTable(
                t => t.HasCheckConstraint("CK_Message_Type",
                    $"""
                    ("{nameof(Message.Type)}" = {(int)MessageType.User} AND "{nameof(Message.SenderId)}" IS NOT NULL) OR ("{nameof(Message.Type)}" = {(int)MessageType.System} AND "{nameof(Message.SenderId)}" IS NULL)
                    """));

        builder.Entity<Group>()
            .HasOne(c => c.ChatRoom)
            .WithOne(cr => cr.Group)
            .HasForeignKey<ChatRoom>(c => c.GroupId)
            // Only a physical purge cascades to the room and its messages.
            .OnDelete(DeleteBehavior.Cascade);
        
        builder.Entity<Message>().HasOne(m => m.Sender)
            .WithMany()
            .HasForeignKey(m => m.SenderId);
        builder.Entity<Message>().HasOne(m => m.Room)
            .WithMany(r => r.Messages)
            .HasForeignKey(m => m.RoomId)
            .OnDelete(DeleteBehavior.Cascade);
        // Composite target for room-scoped replies.
        builder.Entity<Message>()
            .HasAlternateKey(m => new { m.RoomId, m.Id });
        // Batch cache validation filters by room and message IDs, not history order.
        builder.Entity<Message>()
            .HasIndex(m => new { m.RoomId, m.Id })
            .IncludeProperties(m => new { m.SeqId, m.MutationSeqId, m.EditedAt, m.DeletedAt });
        
        
        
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
            .IsUnique().HasFilter($"\"{nameof(MatchingPlayer.Status)}\" IN ({(int)MatchingPlayerStatus.Pending}, {(int)MatchingPlayerStatus.Joined})");
        builder.Entity<Match>().HasIndex(m => new { Queue = m.QueueId, m.Status });
        builder.Entity<Match>()
            .HasIndex(m => new { m.StartDeadlineAt, m.MatchId })
            .HasFilter($"\"{nameof(Match.Status)}\" IN ({(int)MatchStatus.Ready}, {(int)MatchStatus.Starting})");
        builder.Entity<Match>()
            .HasIndex(m => m.CompleteDeadlineAt)
            .HasFilter($"\"{nameof(Match.Status)}\" = {(int)MatchStatus.InProgress}");
        
        
        builder.Entity<GameServer>()
            .HasOne(s => s.Match)
            .WithOne(m => m.Server)
            .HasForeignKey<GameServer>(s => s.MatchId);
        builder.Entity<GameServer>().HasIndex(s => s.MatchId).IsUnique();
        builder.Entity<GameServer>().HasIndex(s => s.CallbackKeyHash).IsUnique();
        builder.Entity<GameServer>().HasIndex(s => s.Status);
        builder.Entity<GameServer>().HasIndex(s => s.InitializedAt)
            .HasFilter($"\"{nameof(GameServer.Status)}\" = {(int)GameServerStatus.Pending}");
        builder.Entity<GameServer>()
            .ToTable(t => t.HasCheckConstraint("CK_GameServer_Status",
                $"\"{nameof(GameServer.Status)}\" = {(int)GameServerStatus.Pending}" +
                $" OR (\"{nameof(GameServer.Status)}\" = {(int)GameServerStatus.Running}" +
                $" AND \"{nameof(GameServer.ContainerId)}\" IS NOT NULL" +
                $" AND \"{nameof(GameServer.IpAddress)}\" IS NOT NULL" +
                $" AND \"{nameof(GameServer.Port)}\" IS NOT NULL" +
                $" AND \"{nameof(GameServer.CallbackKeyHash)}\" IS NOT NULL" +
                $" AND \"{nameof(GameServer.AllocatedAt)}\" IS NOT NULL)" +
                $" OR (\"{nameof(GameServer.Status)}\" = {(int)GameServerStatus.Disposing}" +
                $" AND \"{nameof(GameServer.DisposedAt)}\" IS NOT NULL)" +
                $" OR (\"{nameof(GameServer.Status)}\" = {(int)GameServerStatus.Removed}" +
                $" AND \"{nameof(GameServer.RemovedAt)}\" IS NOT NULL)"));
            
        builder.Entity<GameServer>().HasIndex(s => s.AllocatedAt)
            .HasFilter($"\"{nameof(GameServer.Status)}\" = {(int)GameServerStatus.Running}");
        builder.Entity<GameServer>().HasIndex(s => s.DisposedAt)
            .HasFilter($"\"{nameof(GameServer.Status)}\" = {(int)GameServerStatus.Disposing}");
        builder.Entity<GameServer>().HasIndex(s => s.RemovedAt)
            .HasFilter($"\"{nameof(GameServer.Status)}\" = {(int)GameServerStatus.Removed}");
        
        // Cover the lightweight version check for cached history without indexing message bodies.
        builder.Entity<Message>()
            .HasIndex(m => new { m.RoomId, m.SeqId }).IsUnique()
            .IncludeProperties(m => new { m.Id, m.MutationSeqId, m.EditedAt, m.DeletedAt });
        builder.Entity<MessageReaction>()
            .HasIndex(r => new { r.MessageId, r.PlayerId, r.Emoji }).IsUnique()
            .HasFilter("\"DeletedAt\" IS NULL");
        builder.Entity<MessageReaction>()
            .HasOne(r => r.Message)
            .WithMany(m => m.Reactions)
            .HasForeignKey(r => r.MessageId);
        builder.Entity<MessageReaction>()
            .HasOne(r => r.Player)
            .WithMany()
            .HasForeignKey(r => r.PlayerId);
        builder.Entity<MessageReport>()
            .HasOne(m => m.Reporter)
            .WithMany()
            .HasForeignKey(r => r.ReporterId);
        builder.Entity<MessageReport>()
            .HasOne(m => m.Message)
            .WithMany()
            .HasForeignKey(r => r.MessageId);
        builder.Entity<Message>()
            .HasOne(m => m.ReplyToMessage)
            .WithMany()
            .HasPrincipalKey(m => new { m.RoomId, m.Id })
            .HasForeignKey(m => new { m.RoomId, m.ReplyToMessageId })
            .HasConstraintName("FK_Messages_RoomReply")
            .OnDelete(DeleteBehavior.NoAction);
    }
}

using Microsoft.EntityFrameworkCore;
using Service.ChatModule.Models;
using Service.ChatModule.Policies;
using Service.PlayerModule.Repositories;
using Service.Shared;

namespace Service.ChatModule.Services;

// A chat room as listed to one player, with its newest message (null when empty).
// Room.Player1/Player2 (direct rooms) or Room.Group (group rooms) are loaded.
public sealed record ChatRoomSummary(ChatRoom Room, Message? LastMessage);

// Direct message rooms (two players) and group rooms (one per group, created with it).
// A player sees a direct room they are in, or the room of a group they are a member of; any other room is a 404,
// so room IDs reveal nothing. Deactivated rooms (the two players blocked each other) stay readable but refuse
// new, edited and deleted messages.
public class ChatService(
    AppDbContext db, IPlayerRepository playerRepo, IChatPolicy chatPolicy)
{
    // ---- Rooms ----

    // The caller's rooms, most recently active first. Keyset: (LastActivityAt, Id) descending.
    public async Task<Page<ChatRoomSummary>> GetJoinedChatRoomsAsync(
        Guid playerId,
        string? cursor,
        int? limit,
        CancellationToken cancellationToken)
    {
        var take = Paging.ClampLimit(limit);
        var after = Paging.Decode(cursor, 2);
        var rooms = JoinedRooms(playerId);
        if (after is not null)
        {
            var activity = after.Time(0);
            var id = after.Guid(1);
            rooms = rooms.Where(cr => cr.LastActivityAt < activity
                                      || (cr.LastActivityAt == activity && cr.Id < id));
        }
        var list = await WithParticipants(rooms)
            .OrderByDescending(cr => cr.LastActivityAt)
            .ThenByDescending(cr => cr.Id)
            .Take(take + 1)
            .ToListAsync(cancellationToken);
        var page = Paging.ToPage(list, take, cr => Paging.Encode(cr.LastActivityAt, cr.Id));
        var lastMessages = await LastMessagesAsync(page.Items.Select(cr => cr.Id).ToList(), cancellationToken);
        return page.Map(cr => new ChatRoomSummary(cr, lastMessages.GetValueOrDefault(cr.Id)));
    }

    // One room the caller can see; 404 otherwise.
    public async Task<ChatRoomSummary> GetChatRoomAsync(Guid playerId, Guid chatroomId,
        CancellationToken cancellationToken)
    {
        var room = await WithParticipants(JoinedRooms(playerId).Where(cr => cr.Id == chatroomId))
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new ChatException(404, "Chat room not found.");
        var lastMessages = await LastMessagesAsync([room.Id], cancellationToken);
        return new ChatRoomSummary(room, lastMessages.GetValueOrDefault(room.Id));
    }
    
    // The existing direct room between the caller and another player, without creating one; 404 when they have
    // none (CreateDirectMessageRoomAsync creates it). Also found while either player blocks the other: the
    // room is then read-only (Room.DeactivatedAt set).
    public async Task<ChatRoomSummary> GetDirectMessageRoomAsync(Guid playerId, Guid targetPlayerId,
        CancellationToken cancellationToken)
    {
        if (playerId == targetPlayerId)
            throw new ChatException(400, "There is no direct message room with yourself.");
        var room = await WithParticipants(
            db.ChatRooms.AsNoTracking()
            .Where(cr => cr.Type == ChatRoomType.DirectMessage)
            .Where(cr => (cr.PlayerId1 == playerId && cr.PlayerId2 == targetPlayerId) ||
                         (cr.PlayerId1 == targetPlayerId && cr.PlayerId2 == playerId)))
            .FirstOrDefaultAsync(cancellationToken);
        if (room is null)
            throw new ChatException(404, "Direct message room not found.");
        var lastMessages = await LastMessagesAsync([room.Id], cancellationToken);
        return new ChatRoomSummary(room, lastMessages.GetValueOrDefault(room.Id));
    }
    
    // The chat room of a group the caller is a member of; 404 for other groups (as for rooms they can't see).
    public async Task<ChatRoomSummary> GetGroupRoomAsync(Guid playerId, Guid groupId,
        CancellationToken cancellationToken)
    {
        var room = await WithParticipants(
            db.ChatRooms.AsNoTracking()
            .Where(cr => cr.Type == ChatRoomType.Group && cr.GroupId == groupId))
            .Where(cr => db.GroupMembers.Any(gm => gm.GroupId == groupId && gm.PlayerId == playerId))
            .FirstOrDefaultAsync(cancellationToken);
        if (room is null)
            throw new ChatException(404, "Group chat not found, or you are not a member of the group.");
        var lastMessages = await LastMessagesAsync([room.Id], cancellationToken);
        return new ChatRoomSummary(room, lastMessages.GetValueOrDefault(room.Id));
    }

    // Returns the direct room between the two players, creating it when there is none (Created tells which).
    // 403 when either player blocked the other, or the target only takes messages from friends.
    public async Task<(Guid RoomId, bool Created)> CreateDirectMessageRoomAsync(
        Guid playerId,
        Guid targetPlayerId,
        CancellationToken cancellationToken)
    {
        if (playerId == targetPlayerId)
            throw new ChatException(400, "Cannot create a direct message room with yourself.");

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Same lock as FriendService, so blocking and unfriending can't race with creating the room.
        await LockPlayersAsync([playerId, targetPlayerId], cancellationToken);
        var targetPlayer = await playerRepo.FindActiveByIdWithReadLockAsync(targetPlayerId, cancellationToken);
        if (targetPlayer is null)
            throw new ChatException(404, "Target player not found.");

        var blocked = await db.BlacklistEntries
            .AnyAsync(be => (be.PlayerId == playerId && be.BlockedPlayerId == targetPlayerId) ||
                            (be.PlayerId == targetPlayerId && be.BlockedPlayerId == playerId), cancellationToken);
        if (blocked)
            throw new ChatException(403, "You can't message this player.");

        var existingRoom = await db.ChatRooms
            .Where(cr => cr.Type == ChatRoomType.DirectMessage)
            .Where(cr => (cr.PlayerId1 == playerId && cr.PlayerId2 == targetPlayerId) ||
                         (cr.PlayerId1 == targetPlayerId && cr.PlayerId2 == playerId))
            .Select(cr => (Guid?)cr.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (existingRoom is { } roomId)
            return (roomId, false);

        if (!targetPlayer.CanReceiveMessagesFromNonFriends)
        {
            var isFriend = await db.Friends
                .AnyAsync(f => (f.PlayerId == playerId && f.FriendId == targetPlayerId) ||
                               (f.PlayerId == targetPlayerId && f.FriendId == playerId), cancellationToken);
            if (!isFriend)
                throw new ChatException(403, "This player only accepts messages from friends.");
        }

        await chatPolicy.CheckCreateDirectMessageChatRoomAsync(playerId, ChatRoomType.DirectMessage, cancellationToken);

        // The smaller ID goes first, so the unique index on (PlayerId1, PlayerId2) covers both orders.
        var (first, second) = playerId.CompareTo(targetPlayerId) < 0
            ? (playerId, targetPlayerId)
            : (targetPlayerId, playerId);
        var now = DateTime.UtcNow;
        var newRoom = new ChatRoom
        {
            Id = Guid.CreateVersion7(),
            Type = ChatRoomType.DirectMessage,
            PlayerId1 = first,
            PlayerId2 = second,
            CreatedAt = now,
            LastActivityAt = now,
        };
        db.ChatRooms.Add(newRoom);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        } catch (DbUpdateException ex) when (DbException.IsUniqueViolation(ex))
        {
            throw new ChatException(409, "A direct message room between these two players already exists.");
        }
        await transaction.CommitAsync(cancellationToken);
        return (newRoom.Id, true);
    }

    // ---- Messages ----

    // Newest first, deleted messages included (views blank their content). Keyset: Id descending
    // (version 7 IDs sort by time).
    public async Task<Page<Message>> GetChatMessagesAsync(
        Guid playerId,
        Guid chatroomId,
        string? cursor,
        int? limit,
        CancellationToken cancellationToken)
    {
        var take = Paging.ClampLimit(limit);
        var after = Paging.Decode(cursor, 1);
        await GetJoinedChatRoomAsync(playerId, chatroomId, cancellationToken);

        var query = db.Messages.AsNoTracking()
            .Include(m => m.Sender)
            .Where(m => m.RoomId == chatroomId);
        if (after is not null)
        {
            var id = after.Guid(0);
            query = query.Where(m => m.Id < id);
        }
        var rows = await query
            .OrderByDescending(m => m.Id)
            .Take(take + 1)
            .ToListAsync(cancellationToken);
        return Paging.ToPage(rows, take, m => Paging.Encode(m.Id));
    }

    // Returns the stored message (Sender loaded).
    public async Task<Message> SendMessageAsync(
        Guid playerId,
        Guid chatroomId,
        MessageContentType contentType,
        string content,
        CancellationToken cancellationToken)
    {
        ValidateContent(content, contentType);
        var chatroom = await GetJoinedChatRoomAsync(playerId, chatroomId, cancellationToken);
        if (chatroom.DeactivatedAt is not null)
            throw new ChatException(409, "This chat room is closed.");

        await chatPolicy.CheckSendMessageAsync(playerId, chatroomId, cancellationToken);

        var message = new Message
        {
            Id = Guid.CreateVersion7(),
            Type = MessageType.User,
            ContentType = contentType,
            Content = content,
            Timestamp = DateTime.UtcNow,
            SenderId = playerId,
            RoomId = chatroom.Id
        };
        db.Messages.Add(message);
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            await db.SaveChangesAsync(cancellationToken);
            // Moves the room to the top of its players' room lists; never backwards if sends race.
            await db.ChatRooms
                .Where(cr => cr.Id == chatroom.Id && cr.LastActivityAt < message.Timestamp)
                .ExecuteUpdateAsync(set => set.SetProperty(cr => cr.LastActivityAt, message.Timestamp),
                    cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        // Only for the reply's sender name. The player comes from the repository (possibly its cache), not from
        // this context: untrack the message first, or a later SaveChanges here would try to insert that player.
        db.Entry(message).State = EntityState.Detached;
        message.Sender = await playerRepo.FindByIdAsync(playerId, cancellationToken);
        return message;
    }

    // The sender only. Returns the updated message (Sender loaded with it).
    public async Task<Message> EditMessageAsync(
        Guid playerId,
        Guid chatroomId,
        Guid messageId,
        string newContent,
        CancellationToken cancellationToken)
    {
        var message = await GetOwnMessageForChangeAsync(playerId, chatroomId, messageId, cancellationToken);
        ValidateContent(newContent, message.ContentType);
        message.Content = newContent;
        message.EditedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return message;
    }

    // The sender only. The message stays in the history as deleted, without its content.
    public async Task DeleteMessageAsync(
        Guid playerId,
        Guid chatroomId,
        Guid messageId,
        CancellationToken cancellationToken)
    {
        var message = await GetOwnMessageForChangeAsync(playerId, chatroomId, messageId, cancellationToken);
        message.DeletedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    // ---- Helpers ----

    private async Task<Message> GetOwnMessageForChangeAsync(Guid playerId, Guid chatroomId, Guid messageId,
        CancellationToken cancellationToken)
    {
        var chatroom = await GetJoinedChatRoomAsync(playerId, chatroomId, cancellationToken);
        if (chatroom.DeactivatedAt is not null)
            throw new ChatException(409, "This chat room is closed.");
        // Sender is loaded for the reply's sender name (EditMessageAsync); it is the caller, checked below.
        var message = await db.Messages
            .Include(m => m.Sender)
            .Where(m => m.Id == messageId && m.RoomId == chatroomId)
            .FirstOrDefaultAsync(cancellationToken);
        if (message is null)
            throw new ChatException(404, "Message not found.");
        if (message.SenderId != playerId)
            throw new ChatException(403, "You can only change your own messages.");
        if (message.DeletedAt is not null)
            throw new ChatException(409, "This message has been deleted.");
        return message;
    }

    private void ValidateContent(string? content, MessageContentType contentType)
    {
        if (!Enum.IsDefined(contentType))
            throw new ChatException(400, "Unknown message content type.");
        if (string.IsNullOrEmpty(content))
            throw new ChatException(400, "A message can't be empty.");
        if (!chatPolicy.ValidateMessageContent(content, contentType, out var errorMessage))
            throw new ChatException(400, errorMessage ?? "This message is not allowed.");
        // The column size stays a hard cap, whatever the policy allows.
        if (content.Length > ChatModelLimits.MessageMaxLength)
            throw new ChatException(400, $"A message must be at most {ChatModelLimits.MessageMaxLength} characters.");
    }

    // The room if the player can see it; 404 otherwise.
    private async Task<ChatRoom> GetJoinedChatRoomAsync(Guid playerId, Guid chatroomId,
        CancellationToken cancellationToken) =>
        await JoinedRooms(playerId).AsNoTracking().FirstOrDefaultAsync(cr => cr.Id == chatroomId, cancellationToken)
        ?? throw new ChatException(404, "Chat room not found.");

    private IQueryable<ChatRoom> JoinedRooms(Guid playerId) => db.ChatRooms
        .Where(cr => (cr.Type == ChatRoomType.DirectMessage && (cr.PlayerId1 == playerId || cr.PlayerId2 == playerId))
                     || (cr.Type == ChatRoomType.Group
                         && db.GroupMembers.Any(gm => gm.GroupId == cr.GroupId && gm.PlayerId == playerId)));

    private static IQueryable<ChatRoom> WithParticipants(IQueryable<ChatRoom> rooms) => rooms
        .AsNoTracking()
        .Include(cr => cr.Player1)
        .Include(cr => cr.Player2)
        .Include(cr => cr.Group);

    // The newest message of each room (rooms without messages are left out). One indexed lookup per room
    // through (RoomId, Id).
    private async Task<Dictionary<Guid, Message>> LastMessagesAsync(List<Guid> roomIds,
        CancellationToken cancellationToken)
    {
        if (roomIds.Count == 0)
            return [];
        // Newest message per room: the one with no newer message in its room (NOT EXISTS on the index
        // Messages(RoomId, Id)). Not MAX(Id), which PostgreSQL lacks for uuid; EF Core also rewrites
        // "ORDER BY Id DESC LIMIT 1" into MAX. Sender is loaded for group rooms' "name: text" preview.
        var messages = await db.Messages.AsNoTracking()
            .Include(m => m.Sender)
            .Where(m => m.RoomId != null && roomIds.Contains(m.RoomId.Value))
            .Where(m => !db.Messages.Any(x => x.RoomId == m.RoomId && x.Id > m.Id))
            .ToListAsync(cancellationToken);
        return messages.ToDictionary(m => m.RoomId!.Value);
    }

    private async Task LockPlayersAsync(List<Guid> playerIds, CancellationToken token)
    {
        await DbLock.LockItemsAsync(db, "friend_service_player", playerIds, token);
    }
}

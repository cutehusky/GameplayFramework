using Microsoft.EntityFrameworkCore;
using Service.ChatModule.Models;
using Service.ChatModule.Policies;
using Service.PlayerModule.Repositories;
using Service.Shared;
using Service.SocialModule.Models;

namespace Service.ChatModule.Services;


// Direct message rooms (two players) and group rooms (one per group, created with it).
// A player sees a direct room they are in, or the room of a group they are a member of; any other room is a 404,
// so room IDs reveal nothing. Deactivated rooms (the two players blocked each other) stay readable but refuse
// new, edited and deleted messages.
public class ChatService(
    AppDbContext db, IPlayerRepository playerRepo, IChatPolicy chatPolicy, ChatRoomMembershipCache membershipCache,
    ChatRecentMessageCache recentMessageCache)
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
        var summaries = await ForChatRoomView(rooms
            .OrderByDescending(cr => cr.LastActivityAt)
            .ThenByDescending(cr => cr.Id)
            .Take(take + 1))
            .ToListAsync(cancellationToken);
        return Paging.ToPage(summaries, take, summary => Paging.Encode(summary.Room.LastActivityAt, summary.Room.Id));
    }

    // One room the caller can see; 404 otherwise.
    public async Task<ChatRoomSummary> GetChatRoomAsync(Guid playerId, Guid chatroomId,
        CancellationToken cancellationToken)
    {
        return await ForChatRoomView(JoinedRooms(playerId).Where(cr => cr.Id == chatroomId))
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new ChatException(404, "Chat room not found.");
    }
    
    // The existing direct room between the caller and another player, without creating one; 404 when they have
    // none (CreateDirectMessageRoomAsync creates it). Also found while either player blocks the other: the
    // room is then read-only (Room.DeactivatedAt set).
    public async Task<ChatRoomSummary> GetDirectMessageRoomAsync(Guid playerId, Guid targetPlayerId,
        CancellationToken cancellationToken)
    {
        if (playerId == targetPlayerId)
            throw new ChatException(400, "There is no direct message room with yourself.");
        return await ForChatRoomView(db.ChatRooms
            .Where(cr => cr.Type == ChatRoomType.DirectMessage)
            .Where(cr => (cr.PlayerId1 == playerId && cr.PlayerId2 == targetPlayerId) ||
                         (cr.PlayerId1 == targetPlayerId && cr.PlayerId2 == playerId)))
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new ChatException(404, "Direct message room not found.");
    }
    
    // The chat room of a group the caller is a member of; 404 for other groups (as for rooms they can't see).
    public async Task<ChatRoomSummary> GetGroupRoomAsync(Guid playerId, Guid groupId,
        CancellationToken cancellationToken)
    {
        return await ForChatRoomView(db.ChatRooms
            .Where(cr => cr.Type == ChatRoomType.Group && cr.GroupId == groupId)
            .Where(cr => db.GroupMembers.Any(gm => gm.GroupId == groupId && gm.PlayerId == playerId)))
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new ChatException(404, "Group chat not found, or you are not a member of the group.");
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
        await RequireMessageReadAccessAsync(playerId, chatroomId, cancellationToken);

        var query = db.Messages
            .AsNoTracking()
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
        await chatPolicy.CheckSendMessageAsync(playerId, chatroomId, cancellationToken);

        var messageId = Guid.CreateVersion7();
        var cachePrepared = await recentMessageCache.PrepareSendAsync(chatroomId, messageId, cancellationToken);
        // Updating the room row serializes sequence allocation for concurrent sends.
        var inserted = await db.Messages.FromSqlRaw($$"""
            WITH updated_room AS (
                UPDATE "{{nameof(AppDbContext.ChatRooms)}}"
                SET "{{nameof(ChatRoom.LastSeqId)}}" = "{{nameof(ChatRoom.LastSeqId)}}" + 1,
                    "{{nameof(ChatRoom.LastActivityAt)}}" = GREATEST("{{nameof(ChatRoom.LastActivityAt)}}", clock_timestamp())
                WHERE "{{nameof(ChatRoom.Id)}}" = {0}
                  AND "{{nameof(ChatRoom.DeactivatedAt)}}" IS NULL
                  AND (
                      ("{{nameof(ChatRoom.Type)}}" = {{(int)ChatRoomType.DirectMessage}}
                       AND ("{{nameof(ChatRoom.PlayerId1)}}" = {1} OR "{{nameof(ChatRoom.PlayerId2)}}" = {1}))
                      OR
                      ("{{nameof(ChatRoom.Type)}}" = {{(int)ChatRoomType.Group}}
                       AND EXISTS (
                           SELECT 1
                           FROM "{{nameof(AppDbContext.GroupMembers)}}" gm
                           WHERE gm."{{nameof(GroupMember.GroupId)}}" = "{{nameof(AppDbContext.ChatRooms)}}"."{{nameof(ChatRoom.GroupId)}}"
                             AND gm."{{nameof(GroupMember.PlayerId)}}" = {1}
                       ))
                  )
                RETURNING "{{nameof(ChatRoom.Id)}}", "{{nameof(ChatRoom.LastSeqId)}}", "{{nameof(ChatRoom.LastActivityAt)}}"
            )
            INSERT INTO "{{nameof(AppDbContext.Messages)}}" (
                "{{nameof(Message.Id)}}", "{{nameof(Message.RoomId)}}", "{{nameof(Message.SeqId)}}", "{{nameof(Message.Type)}}",
                "{{nameof(Message.ContentType)}}", "{{nameof(Message.Content)}}", "{{nameof(Message.Timestamp)}}", "{{nameof(Message.SenderId)}}"
            )
            SELECT {2}, "{{nameof(ChatRoom.Id)}}", "{{nameof(ChatRoom.LastSeqId)}}", {{(int)MessageType.User}},
                   {3}, {4}, "{{nameof(ChatRoom.LastActivityAt)}}", {1}
            FROM updated_room
            RETURNING *;
            """, chatroomId, playerId, messageId, (int)contentType, content).AsNoTracking().ToListAsync(cancellationToken);
        var message = inserted.SingleOrDefault()
            ?? throw new ChatException(409, "This chat room is closed.");

        if (cachePrepared)
            await recentMessageCache.AddAsync(chatroomId, message);
        message.Sender = await playerRepo.FindByIdAsync(playerId, cancellationToken);
        return message;
    }

    // The sender only. Returns the message ID and the stored edit timestamp.
    public async Task<EditedMessage> EditMessageAsync(
        Guid playerId,
        Guid chatroomId,
        Guid messageId,
        MessageContentType contentType,
        string newContent,
        CancellationToken cancellationToken)
    {
        ValidateContent(newContent, contentType);
        var rows = await db.Database.SqlQueryRaw<CachedMessageEdit>($$"""
            UPDATE "{{nameof(AppDbContext.Messages)}}" m
            SET "{{nameof(Message.Content)}}" = {0},
                "{{nameof(Message.EditedAt)}}" = GREATEST(clock_timestamp(), m."{{nameof(Message.EditedAt)}}" + interval '1 microsecond')
            WHERE m."{{nameof(Message.Id)}}" = {1}
              AND m."{{nameof(Message.RoomId)}}" = {2}
              AND m."{{nameof(Message.SenderId)}}" = {3}
              AND m."{{nameof(Message.Type)}}" = {{(int)MessageType.User}}
              AND m."{{nameof(Message.ContentType)}}" = {4}
              AND m."{{nameof(Message.DeletedAt)}}" IS NULL
              AND EXISTS (
                  SELECT 1
                  FROM "{{nameof(AppDbContext.ChatRooms)}}" cr
                  WHERE cr."{{nameof(ChatRoom.Id)}}" = m."{{nameof(Message.RoomId)}}"
                    AND cr."{{nameof(ChatRoom.DeactivatedAt)}}" IS NULL
                    AND (
                        (cr."{{nameof(ChatRoom.Type)}}" = {{(int)ChatRoomType.DirectMessage}}
                         AND (cr."{{nameof(ChatRoom.PlayerId1)}}" = {3} OR cr."{{nameof(ChatRoom.PlayerId2)}}" = {3}))
                        OR
                        (cr."{{nameof(ChatRoom.Type)}}" = {{(int)ChatRoomType.Group}}
                         AND EXISTS (
                             SELECT 1
                             FROM "{{nameof(AppDbContext.GroupMembers)}}" gm
                             WHERE gm."{{nameof(GroupMember.GroupId)}}" = cr."{{nameof(ChatRoom.GroupId)}}"
                               AND gm."{{nameof(GroupMember.PlayerId)}}" = {3}
                         ))
                    )
              )
            RETURNING m."{{nameof(Message.Id)}}" AS "{{nameof(CachedMessageEdit.Id)}}",
                      m."{{nameof(Message.SeqId)}}" AS "{{nameof(CachedMessageEdit.SeqId)}}",
                      m."{{nameof(Message.EditedAt)}}" AS "{{nameof(CachedMessageEdit.EditedAt)}}"
            """, newContent, messageId, chatroomId, playerId, (int)contentType).ToListAsync(cancellationToken);
        var edited = rows.SingleOrDefault()
            ?? throw new ChatException(404, "Message not found, or you are not the sender");
        await recentMessageCache.UpdateAsync(chatroomId, edited.Id, edited.SeqId, newContent, edited.EditedAt, deletedAt: null);
        return new EditedMessage(edited.Id, edited.EditedAt);
    }

    // The sender only. The message stays in the history as deleted, without its content.
    public async Task DeleteMessageAsync(
        Guid playerId,
        Guid chatroomId,
        Guid messageId,
        CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQueryRaw<CachedMessageDeletion>($$"""
            UPDATE "{{nameof(AppDbContext.Messages)}}" m
            SET "{{nameof(Message.DeletedAt)}}" = clock_timestamp()
            WHERE m."{{nameof(Message.Id)}}" = {0}
              AND m."{{nameof(Message.RoomId)}}" = {1}
              AND m."{{nameof(Message.SenderId)}}" = {2}
              AND m."{{nameof(Message.Type)}}" = {{(int)MessageType.User}}
              AND m."{{nameof(Message.DeletedAt)}}" IS NULL
              AND EXISTS (
                  SELECT 1
                  FROM "{{nameof(AppDbContext.ChatRooms)}}" cr
                  WHERE cr."{{nameof(ChatRoom.Id)}}" = m."{{nameof(Message.RoomId)}}"
                    AND cr."{{nameof(ChatRoom.DeactivatedAt)}}" IS NULL
                    AND (
                        (cr."{{nameof(ChatRoom.Type)}}" = {{(int)ChatRoomType.DirectMessage}}
                         AND (cr."{{nameof(ChatRoom.PlayerId1)}}" = {2} OR cr."{{nameof(ChatRoom.PlayerId2)}}" = {2}))
                        OR
                        (cr."{{nameof(ChatRoom.Type)}}" = {{(int)ChatRoomType.Group}}
                         AND EXISTS (
                             SELECT 1
                             FROM "{{nameof(AppDbContext.GroupMembers)}}" gm
                             WHERE gm."{{nameof(GroupMember.GroupId)}}" = cr."{{nameof(ChatRoom.GroupId)}}"
                               AND gm."{{nameof(GroupMember.PlayerId)}}" = {2}
                         ))
                    )
              )
            RETURNING m."{{nameof(Message.SeqId)}}" AS "{{nameof(CachedMessageDeletion.SeqId)}}",
                      m."{{nameof(Message.EditedAt)}}" AS "{{nameof(CachedMessageDeletion.EditedAt)}}",
                      m."{{nameof(Message.DeletedAt)}}" AS "{{nameof(CachedMessageDeletion.DeletedAt)}}"
            """, messageId, chatroomId, playerId).ToListAsync(cancellationToken);
        var deleted = rows.SingleOrDefault()
            ?? throw new ChatException(404, "Message not found, or you are not the sender");
        await recentMessageCache.UpdateAsync(chatroomId, messageId, deleted.SeqId, content: null, deleted.EditedAt,
            deleted.DeletedAt);
    }

    // ---- Helpers ----

    private sealed record CachedMessageEdit(Guid Id, int SeqId, DateTime EditedAt);
    private sealed record CachedMessageDeletion(int SeqId, DateTime? EditedAt, DateTime DeletedAt);

    private void ValidateContent(string? content, MessageContentType contentType)
    {
        if (GetContentValidationError(content, contentType) is { } error)
            throw new ChatException(400, error);
    }

    private string? GetContentValidationError(string? content, MessageContentType contentType)
    {
        if (!Enum.IsDefined(contentType))
            return "Unknown message content type.";
        if (string.IsNullOrEmpty(content))
            return "A message can't be empty.";
        if (!chatPolicy.ValidateMessageContent(content, contentType, out var errorMessage))
            return errorMessage ?? "This message is not allowed.";
        // The column size stays a hard cap, whatever the policy allows.
        if (content.Length > ChatModelLimits.MessageMaxLength)
            return $"A message must be at most {ChatModelLimits.MessageMaxLength} characters.";
        return null;
    }

    private async Task RequireMessageReadAccessAsync(Guid playerId, Guid chatroomId, CancellationToken token)
    {
        var cached = await membershipCache.IsMemberAsync(chatroomId, playerId, token);
        if (cached is true)
            return;

        if (cached is null)
        {
            if (!await JoinedRooms(playerId).AnyAsync(room => room.Id == chatroomId, token))
                throw new ChatException(404, "Chat room not found.");
            return;
        }

        // On a cache miss, hold the membership row until Redis has finished writing the grant.
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var visible = await db.Database.SqlQueryRaw<int>($$"""
            SELECT 1 AS "Value"
            FROM "{{nameof(AppDbContext.ChatRooms)}}" cr
            WHERE cr."{{nameof(ChatRoom.Id)}}" = {0}
              AND (
                  (cr."{{nameof(ChatRoom.Type)}}" = {{(int)ChatRoomType.DirectMessage}}
                   AND (cr."{{nameof(ChatRoom.PlayerId1)}}" = {1} OR cr."{{nameof(ChatRoom.PlayerId2)}}" = {1}))
                  OR (cr."{{nameof(ChatRoom.Type)}}" = {{(int)ChatRoomType.Group}} AND EXISTS (
                      SELECT 1 FROM "{{nameof(AppDbContext.GroupMembers)}}" gm
                      WHERE gm."{{nameof(GroupMember.GroupId)}}" = cr."{{nameof(ChatRoom.GroupId)}}"
                        AND gm."{{nameof(GroupMember.PlayerId)}}" = {1}
                      FOR KEY SHARE OF gm
                  ))
              )
            """, chatroomId, playerId).ToListAsync(token);
        if (visible.Count == 0)
            throw new ChatException(404, "Chat room not found.");

        await membershipCache.RememberAsync(chatroomId, playerId, token);
        await transaction.CommitAsync(token);
    }

    private IQueryable<ChatRoom> JoinedRooms(Guid playerId) => db.ChatRooms
        .Where(cr => (cr.Type == ChatRoomType.DirectMessage && (cr.PlayerId1 == playerId || cr.PlayerId2 == playerId))
                     || (cr.Type == ChatRoomType.Group
                         && db.GroupMembers.Any(gm => gm.GroupId == cr.GroupId && gm.PlayerId == playerId)));

    private IQueryable<ChatRoomSummary> ForChatRoomView(IQueryable<ChatRoom> rooms) => rooms
        .AsNoTracking()
        .Include(cr => cr.Player1)
        .Include(cr => cr.Player2)
        .Include(cr => cr.Group)
        .LeftJoin(db.Messages.Include(m => m.Sender),
            room => new { RoomId = (Guid?)room.Id, SeqId = room.LastSeqId },
            message => new { message.RoomId, message.SeqId },
            (room, message) => new ChatRoomSummary(room, message));

    private async Task LockPlayersAsync(List<Guid> playerIds, CancellationToken token)
    {
        await DbLock.LockItemsAsync(db, "friend_service_player", playerIds, token);
    }
}

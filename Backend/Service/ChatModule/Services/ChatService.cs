using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Service.ChatModule.Models;
using Service.ChatModule.Policies;
using Service.ChatModule.Types;
using Service.ChatModule.Views;
using Service.PlayerModule.Models;
using Service.PlayerModule.Repositories;
using Service.Shared;
using Service.SocialModule.Models;
using StackExchange.Redis;

namespace Service.ChatModule.Services;


// Direct message rooms (two players) and group rooms (one per group, created with it).
// A player sees a direct room they are in, or the room of a group they are a member of; any other room is a 404,
// so room IDs reveal nothing. Deactivated rooms (the two players blocked each other) stay readable but refuse
// new, edited and deleted messages.
public class ChatService(
    AppDbContext db, IPlayerRepository playerRepo, IChatPolicy chatPolicy, ChatRoomMembershipCache membershipCache,
    ChatRecentMessageCache recentMessageCache, IConnectionMultiplexer redis, ChatReactionCache reactionCache,
    ChatRoomCounterCache counterCache)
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
            .Take(take + 1), playerId)
            .ToListAsync(cancellationToken);
        return Paging.ToPage(summaries, take, summary => Paging.Encode(summary.Room.LastActivityAt, summary.Room.Id));
    }

    // One room the caller can see; 404 otherwise.
    public async Task<ChatRoomSummary> GetChatRoomAsync(Guid playerId, Guid chatroomId,
        CancellationToken cancellationToken)
    {
        return await ForChatRoomView(JoinedRooms(playerId).Where(cr => cr.Id == chatroomId), playerId)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new ChatException(404, "Chat room not found.");
    }
    
    public async Task SetSeenAsync(Guid playerId, Guid roomId, long seqId, CancellationToken token)
    {
        if (seqId <= 0)
            throw new ChatException(400, "Message sequence must be positive.");

        // Check membership and advance the cursor in one statement. Older requests are harmless.
        var rooms = await db.Database.SqlQueryRaw<long>($$"""
            WITH visible_room AS (
                SELECT r."{{nameof(ChatRoom.LastMessageSeqId)}}"
                FROM "{{nameof(AppDbContext.ChatRooms)}}" r
                WHERE r."{{nameof(ChatRoom.Id)}}" = {0} AND r."{{nameof(ChatRoom.DeletedAt)}}" IS NULL
                  AND (
                      (r."{{nameof(ChatRoom.Type)}}" = {{(int)ChatRoomType.DirectMessage}}
                       AND (r."{{nameof(ChatRoom.PlayerId1)}}" = {1} OR r."{{nameof(ChatRoom.PlayerId2)}}" = {1}))
                      OR (r."{{nameof(ChatRoom.Type)}}" = {{(int)ChatRoomType.Group}} AND EXISTS (
                          SELECT 1 FROM "{{nameof(AppDbContext.GroupMembers)}}" gm
                          WHERE gm."{{nameof(GroupMember.GroupId)}}" = r."{{nameof(ChatRoom.GroupId)}}"
                            AND gm."{{nameof(GroupMember.PlayerId)}}" = {1}
                      ))
                  )
            ), mark_seen AS (
                UPDATE "{{nameof(AppDbContext.ChatRoomMemberLastSeens)}}" AS seen
                SET "{{nameof(ChatRoomMemberLastSeen.LastSeenMessageSeqId)}}" = {2},
                    "{{nameof(ChatRoomMemberLastSeen.LastSeenAt)}}" = clock_timestamp()
                FROM visible_room
                WHERE seen."{{nameof(ChatRoomMemberLastSeen.RoomId)}}" = {0}
                  AND seen."{{nameof(ChatRoomMemberLastSeen.PlayerId)}}" = {1}
                  AND seen."{{nameof(ChatRoomMemberLastSeen.LastSeenMessageSeqId)}}" < {2}
                  AND visible_room."{{nameof(ChatRoom.LastMessageSeqId)}}" >= {2}
            )
            SELECT "{{nameof(ChatRoom.LastMessageSeqId)}}" AS "Value" FROM visible_room
            """, roomId, playerId, seqId).ToListAsync(token);

        if (rooms.Count == 0)
            throw new ChatException(404, "Chat room not found.");
        if (seqId > rooms[0])
            throw new ChatException(400, "Message sequence exceeds the room's latest message.");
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
                         (cr.PlayerId1 == targetPlayerId && cr.PlayerId2 == playerId)), playerId)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new ChatException(404, "Direct message room not found.");
    }
    
    // The chat room of a group the caller is a member of; 404 for other groups (as for rooms they can't see).
    public async Task<ChatRoomSummary> GetGroupRoomAsync(Guid playerId, Guid groupId,
        CancellationToken cancellationToken)
    {
        return await ForChatRoomView(db.ChatRooms
            .Where(cr => cr.Type == ChatRoomType.Group && cr.GroupId == groupId)
            .Where(cr => db.GroupMembers.Any(gm => gm.GroupId == groupId && gm.PlayerId == playerId)), playerId)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new ChatException(404, "Group chat not found, or you are not a member of the group.");
    }

    public async Task<List<Message>> BatchGetChatMessagesByIdsAsync(
        Guid playerId,
        Guid chatroomId,
        List<Guid> messageIds,
        CancellationToken cancellationToken)
    {
        if (messageIds.Count == 0 || messageIds.Count > 100)
            throw new ChatException(400, "Must request between 1 and 100 messages.");

        await AuthorizeMessageReadAsync(playerId, chatroomId, cancellationToken);
        var ids = messageIds.Distinct().ToArray();
        var query = db.Messages.AsNoTracking().Where(m => m.RoomId == chatroomId);
        var hits = await recentMessageCache.GetManyAsync(chatroomId, ids, cancellationToken);
        var cached = hits ?? [];
        if (cached.Count > 0)
        {
            // Apply the same stale/deleted text protection as history, without loading message bodies.
            var hitIds = cached.Select(m => m.Id).ToArray();
            var versions = await query.Where(m => hitIds.Contains(m.Id))
                .Select(m => new { m.Id, m.SeqId, m.MutationSeqId, m.EditedAt, m.DeletedAt })
                .ToDictionaryAsync(m => m.Id, cancellationToken);
            cached.RemoveAll(m => !versions.TryGetValue(m.Id, out var version) ||
                m.SeqId != version.SeqId || m.MutationSeqId != version.MutationSeqId ||
                m.EditedAt != version.EditedAt || m.DeletedAt != version.DeletedAt);
            await AttachSendersAsync(cached, cancellationToken);
        }

        var byId = cached.ToDictionary(m => m.Id);
        var missing = ids.Where(id => !byId.ContainsKey(id)).ToArray();
        if (missing.Length > 0)
        {
            var rows = await query.Where(m => missing.Contains(m.Id))
                .Include(m => m.Sender).ToListAsync(cancellationToken);
            if (hits != null && rows.Count > 0)
                await recentMessageCache.RepairPayloadsAsync(chatroomId, rows, cancellationToken);
            foreach (var row in rows)
                byId[row.Id] = row;
        }
        return ids.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
    }

    public async Task<List<MessageReactions>> GetReactionsAsync(Guid playerId, Guid roomId,
        List<Guid> messageIds, CancellationToken token)
    {
        if (messageIds.Count < 1 || messageIds.Count > reactionCache.MaxBatchSize)
            throw new ChatException(400, $"Must request between 1 and {reactionCache.MaxBatchSize} messages.");
        await AuthorizeMessageReadAsync(playerId, roomId, token);
        var ids = messageIds.Distinct().ToArray();
        var lookup = await reactionCache.GetManyAsync(roomId, ids, token);
        var missing = ids.Where(id => !lookup.Hits.ContainsKey(id)).ToArray();
        if (missing.Length == 0)
            return ids.Select(id => lookup.Hits[id]).ToList();

        var groups = await db.Messages.AsNoTracking()
            .Where(m => m.RoomId == roomId && m.DeletedAt == null && missing.Contains(m.Id))
            .Select(m => new MessageReactions(m.Id, m.Reactions.Where(r => r.DeletedAt == null)
                .OrderBy(r => r.Timestamp)
                .Select(r => new ReactionInfo(r.PlayerId, r.Emoji, r.Timestamp)).ToList()))
            .ToListAsync(token);
        // Only messages returned by the authorized query can seed the cache, including empty lists.
        await reactionCache.StoreManyAsync(roomId, lookup, groups, token);
        foreach (var group in groups)
            lookup.Hits[group.MessageId] = group;
        return ids.Where(lookup.Hits.ContainsKey).Select(id => lookup.Hits[id]).ToList();
    }

    public async Task AddReactionAsync(Guid playerId, Guid roomId, Guid messageId, string reaction,
        CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(reaction) || reaction.Length > 64)
            throw new ChatException(400, "Invalid reaction.");
        await chatPolicy.ValidateReactionAsync(playerId, roomId, reaction);
        const string sql = $$"""
            WITH advanced AS (
                UPDATE "{{nameof(AppDbContext.ChatRooms)}}" room
                SET "{{nameof(ChatRoom.LastReactionMutationSeqId)}}" = room."{{nameof(ChatRoom.LastReactionMutationSeqId)}}" + 1
                FROM "{{nameof(AppDbContext.Messages)}}" m
                WHERE room."{{nameof(ChatRoom.Id)}}" = {0}
                  AND room."{{nameof(ChatRoom.DeletedAt)}}" IS NULL
                  AND room."{{nameof(ChatRoom.DeactivatedAt)}}" IS NULL
                  AND m."{{nameof(Message.RoomId)}}" = room."{{nameof(ChatRoom.Id)}}"
                  AND m."{{nameof(Message.Id)}}" = {1}
                  AND m."{{nameof(Message.DeletedAt)}}" IS NULL
                  AND (
                      (room."{{nameof(ChatRoom.Type)}}" = {4}
                       AND {2} IN (room."{{nameof(ChatRoom.PlayerId1)}}", room."{{nameof(ChatRoom.PlayerId2)}}"))
                      OR (room."{{nameof(ChatRoom.Type)}}" = {5} AND EXISTS (
                          SELECT 1 FROM "{{nameof(AppDbContext.GroupMembers)}}" gm
                          WHERE gm."{{nameof(GroupMember.GroupId)}}" = room."{{nameof(ChatRoom.GroupId)}}"
                            AND gm."{{nameof(GroupMember.PlayerId)}}" = {2}
                      ))
                  )
                RETURNING room."{{nameof(ChatRoom.LastReactionMutationSeqId)}}"
            )
            INSERT INTO "{{nameof(MessageReaction)}}" (
                "{{nameof(MessageReaction.Id)}}", "{{nameof(MessageReaction.MessageId)}}", "{{nameof(MessageReaction.PlayerId)}}",
                "{{nameof(MessageReaction.Emoji)}}", "{{nameof(MessageReaction.Timestamp)}}", "{{nameof(MessageReaction.MutationSeqId)}}"
            )
            SELECT {6}, {1}, {2}, {3}, clock_timestamp(), "{{nameof(ChatRoom.LastReactionMutationSeqId)}}" FROM advanced
            RETURNING "{{nameof(MessageReaction.MutationSeqId)}}"
            """;
        List<long> result;
        try
        {
            result = await db.Database.SqlQueryRaw<long>(sql, roomId, messageId, playerId, reaction,
                (int)ChatRoomType.DirectMessage, (int)ChatRoomType.Group, Guid.CreateVersion7()).ToListAsync(token);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation &&
                                           ex.ConstraintName == "IX_MessageReaction_MessageId_PlayerId_Emoji")
        {
            // A duplicate rolls back the room increment along with the insert.
            return;
        }
        if (result.Count == 0)
            throw new ChatException(404, "Message not found or unavailable.");
        await reactionCache.InvalidateAndPublishAsync(roomId, messageId, result.Single(), added: true);
    }

    public async Task RemoveReactionAsync(Guid playerId, Guid roomId, Guid messageId, string reaction,
        CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        const string sql = $$"""
            WITH advanced AS (
                UPDATE "{{nameof(AppDbContext.ChatRooms)}}" room
                SET "{{nameof(ChatRoom.LastReactionMutationSeqId)}}" = room."{{nameof(ChatRoom.LastReactionMutationSeqId)}}" + 1
                WHERE room."{{nameof(ChatRoom.Id)}}" = {0}
                  AND room."{{nameof(ChatRoom.DeletedAt)}}" IS NULL
                  AND room."{{nameof(ChatRoom.DeactivatedAt)}}" IS NULL
                  AND (
                      (room."{{nameof(ChatRoom.Type)}}" = {4}
                       AND {2} IN (room."{{nameof(ChatRoom.PlayerId1)}}", room."{{nameof(ChatRoom.PlayerId2)}}"))
                      OR (room."{{nameof(ChatRoom.Type)}}" = {5} AND EXISTS (
                          SELECT 1 FROM "{{nameof(AppDbContext.GroupMembers)}}" gm
                          WHERE gm."{{nameof(GroupMember.GroupId)}}" = room."{{nameof(ChatRoom.GroupId)}}"
                            AND gm."{{nameof(GroupMember.PlayerId)}}" = {2}
                      ))
                  )
                RETURNING room."{{nameof(ChatRoom.Id)}}", room."{{nameof(ChatRoom.LastReactionMutationSeqId)}}"
            )
            UPDATE "{{nameof(MessageReaction)}}" r
            SET "{{nameof(MessageReaction.DeletedAt)}}" = clock_timestamp(),
                "{{nameof(MessageReaction.MutationSeqId)}}" = advanced."{{nameof(ChatRoom.LastReactionMutationSeqId)}}"
            FROM advanced JOIN "{{nameof(AppDbContext.Messages)}}" m
              ON m."{{nameof(Message.RoomId)}}" = advanced."{{nameof(ChatRoom.Id)}}"
            WHERE m."{{nameof(Message.Id)}}" = {1} AND m."{{nameof(Message.DeletedAt)}}" IS NULL
              AND r."{{nameof(MessageReaction.MessageId)}}" = m."{{nameof(Message.Id)}}"
              AND r."{{nameof(MessageReaction.PlayerId)}}" = {2} AND r."{{nameof(MessageReaction.Emoji)}}" = {3}
              AND r."{{nameof(MessageReaction.DeletedAt)}}" IS NULL
            RETURNING r."{{nameof(MessageReaction.MutationSeqId)}}"
            """;
        var result = await db.Database.SqlQueryRaw<long>(sql, roomId, messageId, playerId, reaction,
            (int)ChatRoomType.DirectMessage, (int)ChatRoomType.Group).ToListAsync(token);
        if (result.Count == 0)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw new ChatException(404, "Message not found or unavailable, or reaction not set.");
        }
        var sequence = result.Single();
        await transaction.CommitAsync(token);
        await reactionCache.InvalidateAndPublishAsync(roomId, messageId, sequence, added: false);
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
        db.ChatRoomMemberLastSeens.AddRange(
            new ChatRoomMemberLastSeen { RoomId = newRoom.Id, PlayerId = first, LastSeenAt = now },
            new ChatRoomMemberLastSeen { RoomId = newRoom.Id, PlayerId = second, LastSeenAt = now });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        } catch (DbUpdateException ex) when (DbException.IsUniqueViolation(ex))
        {
            throw new ChatException(409, "A direct message room between these two players already exists.");
        }
        await transaction.CommitAsync(cancellationToken);
        await Task.WhenAll(membershipCache.AddRoomAsync(newRoom.Id, playerId),
            membershipCache.AddRoomAsync(newRoom.Id, targetPlayerId));
        return (newRoom.Id, true);
    }

    // ---- Messages ----

    // History runs backward by sequence. Catch-up runs forward from the last sequence received.
    public async Task<Page<Message>> GetChatMessagesAsync(
        Guid playerId,
        Guid chatroomId,
        string? cursor,
        int? limit,
        CancellationToken cancellationToken,
        bool forward = false)
    {
        var take = Paging.ClampLimit(limit);
        long? seqId = long.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number
            : Paging.Decode(cursor, 1)?.Int(0);
        if (seqId is < 0)
            throw Paging.Invalid();
        await AuthorizeMessageReadAsync(playerId, chatroomId, cancellationToken);

        var query = db.Messages.AsNoTracking().Where(m => m.RoomId == chatroomId);
        if (forward)
        {
            var after = seqId ?? 0;
            var newer = await query
                .Include(m => m.Sender)
                .Where(m => m.SeqId > after)
                .OrderBy(m => m.SeqId)
                .Take(take + 1).ToListAsync(cancellationToken);
            return Paging.ToPage(newer, take, MessageCursor);
        }
        ChatRecentMessageCache.Snapshot? observed = null;
        if (seqId is { } before)
        {
            query = query.Where(m => m.SeqId < before);
        }
        else
        {
            observed = await recentMessageCache.GetRecentAsync(chatroomId, take + 1, cancellationToken);
            if (observed is { Messages.Count: > 0 } &&
                await GetCachedHistoryAsync(query, observed.Messages, take, cancellationToken) is { } cached)
                return cached;
            if (observed is { LastMessageSeqId: null })
            {
                var counters = await counterCache.GetAsync(chatroomId, cancellationToken);
                observed = observed with { LastMessageSeqId = counters.LastSeqId };
            }
        }
        var rows = await query
            .Include(m => m.Sender)
            .OrderByDescending(m => m.SeqId)
            .Take(take + 1)
            .ToListAsync(cancellationToken);
        if (observed is not null)
            await Task.WhenAll(
                recentMessageCache.RepairPayloadsAsync(chatroomId, rows, cancellationToken),
                recentMessageCache.RepairIndexAsync(chatroomId, observed, rows, rows.Count <= take, cancellationToken));
        return Paging.ToPage(rows, take, MessageCursor);
    }

    private static string MessageCursor(Message message) => message.SeqId.ToString(CultureInfo.InvariantCulture);

    private async Task<Page<Message>?> GetCachedHistoryAsync(IQueryable<Message> query, List<Message> cached, int take,
        CancellationToken token)
    {
        // Check lightweight row versions so a missed Redis write cannot expose stale or soft-deleted text.
        var versions = await query
            .OrderByDescending(m => m.SeqId)
            .Take(take + 1)
            .Select(m => new { m.Id, m.SeqId, m.MutationSeqId, m.EditedAt, m.DeletedAt })
            .ToListAsync(token);
        var count = Math.Min(versions.Count, take);
        if (cached.Count < count || cached.Count > versions.Count
            || cached.Take(count).Where((m, i) =>
                m.Id != versions[i].Id || m.SeqId != versions[i].SeqId ||
                m.MutationSeqId != versions[i].MutationSeqId || m.EditedAt != versions[i].EditedAt || m.DeletedAt != versions[i].DeletedAt).Any())
            return null;

        if (cached.Count > count)
            cached.RemoveRange(count, cached.Count - count);
        await AttachSendersAsync(cached, token);
        return new Page<Message>(cached, versions.Count > take ? MessageCursor(cached[^1]) : null);
    }

    private async Task AttachSendersAsync(List<Message> cached, CancellationToken token)
    {
        var senderIds = cached
            .Where(m => m.SenderId.HasValue)
            .Select(m => m.SenderId!.Value);
        var senders = await playerRepo.FindByIdsAsync(senderIds, token);
        foreach (var message in cached)
            if (message.SenderId is { } senderId)
                message.Sender = senders.GetValueOrDefault(senderId);
    }

    public async IAsyncEnumerable<ChatRoomEvent> ListenAsync(Guid playerId, [EnumeratorCancellation] CancellationToken token)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        lifetime.CancelAfter(TimeSpan.FromMinutes(5));
        await using var subscriptions = new ChatSubscriptions(redis);
        // Queue changes before taking the snapshot, including for players with no rooms yet.
        await subscriptions.WatchPlayerAsync(playerId);
        var initial = true;
        var nextHeartbeat = Environment.TickCount64;
        while (!lifetime.IsCancellationRequested)
        {
            if (Environment.TickCount64 >= nextHeartbeat)
            {
                // Reconcile periodically in case a publication was missed or the cached set expired.
                var joined = await JoinedRoomIdsAsync(playerId, token);
                var current = subscriptions.Rooms.ToHashSet();
                var removed = current.Except(joined).ToArray();
                await Task.WhenAll(removed.Select(subscriptions.RemoveAsync));
                await Task.WhenAll(joined.Except(current).Select(subscriptions.AddAsync));
                foreach (var id in removed)
                    yield return new ChatRoomEvent("unsubscribed", id);

                var counters = await counterCache.GetManyAsync(subscriptions.Rooms, token);
                foreach (var (id, values) in counters)
                    yield return RoomStatus(current.Contains(id) ? "heartbeat" : "ready", id, values);
                if (initial || counters.Count == 0)
                    yield return new ChatRoomEvent(initial ? "subscribed" : "heartbeat");
                initial = false;
                nextHeartbeat = Environment.TickCount64 + 15_000;
            }

            using var heartbeat = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            heartbeat.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(1, nextHeartbeat - Environment.TickCount64)));
            try
            {
                if (!await subscriptions.Events.WaitToReadAsync(heartbeat.Token))
                    yield break;
            }
            catch (OperationCanceledException) when (heartbeat.IsCancellationRequested) { continue; }
            if (!subscriptions.Events.TryRead(out var item))
                continue;

            if (item.RoomId is not { } roomId)
            {
                var change = JsonSerializer.Deserialize<ChatMembershipChange>(item.Payload.ToString(), JsonSerializerOptions.Web);
                if (change == null)
                    continue;
                if (!change.Joined)
                {
                    await subscriptions.RemoveAsync(change.RoomId);
                    yield return new ChatRoomEvent("unsubscribed", change.RoomId,
                        change.Deletion?.ToMessage(), change.Deletion?.SeqId, GroupId: change.GroupId);
                    continue;
                }

                await subscriptions.AddAsync(change.RoomId);
                var counters = await counterCache.GetManyAsync([change.RoomId], token);
                if (counters.TryGetValue(change.RoomId, out var values))
                    yield return RoomStatus("ready", change.RoomId, values);
                continue;
            }

            if (!subscriptions.IsCurrent(roomId, item.Source))
                continue;
            var signal = ChatRecentMessageCache.DecodeEvent(item.Payload);
            if (signal is { Kind: ChatRoomSignal.ReactionSet or ChatRoomSignal.ReactionUnset, MessageId: { } changedId })
            {
                yield return new ChatRoomEvent(signal.Kind, roomId, MessageId: changedId, ReactionSeqId: signal.ReactionSeqId);
            }
            else if (signal?.Message is { } message && message.RoomId == roomId)
            {
                var senderName = message.SenderId is { } senderId
                    ? (await playerRepo.FindByIdAsync(senderId, token))?.Name
                    : null;
                yield return new ChatRoomEvent(signal.Kind, roomId, message.ToMessage(), signal.LastSeqId, senderName);
            }
        }
    }

    private static ChatRoomEvent RoomStatus(string kind, Guid roomId, ChatRoomCounterCache.Counters counters) =>
        new(kind, roomId, LastSeqId: counters.LastSeqId, LastReactionMutationSeqId: counters.LastReactionMutationSeqId,
            LastMessageMutationSeqId: counters.LastMessageMutationSeqId);

    private async Task<HashSet<Guid>> JoinedRoomIdsAsync(Guid playerId, CancellationToken token)
    {
        var (cached, reservation) = await membershipCache.ReadRoomsAsync(playerId, token);
        if (cached != null)
            return cached;

        var query = JoinedRooms(playerId).Select(room => room.Id);
        var ids = await query.ToListAsync(token);
        if (reservation != null && !await membershipCache.RememberAsync(playerId, reservation, ids, token))
            return await query.ToHashSetAsync(token);
        return ids.ToHashSet();
    }

    // Returns the stored message ID, timestamp, and room sequence.
    public async Task<SentMessage> SendMessageAsync(
        Guid playerId,
        Guid chatroomId,
        MessageContentType contentType,
        string content,
        Guid? replyToMessageId,
        CancellationToken cancellationToken)
    {
        ValidateContent(content, contentType);
        await chatPolicy.CheckSendMessageAsync(playerId, chatroomId, cancellationToken);

        var messageId = Guid.CreateVersion7();
        // Updating the room row serializes sequence allocation for concurrent sends.
        var insert = db.Messages.FromSqlRaw($$"""
            WITH updated_room AS (
                UPDATE "{{nameof(AppDbContext.ChatRooms)}}"
                SET "{{nameof(ChatRoom.LastMessageSeqId)}}" = "{{nameof(ChatRoom.LastMessageSeqId)}}" + 1,
                    "{{nameof(ChatRoom.LastActivityAt)}}" = GREATEST("{{nameof(ChatRoom.LastActivityAt)}}", clock_timestamp())
                WHERE "{{nameof(ChatRoom.Id)}}" = {0}
                  AND "{{nameof(ChatRoom.DeletedAt)}}" IS NULL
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
                RETURNING "{{nameof(ChatRoom.Id)}}", "{{nameof(ChatRoom.LastMessageSeqId)}}", "{{nameof(ChatRoom.LastActivityAt)}}"
            ), sender_seen AS (
                UPDATE "{{nameof(AppDbContext.ChatRoomMemberLastSeens)}}" AS seen
                SET "{{nameof(ChatRoomMemberLastSeen.LastSeenMessageSeqId)}}" = updated_room."{{nameof(ChatRoom.LastMessageSeqId)}}",
                    "{{nameof(ChatRoomMemberLastSeen.LastSeenAt)}}" = updated_room."{{nameof(ChatRoom.LastActivityAt)}}"
                FROM updated_room
                WHERE seen."{{nameof(ChatRoomMemberLastSeen.RoomId)}}" = updated_room."{{nameof(ChatRoom.Id)}}"
                  AND seen."{{nameof(ChatRoomMemberLastSeen.PlayerId)}}" = {1}
            )
            INSERT INTO "{{nameof(AppDbContext.Messages)}}" (
                "{{nameof(Message.Id)}}", "{{nameof(Message.RoomId)}}", "{{nameof(Message.SeqId)}}", "{{nameof(Message.Type)}}",
                "{{nameof(Message.ContentType)}}", "{{nameof(Message.Content)}}", "{{nameof(Message.Timestamp)}}", "{{nameof(Message.SenderId)}}",
                "{{nameof(Message.ReplyToMessageId)}}"
            )
            SELECT {2}, "{{nameof(ChatRoom.Id)}}", "{{nameof(ChatRoom.LastMessageSeqId)}}", {{(int)MessageType.User}},
                   {3}, {4}, "{{nameof(ChatRoom.LastActivityAt)}}", {1}, {5}::uuid
            FROM updated_room
            RETURNING *;
            """, chatroomId, playerId, messageId, (int)contentType, content, replyToMessageId!).AsNoTracking();
        Message message;
        try
        {
            var inserted = await insert.ToListAsync(cancellationToken);
            message = inserted.SingleOrDefault() ?? throw new ChatException(409, "This chat room is closed.");
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation &&
                                           ex.ConstraintName == "FK_Messages_RoomReply")
        {
            throw new ChatException(404, "Original message not found in this room.");
        }

        await recentMessageCache.AddAsync(chatroomId, message);
        return new SentMessage(message.Id, message.Timestamp, message.SeqId, message.ReplyToMessageId);
    }

    // Reporting requires read access, even if posting in the conversation is disabled.
    public async Task ReportMessageAsync(string authId, Guid roomId, Guid messageId, string reason,
        CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > ChatModelLimits.ReportReasonMaxLength ||
            reason.Contains('\0'))
            throw new ChatException(400, $"Enter a report reason of 1–{ChatModelLimits.ReportReasonMaxLength} characters.");

        // Check membership and the message in the insert itself. Reports are private and do not
        // advance room counters or generate notifications.
        const string sql = $$"""
            INSERT INTO "{{nameof(MessageReport)}}" (
                "{{nameof(MessageReport.Id)}}", "{{nameof(MessageReport.MessageId)}}",
                "{{nameof(MessageReport.ReporterId)}}", "{{nameof(MessageReport.Reason)}}", "{{nameof(MessageReport.Timestamp)}}"
            )
            SELECT {0}, m."{{nameof(Message.Id)}}", reporter."{{nameof(Player.Id)}}", {2}, clock_timestamp()
            FROM "{{nameof(AppDbContext.Messages)}}" m
            JOIN "{{nameof(AppDbContext.ChatRooms)}}" room ON room."{{nameof(ChatRoom.Id)}}" = m."{{nameof(Message.RoomId)}}"
            JOIN "{{nameof(AppDbContext.Players)}}" reporter ON reporter."{{nameof(Player.AuthId)}}" = {1}
            WHERE reporter."{{nameof(Player.Status)}}" = {8}
              AND room."{{nameof(ChatRoom.DeletedAt)}}" IS NULL
              AND room."{{nameof(ChatRoom.Id)}}" = {3} AND m."{{nameof(Message.Id)}}" = {4}
              AND m."{{nameof(Message.Type)}}" = {5} AND m."{{nameof(Message.SenderId)}}" <> reporter."{{nameof(Player.Id)}}"
              AND m."{{nameof(Message.DeletedAt)}}" IS NULL
              AND (
                  (room."{{nameof(ChatRoom.Type)}}" = {6}
                   AND reporter."{{nameof(Player.Id)}}" IN (room."{{nameof(ChatRoom.PlayerId1)}}", room."{{nameof(ChatRoom.PlayerId2)}}"))
                  OR (room."{{nameof(ChatRoom.Type)}}" = {7} AND EXISTS (
                      SELECT 1 FROM "{{nameof(AppDbContext.GroupMembers)}}" gm
                      WHERE gm."{{nameof(GroupMember.GroupId)}}" = room."{{nameof(ChatRoom.GroupId)}}"
                        AND gm."{{nameof(GroupMember.PlayerId)}}" = reporter."{{nameof(Player.Id)}}"
                  ))
              )
            """;
        var inserted = await db.Database.ExecuteSqlRawAsync(sql,
            [Guid.CreateVersion7(), authId, reason.Trim(), roomId, messageId, (int)MessageType.User,
                (int)ChatRoomType.DirectMessage, (int)ChatRoomType.Group, (int)PlayerStatus.Active], token);
        if (inserted == 0)
            throw new ChatException(404, "This message is unavailable for reporting.");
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
        var edited = await MutateMessageAsync(playerId, chatroomId, messageId, newContent, contentType, cancellationToken);
        await recentMessageCache.UpdateAsync(chatroomId, edited);
        return new EditedMessage(edited.Id, edited.EditedAt!.Value, edited.MutationSeqId);
    }

    // The sender only. The message stays in the history as deleted, without its content.
    public async Task DeleteMessageAsync(
        Guid playerId,
        Guid chatroomId,
        Guid messageId,
        CancellationToken cancellationToken)
    {
        var deleted = await MutateMessageAsync(playerId, chatroomId, messageId, null, null, cancellationToken);
        await reactionCache.InvalidateAsync(chatroomId, messageId);
        await recentMessageCache.UpdateAsync(chatroomId, deleted);
    }

    // A null body means soft deletion. Only an authorized, successfully changed row advances the room.
    private async Task<Message> MutateMessageAsync(Guid playerId, Guid roomId, Guid messageId, string? content,
        MessageContentType? contentType, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var rows = await db.Messages.FromSqlRaw($$"""
            WITH advanced AS (
                UPDATE "{{nameof(AppDbContext.ChatRooms)}}" room
                SET "{{nameof(ChatRoom.LastMessageMutationSeqId)}}" = room."{{nameof(ChatRoom.LastMessageMutationSeqId)}}" + 1
                WHERE room."{{nameof(ChatRoom.Id)}}" = {0}
                  AND room."{{nameof(ChatRoom.DeletedAt)}}" IS NULL
                  AND room."{{nameof(ChatRoom.DeactivatedAt)}}" IS NULL
                  AND (
                      (room."{{nameof(ChatRoom.Type)}}" = {{(int)ChatRoomType.DirectMessage}}
                       AND {2} IN (room."{{nameof(ChatRoom.PlayerId1)}}", room."{{nameof(ChatRoom.PlayerId2)}}"))
                      OR (room."{{nameof(ChatRoom.Type)}}" = {{(int)ChatRoomType.Group}} AND EXISTS (
                          SELECT 1 FROM "{{nameof(AppDbContext.GroupMembers)}}" gm
                          WHERE gm."{{nameof(GroupMember.GroupId)}}" = room."{{nameof(ChatRoom.GroupId)}}"
                            AND gm."{{nameof(GroupMember.PlayerId)}}" = {2}
                      ))
                  )
                RETURNING room."{{nameof(ChatRoom.Id)}}", room."{{nameof(ChatRoom.LastMessageMutationSeqId)}}"
            )
            UPDATE "{{nameof(AppDbContext.Messages)}}" m
            SET "{{nameof(Message.MutationSeqId)}}" = advanced."{{nameof(ChatRoom.LastMessageMutationSeqId)}}",
                "{{nameof(Message.Content)}}" = COALESCE({3}::text, m."{{nameof(Message.Content)}}"),
                "{{nameof(Message.EditedAt)}}" = CASE WHEN {3}::text IS NULL THEN m."{{nameof(Message.EditedAt)}}"
                    ELSE GREATEST(clock_timestamp(), m."{{nameof(Message.EditedAt)}}" + interval '1 microsecond') END,
                "{{nameof(Message.DeletedAt)}}" = CASE WHEN {3}::text IS NULL THEN clock_timestamp() END
            FROM advanced
            WHERE m."{{nameof(Message.RoomId)}}" = advanced."{{nameof(ChatRoom.Id)}}"
              AND m."{{nameof(Message.Id)}}" = {1}
              AND m."{{nameof(Message.SenderId)}}" = {2}
              AND m."{{nameof(Message.Type)}}" = {{(int)MessageType.User}}
              AND ({4}::int IS NULL OR m."{{nameof(Message.ContentType)}}" = {4}::int)
              AND m."{{nameof(Message.DeletedAt)}}" IS NULL
            RETURNING m.*
            """, roomId, messageId, playerId, content!, ((int?)contentType)!).AsNoTracking().ToListAsync(token);
        if (rows.Count == 0)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw new ChatException(404, "Message not found, or you are not the sender");
        }
        var message = rows.Single();
        await transaction.CommitAsync(token);
        return message;
    }

    // ---- Helpers ----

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

    public async Task AuthorizeMessageReadAsync(Guid playerId, Guid chatroomId, CancellationToken token)
    {
        if (!await CanReadMessagesAsync(playerId, chatroomId, token))
            throw new ChatException(404, "Chat room not found.");
    }

    private async Task<bool> CanReadMessagesAsync(Guid playerId, Guid chatroomId, CancellationToken token)
    {
        var (cached, reservation) = await membershipCache.LookupAsync(chatroomId, playerId, token);
        if (cached is { } member)
            return member;

        if (reservation != null)
        {
            var ids = await JoinedRooms(playerId).Select(room => room.Id).ToListAsync(token);
            if (await membershipCache.RememberAsync(playerId, reservation, ids, token))
                return ids.Contains(chatroomId);
        }

        // Another reader is loading, Redis is unavailable, or membership changed during the fill.
        return await JoinedRooms(playerId).AnyAsync(room => room.Id == chatroomId, token);
    }

    private IQueryable<ChatRoom> JoinedRooms(Guid playerId) => db.ChatRooms
        .Where(cr => (cr.Type == ChatRoomType.DirectMessage && (cr.PlayerId1 == playerId || cr.PlayerId2 == playerId))
                     || (cr.Type == ChatRoomType.Group
                         && db.GroupMembers.Any(gm => gm.GroupId == cr.GroupId && gm.PlayerId == playerId)));

    private IQueryable<ChatRoomSummary> ForChatRoomView(IQueryable<ChatRoom> rooms, Guid queryPlayerId) => rooms
        .AsNoTracking()
        .Include(cr => cr.Player1)
        .Include(cr => cr.Player2)
        .Include(cr => cr.Group)
        .LeftJoin(db.Messages.Include(m => m.Sender),
            room => new { RoomId = room.Id, SeqId = room.LastMessageSeqId },
            message => new { message.RoomId, message.SeqId },
            (room, message) => new { room, message })
        .Join(db.ChatRoomMemberLastSeens,
            row => new { RoomId = row.room.Id, PlayerId = queryPlayerId },
            seen => new { seen.RoomId, seen.PlayerId },
            (row, seen) => new ChatRoomSummary(row.room, row.message, seen.LastSeenMessageSeqId));

    private async Task LockPlayersAsync(List<Guid> playerIds, CancellationToken token)
    {
        await DbLock.LockItemsAsync(db, "friend_service_player", playerIds, token);
    }
}

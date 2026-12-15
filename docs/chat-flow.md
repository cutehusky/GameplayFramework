# Chat caching and realtime delivery

PostgreSQL stores room membership, message history, reactions and seen cursors. Redis accelerates reads and distributes live changes. Redis Pub/Sub has no replay in this design. A client recovers by comparing room counters with its local state and fetching the missing data.

| Layer | Entry points |
| --- | --- |
| Transport | [REST and SSE](../Backend/RestfulAPI/Chat/ChatEndpoints.cs), [gRPC contract](../Backend/GrcpAPI/Chat/Dtos/chat.proto) |
| Backend | [ChatService](../Backend/Service/ChatModule/Services/ChatService.cs), [event records](../Backend/Service/ChatModule/Types/ChatRoomEvent.cs), [social membership rules](social-design.md) |
| Unity | [ChatApi](../Assets/Frameworks/Scripts/Core/Chat/ChatApi.cs), [session ChatService](../Assets/Frameworks/Scripts/Core/Chat/ChatService.cs), [room view model](../Assets/Frameworks/Scripts/Core/Chat/ChatRoomPageViewModel.cs) |

## Follow a message

1. A client posts to `/chat/rooms/{roomId}/messages`. The service validates the content and checks write access. Updating the room row serializes concurrent sends, advances the room sequence and updates activity. The insert and sender's seen update share the SQL operation. A reply must reference a message in the same room.
2. After the database write, the service passes the stored message to Redis. A Lua script advances the cached counter, updates the payload and recent index, trims the index and publishes to the room channel. Database commit and Redis publication are separate failure points.
3. Each listening device receives a room event. The sender can see the live echo before the send response. Unity merges by message ID and orders by room sequence, so both paths can supply the same message.
4. An edit or soft deletion updates the original position. Only the sender can perform these operations. Deleted snapshots omit the body. Deletion also invalidates reactions. Private reports require read access and produce no room event or counter change.

### Three independent room counters

| Status field | Advances on | Recovery when ahead of the client |
| --- | --- | --- |
| `LastSeqId` (room `LastMessageSeqId`) | New user message or system notice | Fetch forward from the last contiguous sequence. |
| `LastMessageMutationSeqId` | Edit or soft deletion | Batch-read loaded message IDs and quoted originals. |
| `LastReactionMutationSeqId` | Reaction addition or removal | Refresh reaction lists for loaded messages. |

These are per-room 64-bit values. A message's `SeqId` identifies its place in history. Its `MutationSeqId` identifies the version of that message. Comparing only the newest message position leaves a missed deletion undetected indefinitely in a quiet room.

## History and query costs

Room lists use descending `(LastActivityAt, Id)` keyset pagination. Within a room, use `GET /chat/rooms/{roomId}/messages`. The service reads one extra row to determine whether another page exists. The maximum page size is 100.

| Request | Order and boundary | Data path |
| --- | --- | --- |
| `?limit=30` | Newest first | Try the recent index and validate the visible rows against PostgreSQL. |
| `?limit=30&cursor=71` | Sequences below 71, descending | Read older rows directly from PostgreSQL. |
| `?limit=30&forward=true&cursor=100` | Sequences above 100, ascending | Read from PostgreSQL for gap recovery. Continue until caught up. |

Keep the older-page cursor separate from the forward progress marker. A reply preview loaded by ID must never move either cursor.

### Recent index and payloads

[ChatRecentMessageCache](../Backend/Service/ChatModule/Services/ChatRecentMessageCache.cs) uses the Redis hash tag `{chat_service:room:<roomId>:recent_msg}`. The braces keep room keys together in Redis Cluster. Append the following suffixes to that tag.

| Suffix | Structure | Lifetime |
| --- | --- | --- |
| `:ids` | Sorted set of message IDs scored by sequence | 600 seconds, refreshed on insert or index repair |
| `:messages:<messageId>` | Individual JSON snapshot | 600 seconds per payload write |
| `:counters` | Hash of the three room counters | 60 seconds, fixed expiry |
| `:msg:<messageId>:reactions` | Reaction list, including a known empty list | 600 seconds populated, 120 empty by default |
| `:msg:<messageId>:reaction_version` | Token guarding reaction fills | 900 seconds by default |
| `:events` | Pub/Sub channel | No retained history |

The sorted set bounds the number of indexed IDs. Payloads expire independently, so an evicted ID can still serve a quoted reply and an indexed ID can have a missing body. Edits and deletions replace payloads without reordering history.

**A warm first page still issues SQL.** The service compares ordered IDs, sequences, mutation versions and edit/deletion timestamps against a narrow query. It attaches sender information separately. A partial or stale page falls back to a full row query. This avoids serving old text when a deletion committed but Redis publication failed.

Repair checks the observed room head before replacing the index. A complete result can rebuild the set. A partial page replaces only the newest range, preserving older entries. Payload repair compares each version separately so a slow read cannot overwrite a newer cached edit. Lua compares mutation digits as decimal strings to preserve bigint precision.

`POST /chat/rooms/{roomId}/messages/batch` takes 1–100 IDs. It deduplicates, validates cached versions in one room-scoped query, fetches missing or stale rows together and returns found messages in distinct request order. Use it for quotes and mutation reconciliation.

### Membership and authorization

[ChatRoomMembershipCache](../Backend/Service/ChatModule/Services/ChatRoomMembershipCache.cs) stores a player's complete room set at `chat_service:player:<playerId>:room`. The `__loaded__` marker makes an empty set distinguishable from a miss.

1. A marked set answers both positive and negative membership checks for up to 60 seconds. An inaccessible room returns 404.
2. On a cold read, one reader obtains a 5-second reservation and loads the full set from PostgreSQL. Other readers can query the database directly. The fill checks its token and writes the marker last.
3. A grant or revocation cancels the reservation, updates membership and publishes on `player:<playerId>:member_change`. A grant only adds to an already loaded set. A lost reservation forces a recheck so a delayed fill cannot restore a removed membership.

Unlike the friend display cache, this set participates in read authorization. If post-commit invalidation fails, a stale grant may survive until expiry. A stream can also remain subscribed until reconciliation. The 15-second heartbeat can read the same cached membership, so it does not guarantee revocation within 15 seconds.

### Counters and reactions

[ChatRoomCounterCache](../Backend/Service/ChatModule/Services/ChatRoomCounterCache.cs) pipelines room hash reads and fetches all missing snapshots in one database query. Filling merges the maximum of each field with concurrent publications. Writes leave the existing expiry in place. Otherwise a busy room could keep a missed edit hidden by continually extending the hash lifetime.

[ChatReactionCache](../Backend/Service/ChatModule/Services/ChatReactionCache.cs) reads each list and its version together with `MGET`. The batch endpoint at `POST /chat/rooms/{roomId}/reactions/batch` queries only misses. A live message with zero reactions can seed an empty entry. An unknown or deleted message cannot.

For example, a reader sees version A and queries SQL. Another user removes a reaction. The writer deletes the list, rotates the token to B, advances the counter and publishes. The first reader's fill now fails the version check. This protects subsequent reads from a stale refill. A missed invalidation can still leave a cached list stale until expiry because reaction hits skip SQL validation.

## Listening and reconnecting

Unity opens one authenticated `GET /chat/events` SSE connection per signed-in session. The REST handler disables buffering and flushes each event. gRPC clients use the server-streaming `Listen` RPC. Each connection owns its own [ChatSubscriptions](../Backend/Service/ChatModule/Services/ChatSubscriptions.cs), even when devices share the backend Redis multiplexer.

1. Subscribe to player membership changes **before** reading joined rooms. Changes that race the initial snapshot can then queue during setup.
2. Subscribe to each room and read counters. Emit `ready` per available room, then `subscribed` to mark completion of the initial set, including the zero-room case.
3. Process membership and room events through a bounded channel of 128 entries. A leave detaches the room queue. The listener compares queue identity before forwarding a room event, rejecting queued events from a previous subscription even after a rapid rejoin.
4. About every 15 seconds, reread memberships, reconcile subscriptions and send room status. An empty set gets a roomless heartbeat after initialization. The server limits stream lifetime to five minutes. Reconnecting is part of normal operation.

| Event | Unity handling |
| --- | --- |
| `ready`, `heartbeat` | Store room status and compare counters with loaded state. A roomless heartbeat keeps an idle connection alive. |
| `subscribed` | Mark the initial set complete and prune missing rooms from retained histories and unread previews. |
| `new`, `edited`, `deleted` | Merge the snapshot, update previews and check for gaps. A deletion must also update quoted content. |
| `reaction_set`, `reaction_unset` | Use the message ID and reaction sequence to schedule a lookup. Ignore repeated sequences. A gap triggers a wider refresh. |
| `unsubscribed` | Drop room status, history, seen state and unread preview. Group deletion may include a final notice. |

When a queue fills or the Redis subscription connection fails, the backend completes the channel. Subscription setup failure can return 503. Unity resets a 45-second inactivity timer on each event. On normal closure, timeout or transient failure it clears subscription status and retries after 1.5 seconds. HTTP 401, 403 and 404 stop the listen loop for that session. Sign-out cancels outstanding session work and clears retained state.

### Worked recovery example

Suppose the open room has received through 100, with message mutation 7 and reaction mutation 12. Event 103 arrives first. Displaying 103 raises the highest observed position, while the contiguous position stays at 100. A heartbeat then reports `(103, 8, 14)`.

- Fetch forward from 100. Merge 101, 102 and the duplicate 103 by ID. Advance through 103 only after the gap closes.
- Read loaded rows and quoted originals in batches of 100 to find mutation 8. A deleted original may be older than the oldest visible page.
- Refresh loaded reaction lists because the reaction position jumped by two. Coalesce requests for the same IDs and queue another read if a change arrives during the lookup.

The room view model can start history loading before `ready`. It reconciles after subscription, preserving the older-page cursor. A fresh snapshot is the fallback when older servers omit mutation counters.

Unity treats a null `lastSeqId` as an absent counter, which is valid on events such as `subscribed` and reaction changes. For a gap, it captures the current target and requests up to 100 messages at a time. After each merge it searches the newest-first list for the first sequence above the contiguous position, then advances only through consecutive positions. A live event can close a gap while the request is in flight. Empty, non-advancing or final pages end the pass. The one-second recovery loop retries outstanding gaps. The room list separately refetches a loaded summary when a heartbeat advertises a newer message.

### Mutation recovery during concurrent reads

Unity tracks the highest observed message mutation separately from the last mutation it has applied. If mutation 10 arrives after 7, Unity can show the changed row immediately while keeping the applied position at 7. A status received during the initial history request cannot certify that request's contents.

The repair pass captures its target before fetching. It advances through that target only after all batches return every requested ID, including deletion tombstones. A failed or incomplete batch leaves the gap open for retry while forward history recovery can continue. A newer mutation received during repair either advances consecutively or leaves another gap for the next pass. Buffered changes reach the session history checkpoint only after merging. Reopening the room compares that checkpoint with the latest room status.

The chat list captures room mutation counters before requesting summaries. A heartbeat ahead of a loaded preview triggers a summary lookup even if the newest message position is unchanged.

### Reaction mutation gaps

The room view tracks two positions. The **observed** position is the highest reaction sequence advertised by a live event, `ready` or `heartbeat`. The **applied** position covers the currently loaded, non-deleted messages. Opening a room starts a fresh reaction cache. Messages loaded later fetch their own reactions.

1. A consecutive `reaction_set` or `reaction_unset` queues only the affected loaded message. A jump or a higher status counter invalidates all loaded reaction lists because the missing events could refer to any message. The UI clears invalidated counts while fetching.
2. One worker reads up to 100 IDs per request. An event for an ID already in flight queues that ID again. The older response cannot overwrite it. Deleted messages leave the queue and retry set.
3. A returned empty array confirms zero reactions. A missing ID, null list or failed request leaves the affected ID unresolved. The next `ready` or heartbeat retries those IDs even when the observed counter has not changed.
4. Only after history has loaded, the worker has exited and both the queue and retry set are empty does Unity advance the applied position. This confirms completion of client reads. The batch API does not return a database version, so a stale server cache can still affect results.

For example, start at 12 and receive 14. If 13 arrives for message A during the refresh and the response omits B, discard the in-flight result for A and fetch A again. Keep the applied position at 12 until B also succeeds. A heartbeat still advertising 14 retries B without repeating the whole refresh.

## Unity memory and unread state

Only rooms opened in the session retain paged history, a scroll anchor and offset, an older-page cursor and a mutation position. Background changes are collected by ID for the retained range and folded into the next snapshot. The session keeps one unread preview per unread conversation and batches player lookups. Navigating away leaves the stream running.

Unread count is `max(0, lastMessageSeqId - max(serverSeen, confirmedSeen, pendingSeen))`. This is a sequence difference, so system notices and deleted positions can affect it. Seen writes to `POST /chat/rooms/{roomId}/seen` are coalesced over 250 ms and survive page navigation. On failure Unity waits 3 seconds, clears the pending value and refreshes the unread indicator. A later seen update can try again. The backend checks membership, rejects nonpositive or future positions and only advances the stored cursor. An older device cannot move it backwards.

## Tuning and verification

[GameplayHostSetup](../Backend/Service/Hosting/GameplayHostSetup.cs) reads the following defaults. Check deployment overrides before comparing environments.

| Setting | Default | Trade-off |
| --- | --- | --- |
| `Chat:RecentMessageLimit` | 100 | A smaller index than the usual first page increases full-row fallbacks. Larger indexes retain more IDs per active room. |
| `Chat:ReactionCache:Enabled` | true | Disabling reads increases SQL work. Writers still invalidate for other hosts. |
| `Chat:ReactionCache:TtlSeconds` / `EmptyTtlSeconds` / `VersionTtlSeconds` | 600 / 120 / 900 | Balance repeated reads against stale results after failed invalidation. The version TTL must exceed both list TTLs. |
| `Chat:ReactionCache:MaxBatchSize` | 100 | Valid range is 1–100. Coordinate reductions with client batch sizes to avoid 400 responses. |
| `Chat:ReactionCache:MaxCachedReactionsPerMessage` | 500 | Larger lists bypass storage, limiting the size of each cached value. |

Suggested checks in a test environment:

| Scenario | What to verify |
| --- | --- |
| Read the first page twice, then remove one cached payload | Compare database bytes and latency for warm and fallback reads. The missing body should trigger repair without changing order. |
| Interrupt publication after an edit or deletion | A fresh history or batch read rejects stale text. Compare database and cached counters if the open view takes longer to converge. |
| Start with no rooms, join on another device, leave and rejoin | Observe initial `subscribed`, then `ready`, `unsubscribed` and a fresh `ready`. Check that the old queue cannot deliver after rejoin. |
| Disconnect during a burst, then reconnect | Confirm gap repair, unique IDs, correct quotes and reactions, and a stable scroll anchor. |
| Load many rooms on multiple devices | Measure subscription count, heartbeat latency, SQL misses per cycle, queue saturation and reconnect frequency. Distinguish routine five-minute rotations from early disconnects. |
| Browse many long histories in one session | Profile retained memory before and after sign-out. The Redis index limit does not cap Unity's retained pages. |

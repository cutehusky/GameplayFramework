# Matchmaking flow

This document describes how matchmaking works as implemented. It covers the path from a signed-in Unity client to a running dedicated server and through to the end of the match.

## Components

| Component | Code | Role |
| --- | --- | --- |
| Unity client | `AuthService`, `BackendMatchmakingService`, `DedicatedServerClientManagement`, `ClientManagement` | Signs in, initializes the player profile, enqueues a ticket, polls and confirms, then connects with a connection token. |
| REST API | `Backend/RestfulAPI` (`PlayerEndpoints`, `MatchmakingEndpoints`, `GameServerMatchEndpoints`) | Handles player requests (authenticated with a GoTrue JWT) and game-server callbacks (authenticated with a per-server bearer key). Serves the connection-token JWKS at `/.well-known/jwks.json`. |
| Cron worker | `Backend/CronWorker` (`MatchmakingScanner`, `MatchStartWorker`, `MatchCleanupWorker`, `MatchCompleteDeadlineWorker`, `GameServerCleanupWorker`, `OrphanCleanupWorker`) | Groups tickets, enforces deadlines, allocates servers, ends matches whose server is lost, and cleans up containers. Each loop runs every `Timeouts:WorkerScanIntervalSeconds` unless overridden per worker. |
| Redis | `RedisMatchmakingStore`, `GameServerHeartbeatStore`, `PlayerRepository` cache | Stores queues, tickets, the match view that players poll, deadline indexes, distributed locks, heartbeats, and the profile cache. |
| PostgreSQL | `AppDbContext` (`Players`, `Matches`, `MatchingPlayer`, `GameServers`) | Becomes the source of truth for a match once every player has confirmed and the worker persists it. |
| Docker | `DockerServerAllocator` | Runs one Unity dedicated-server container per match. |
| Unity dedicated server | `DedicatedServerManagement`, `ConnectionTokenVerifier` | Verifies connection tokens, reports the joined roster, sends heartbeats, reports leaves, and completes or force-cancels the match. |

## Identity

- The GoTrue JWT `sub` is the auth ID. `POST /players/initial` creates a `Players` row (`Id`, `AuthId`, `Name`) the first time it is called and returns the existing row after that.
- `Player.Id` is the gameplay ID. Ticket `playerId`, `MatchingPlayer.PlayerId`, `MATCH_PLAYER_IDS`, and the connection-token `sub` all use it.
- Every matchmaking endpoint resolves `sub` to `Player.Id` through `IPlayerRepository.FindByAuthIdAsync`, which caches profiles in Redis for 5 minutes. A caller with no profile gets `409 Initialize the player profile before matchmaking.`
- The Unity client calls `/players/initial` after every login, signup, OAuth sign-in, and auto-login. It stores the result in `AuthService.CurrentUser`. `GetCurrentUserAsync(forceRefresh: true)` reloads it from `GET /players/me/profile`.

## Status model

### Redis ticket (`status`)

| Status | Meaning |
| --- | --- |
| `enqueued` | In the queue sorted set, waiting to be grouped. |
| `matched` | Grouped into a `Waiting` match; the player must confirm. |
| `confirmed` | The player confirmed. |
| `cancel` | Terminal. `cancelReason` is `player cancel`, `match canceled`, `confirm timeout`, `start timeout`, or the match's cancel reason. |

### Match

| Status | Lives in | Meaning |
| --- | --- | --- |
| `Waiting` | Redis only | Group formed; players are confirming before `confirmDeadline`. |
| `Ready` | Redis, then PostgreSQL | All players confirmed. Waiting for allocation before `startDeadlineAt`. |
| `Starting` | Redis and PostgreSQL | Server allocated and endpoint published; players are connecting. |
| `InProgress` | PostgreSQL, mirrored to Redis | Server finalized with enough players. |
| `Completed` | PostgreSQL, mirrored to Redis | Server reported results. |
| `Cancelled` | Both | Terminal; see `cancelReason`. |

`MatchingPlayer.Status` is `Pending`, `Joined`, or `Leave`. A unique partial index (`IX_MatchingPlayer_ActivePlayerId`) on `Pending`/`Joined` rows prevents a player from being active in two persisted matches.

## Flow

```mermaid
sequenceDiagram
    participant C as Unity client
    participant API as REST API
    participant R as Redis
    participant W as Cron worker
    participant DB as PostgreSQL
    participant S as Unity server

    C->>API: POST /players/initial
    C->>API: POST /matchmaking/enqueue
    API->>R: ticket (enqueued) + queue entry
    loop every 1s
        C->>API: GET /matchmaking/{ticketId}
    end
    W->>R: group tickets -> match Waiting, tickets matched
    C->>API: POST /matchmake/{ticketId}/confirm
    API->>R: last confirm -> match Ready, start-queue + starting-deadlines entries
    W->>DB: persist Ready match + roster
    W->>S: docker create/start (env: match, roster, deadlines, key)
    S-->>W: ready file written
    W->>DB: match Starting
    W->>R: publish endpoint, Starting
    C->>API: GET /matchmaking/{ticketId}
    API-->>C: gameServerIp, gameServerPort, connectToken
    C->>S: connect with token
    S->>API: POST /matches/{id}/heartbeat (every 5s)
    S->>API: POST /matches/{id}/finalize
    API->>DB: InProgress or Cancelled
    S->>API: POST /matches/{id}/players/{playerId}/join (late join)
    S->>API: POST /matches/{id}/players/{playerId}/leave
    S->>API: POST /matches/{id}/complete or /cancel
```

### 1. Enqueue

`POST /matchmaking/enqueue` with `{"matchData": {...}}`. The client sends the fields of its match-data struct as a string dictionary.

- `matchData` is required, with at most 32 keys. Keys are 1–80 characters and values at most 1024.
- `IQueueSelector` picks the queue (`DefaultQueueSelector` always returns `default`), and the queue must exist in `Matchmaking:Queues`.
- The enqueue Lua script writes `ticket:{id}` with TTL `TicketTtlSeconds` and adds the ticket to `queue:{queue}`, scored by Redis time.
- The response is `{ "ticketId": "..." }`.

### 2. Grouping (cron)

`MatchmakingScanner` takes the queue lock for each queue and reads up to `ScanSize` of the oldest tickets. It drops stale entries from the queue. Then `IMatchmaking` (`RandomMatchmaking`: shuffle, one ticket per player, full chunks of `GroupSize` only) builds the groups.

For each group, the group script re-checks every ticket and then atomically:

- creates `match:{id}` with status `Waiting` and `confirmDeadline = now + ConfirmationTimeoutSeconds`;
- sets each ticket to `matched` with its `matchId` and adds it to `match:{id}:tickets`;
- removes the tickets from the queue;
- adds the match to `confirm-deadlines`.

### 3. Polling and confirmation

`GET /matchmaking/{ticketId}` is owner-only (`404` otherwise) and returns `no-store`. It returns the ticket plus `matchInfo`, which has `id`, `status`, `confirmDeadline`, `joinDeadlineAt` (connect-by time while `Starting`), `gameServerIp`, `gameServerPort` (a string), and `connectToken`. `gameServerIp`, `gameServerPort`, and `connectToken` are returned only when the ticket's status is `confirmed`. For any other ticket they are `null`, and they are always `null` for a cancelled match. The status code is `202` while the request is still pending and `200` once there is a token or a terminal or already-started state.

The Unity client polls every second:

- `status == "matched"` and the match is `Waiting`: it calls `POST /matchmake/{ticketId}/confirm` automatically.
- A `connectToken` is present: it returns `ServerInfo` and connects.
- The ticket or match is cancelled, or the match is already `InProgress`/`Completed`: the search fails, and the player must enqueue again.

The confirm script marks the ticket `confirmed`. When the last member confirms, the same script changes the match to `Ready` and sets `readyAt` and `startDeadlineAt = now + AllocationTimeoutSeconds`. It extends the TTLs, removes the match from `confirm-deadlines`, and adds it to both `start-queue` (the allocation to-do list) and `starting-deadlines` (the start deadline), both scored by `startDeadlineAt`. All of this is atomic.

### 4. Player cancel

`POST /matchmake/{ticketId}/cancel`:

- `enqueued`: takes the queue lock (5-second wait, `503` if busy), marks the ticket `cancel` (`player cancel`), and removes it from the queue.
- `matched` while the match is still `Waiting`: cancels the whole match (`some player cancel`). The caller's ticket gets `player cancel` and the others get `match canceled`. Those players see a cancelled ticket and must enqueue again.
- Any later state: `409`.

On the Unity client:

- `IMatchmakingService.CancelMatchmakingAsync()` stops the active search and cancels its ticket. If cancellation happens during enqueue, the client waits for the ticket ID so it can cancel the ticket.
- `CancelTicketAsync(ticketId)` cancels a specific ticket, and `CurrentTicketId` exposes the active one.
- `DedicatedServerClientManagement` cancels the search on application pause and destroy. While a search is active, it delays quitting through `Application.wantsToQuit` by up to 3 seconds so the cancel request can finish.

### 5. Confirmation timeout (cron)

`MatchmakingScanner` reads due `confirm-deadlines`. For each match still `Waiting` past its deadline, it cancels the match and all of its tickets with `confirm timeout`. Nothing has been written to PostgreSQL at this stage, and no server exists.

### 6. Persist and allocate (cron)

`MatchStartWorker` reads `start-queue` (the to-do list of matches waiting for a server, earliest deadline first) and calls `MatchStartService.ProcessAsync` under the match lifecycle lock (`lock:lifecycle:{matchId}`). If the start deadline has already passed, `ProcessAsync` does nothing and leaves the match to the deadline scan. Otherwise:

1. If no PostgreSQL row exists, it reads the Redis match. The match must be `Ready` and before its start deadline. It inserts `Matches` (`Ready`, `GroupSize` = roster size, `MinPlayers = min(MinPlayersToStart, GroupSize)`, `MatchData` from the oldest ticket) and one `Pending` `MatchingPlayer` per ticket. A duplicate insert is treated as already persisted.
2. It computes the deadlines:
   - `finalizeDeadline` = `StartDeadlineAt`.
   - `joinDeadline` = `finalizeDeadline - min(FinalizeGraceSeconds, (finalizeDeadline - readyAt) / 2)`.
3. If the match has no running server, `GameServerManager.AllocateServerAsync` does the following:
   - generates a server ID (v7) and a callback key (`gs_` plus base64 of the server ID and 32 random bytes);
   - inserts a `Pending` `GameServers` row with the SHA-256 hash of the key;
   - calls the allocator, bounded by the finalize deadline;
   - marks the row `Running` with the container ID, IP, and port.

   If a previous attempt left a server that isn't running, the worker detaches it first.
4. It moves the match from `Ready` to `Starting`. This only happens if the deadline has not passed and the server is still `Running`.
5. It registers the heartbeat credential in Redis and publishes the `Starting` match. The published match carries the endpoint (`gameServerIp`/`gameServerPort`), `startDeadlineAt`, and `joinDeadlineAt`. Publishing removes the match from `start-queue`; its `starting-deadlines` entry stays until the deadline scan or a final state handles it.

Any failure is logged, and the worker retries on the next tick.

### 7. Dedicated server container

`DockerServerAllocator` runs `docker create` with the labels `io.gameplayframework.server={serverId}` and `io.gameplayframework.scope={network}`. It publishes `{BindAddress}::7777/udp` and sets these environment variables:

| Variable | Value |
| --- | --- |
| `MATCH_ID`, `SERVER_ID` | Match and game-server IDs. |
| `MATCH_SERVER_KEY` | Callback bearer key, passed through the process environment rather than the command line. |
| `MATCH_GROUP_SIZE` | Number of roster players. |
| `MATCH_PLAYER_IDS` | Comma-separated `Player.Id` roster. |
| `MATCH_JOIN_DEADLINE`, `MATCH_FINALIZE_DEADLINE` | Unix milliseconds. |
| `MATCH_DATA` | JSON of the match data. |
| `GAMEPLAY_BACKEND_URL`, `MATCH_ALLOW_HTTP` | Callback base URL; HTTP is allowed only when set. |
| `CONNECTION_TOKEN_JWKS_URL`, `CONNECTION_TOKEN_ISSUER`, `CONNECTION_TOKEN_AUDIENCE` | Token verification settings. |
| `MATCH_READY_FILE` | `/tmp/gameplay-ready`; the allocator polls `docker exec test -f` until the file exists. |

On startup, `DedicatedServerManagement` requires every variable above; only `MATCH_ALLOW_HTTP` is optional (default `false`). There are no defaults and no standalone mode: the server only runs under the matchmaking backend. It checks that the IDs are non-empty GUIDs, the roster has `MATCH_GROUP_SIZE` distinct IDs, the join deadline is before the finalize deadline and the finalize deadline has not passed, `MATCH_DATA` is a JSON object of strings (exposed as `MatchData`), and the URLs are https (http only with `MATCH_ALLOW_HTTP=true`). If anything is missing or invalid, it logs every problem at once and quits with exit code 1. `DedicatedServerManagement`, `IJoinPolicy` and `ConnectionTokenVerifier` are compiled only into Dedicated Server builds (`#if UNITY_SERVER`), so a missing `SERVER_ID` is always fatal there; `DedicatedServerClientManagement` is compiled only into other builds (`#if !UNITY_SERVER`). Game code that uses either side needs the same guard. To run server code in the editor, switch the active build profile to Dedicated Server.

Once validated, it fetches the JWKS, starts the Netcode server on port 7777, writes the ready file, and starts the heartbeat.

### 8. Connection token and join

For a confirmed ticket, polling returns a `connectToken` while the Redis match is `Starting` and before the join deadline, and again while it is `InProgress` (for late join; the token then expires after `Timeouts:ConnectionTokenLifetimeSeconds` only). This is an RS256 JWT signed by `JwkService` with these claims:

- `iss`/`aud`: from `ConnectionTokens`;
- `sub`: `Player.Id`;
- `match_id`;
- `purpose`: `server_connect`;
- `jti`;
- `exp`: `min(now + ConnectionTokenLifetimeSeconds, joinDeadline)`.

`Timeouts:ConnectionTokenLifetimeSeconds` must be between 1 and 120. Each poll mints a new token.

The client sends the token as Netcode connection data. The server's approval callback accepts the connection only if all of these checks pass:

- `ConnectionTokenVerifier` validates the signature against the cached JWKS. If verification fails, the server refreshes the JWKS once, with refreshes throttled to one every 10 seconds.
- `iss`, `aud`, `purpose`, the time claims (±5 seconds of clock skew, lifetime ≤ 120 seconds), and **`match_id == MATCH_ID`** all match.
- `sub` is in `MATCH_PLAYER_IDS`.
- The join deadline has not passed, and the roster is not closed.
- The `jti` has not been used, and the player is not already connected or pending.

**Rejoin before finalize.** A player who disconnects before the roster closes is only removed from the connected list (`PlayerIdToClientId`). They can reconnect with a fresh token: `DedicatedServerClientManagement.RejoinDedicatedServer()` polls the last matched ticket, so it never enqueues a new one. Once the server closes the roster to call finalize, rejoin stops working:
- new connections are rejected;
- a connection approved just before the close is disconnected;
- a later disconnect counts as a departure and is reported as a leave once the match is in progress.

**Late join and rejoin after finalize.** Once the match is `InProgress`, any roster player who is not connected can connect with a fresh token: one who missed finalize (still `Pending`), or one who left (`Leave`). The server:
1. rejects every connection while completing, cancelling or exiting, and rejects a player whose leave report is still being sent (the client retries);
2. asks `DedicatedServerManagement.JoinPolicy`: `IJoinPolicy.CanRejoinAsync(playerId, ct)` for a player who left after the roster closed, or `IJoinPolicy.CanLateJoinAsync(playerId, ct)` for one who missed finalize (default `AllowJoinPolicy`, or `DenyJoinPolicy` to turn both off);
3. calls `POST /matches/{id}/players/{playerId}/join`, and approves the connection only on `204`.

Between the roster closing and the finalize response, all connections are still rejected.

If the client drops after the backend recorded the join, the server reports a leave. The client side is the same `RejoinDedicatedServer()` call.

**Rejoin after restarting the app.** When a search produces a server, `BackendMatchmakingService` writes the ticket ID and the owning `Player.Id` to `last-matched-ticket.json` in `Application.persistentDataPath`. After every sign-in, `AuthService` raises `SignedIn`, and `DedicatedServerClientManagement` (while `AutoRejoinOnSignIn` is true, the default) calls `TryRejoinSavedMatchAsync()`. It makes one `GET /matchmaking/{ticketId}`:
- the ticket has a game server IP, port and token: the client connects with them, raises `RejoinedSavedMatch`, and the server's normal approval decides (rejoin before finalize, or `IJoinPolicy` after it);
- the ticket is gone (any 4xx), cancelled, or its match is cancelled or completed, or the file belongs to another account: the file is deleted;
- anything else (for example the server is still being allocated, or the backend is unreachable): nothing happens and the file is kept for the next sign-in.

`RejoinAsync` also deletes the file when the match turns out to be cancelled or ended. Rejoin only works while the Redis ticket exists, so it is limited by the ticket TTL.

### 9. Finalize

The server waits until every roster player is connected or the join deadline passes. It then closes the roster and posts `POST /matches/{id}/finalize` with `[joinedPlayerIds]`, retrying every 400 ms until the finalize deadline.

The backend accepts a decision only while the match is `Starting` and before `StartDeadlineAt`:

- If `joined.Count > MinPlayers` (`MinimumPlayersMatchStart`), the match becomes `InProgress`. Joined players become `Joined`, and the others **stay `Pending`**: their tickets are not cancelled, they can still get tokens, and the server may admit them later (see late join). They keep an active membership until the match ends.
- Otherwise the match becomes `Cancelled` (`insufficient players`). Joined players become `Leave` (`match canceled`).

A retry with the same roster returns the stored decision, and a different roster returns `409`. The new state is published to Redis, which cancels the tickets when the match is cancelled. The response is `{"status": "inprogress" | "cancelled"}`. If the server gets `cancelled`, it exits.

If finalization never succeeds, the server exits at the finalize deadline, and the start-deadline worker cancels the match.

### 10. In progress

- **Heartbeat:** `POST /matches/{id}/heartbeat` with the `X-Game-Server-Id` header, every 5 seconds. A Lua script checks the key hash and match against the credential stored at `game_server:{serverId}:credential`, then writes `game_server:{serverId}:heartbeat` with a 30-second TTL. This uses Redis only and never touches PostgreSQL.
- **Leave:** when a client disconnects, the server posts `POST /matches/{id}/players/{playerId}/leave` with `{"reason": "disconnected"}`. The player moves from `Joined` to `Leave`, and retries are idempotent. If the last player leaves, the server completes the match.
- **Complete:** game code calls `CompleteMatchAsync(results)`, which posts `POST /matches/{id}/complete` with `{"results": ...}` (3 attempts). The backend stores the results, moves joined players to `Leave` (`match completed`) and still-`Pending` players to `Leave` (`not joined game server`), marks the server `Disposing`, and publishes `Completed`. A retry with the same results returns `204`, and different results return `409`. The server then exits.

### 11. Force cancel from the game server

`POST /matches/{id}/cancel` with `{"reason": "..."}` (1–200 characters) lets the Unity server end the match before it dies.

On the backend:

- It accepts matches that are `Ready`, `Starting`, or `InProgress`. The match becomes `Cancelled` with the reason, and every non-`Leave` player becomes `Leave` with the same reason.
- A `Running` server is marked `Disposing`, and the state is published to Redis, which cancels the tickets.
- A retry after cancellation returns `204`, and a completed match returns `409`.

On the server, `DedicatedServerManagement.CancelMatchAsync(reason)` makes 3 attempts within 10 seconds and then exits with code 1. It is called:

- on an exception in the managed-match flow (`server error: <ExceptionType>`);
- when the Netcode server stops on its own (`network server stopped unexpectedly`);
- on any unplanned `Application.Quit`, which the `wantsToQuit` hook catches (`server shutting down unexpectedly`);
- from game code on an unrecoverable error.

Planned exits (after complete, after a `cancelled` finalize decision, and on finalize timeout) skip it. A hard kill (`docker rm -f`, SIGKILL) or a native crash cannot send it; those matches rely on the deadlines and cleanup below.

## Game-server authentication

- **Bearer key:** each server gets its own key. PostgreSQL stores only its SHA-256 hash (`GameServers.CallbackKeyHash`), and lifecycle callbacks compare hashes in constant time.
- **Allowed server states:** callbacks require a `Running` server assigned to the match. `finalize`, `complete` and `cancel` also accept a server in `Disposing`/`Removed` when the match is already `Completed`/`Cancelled`, so a retry after a lost response still succeeds.
- **Locking:** callbacks take the match lifecycle lock (`503` if busy or lost, so the server should retry) and lock the `Matches` row with `FOR UPDATE`.
- **Heartbeats:** these authenticate only against the Redis credential, which has a 3-hour TTL and is removed with the server.

## Deadlines and cleanup

| Mechanism | Trigger | Effect |
| --- | --- | --- |
| Ticket TTL | `TicketTtlSeconds` | An unmatched ticket expires and is dropped from the queue on the next scan. Matched tickets and the match get a TTL of the confirm or allocation window plus `TicketTtlSeconds`. |
| Confirm timeout | `confirm-deadlines` due | `Waiting` match and tickets become `cancel` with `confirm timeout`. |
| Start timeout (Redis) | `starting-deadlines` due (holds every `Ready` and `Starting` match) | `MatchStartService.ProcessTimeoutAsync` runs under the lifecycle lock. The entry is removed only by the Redis sync after the timeout or a final state has been handled; an early return or failure leaves it for the next tick. A match with no PostgreSQL row is cancelled in Redis only. A persisted `Ready`/`Starting` match is cancelled in PostgreSQL (`start timeout`, pending/joined players become `Leave`), and its attached server is scheduled for removal in the same transaction (`start timeout`), then the state is mirrored to Redis. |
| Start timeout (PostgreSQL) | `Ready`/`Starting` past `StartDeadlineAt` | Same handler; covers matches whose Redis deadline entry was lost. |
| Complete deadline | `MatchCompleteDeadlineWorker` | Force-cancels `InProgress` matches whose `CompleteDeadlineAt` has passed without `/complete` (`complete timeout`): players move to `Leave`, Redis is synced, and the server is scheduled for removal. Processes up to `StartBatchSize` matches per tick, oldest deadline first. |
| Lost servers | `MatchCleanupWorker` | Force-cancels every `InProgress` match whose server is not `Running` any more (`game server stopped`), is older than `ServerMaxLifetimeMinutes` (`max lifetime exceeded`), or has an expired heartbeat once past `HeartbeatStartupGraceSeconds` (`game server heartbeat lost`). Players move to `Leave` and Redis is synced. For `max lifetime exceeded` and `game server heartbeat lost`, the server is then removed right away (container, heartbeat keys, `Removed`) instead of waiting out `ServerDisposeTimeoutMinutes`, because it will not exit by itself; if that fails it stays `Disposing` and `ServerCleanup` retries later. It does not depend on the server cleanup running first. |
| Server cleanup | `GameServerCleanupWorker` | Removes containers that have been `Disposing` for more than 10 minutes, `Running` for more than 3 hours, or `Pending` for more than 10 minutes. It also deletes their heartbeat keys and marks them `Removed`. |
| Orphan containers | `OrphanCleanupWorker`, every `OrphanScanIntervalSeconds` (60) | `RemoveOrphanServersAsync` lists this deployment's labelled containers (`ListManagedServersAsync`) and removes any whose server ID has no row or a `Removed` row. These come from a container created after its row was removed (match lock lost during allocation) or from a crashed worker. `Pending` rows are skipped, because the row is inserted before the container is created. |

Completion, force cancel, an `insufficient players` finalize and a start timeout only schedule removal (`ScheduleRemoveServerAsync`: `Disposing`). The Unity process exits by itself, and the cleanup worker removes the container about 10 minutes later. To replace a server that never reached `Running`, the start worker uses `DetachServerAsync`: it removes the container immediately and clears that server's `MatchId`, so the replacement can take it (`GameServers.MatchId` is unique). `RemoveServerAsync` also removes immediately but keeps the `MatchId`.

Every removal records `GameServers.StopReason` (the first reason wins): `match completed`, `match cancelled: <reason>`, `insufficient players`, `start timeout`, `replaced: not running`, `max lifetime exceeded`, or `allocation timeout`.

## Configuration

`Matchmaking` section (REST API and cron worker; values from `appsettings.json` and `compose.yaml`):

| Key | Default | Notes |
| --- | --- | --- |
| `ConfirmDeadlineBatchSize`, `StartBatchSize` | 100 | Batch size per tick. |
| `Queues:{id}:GroupSize` | 4 | Tickets per match. |
| `Queues:{id}:MinPlayersToStart` | 1 (2 in config) | Finalize needs **more than** `min(MinPlayersToStart, GroupSize)` joined players. |
| `Queues:{id}:ScanSize` | 100 | Oldest tickets read per scan (at least `GroupSize`). |
| `Queues:{id}:TicketTtlSeconds` | 60 (900 in config) | Queue lifetime of a ticket. |
| `Queues:{id}:ConfirmationTimeoutSeconds` | 30 | Confirm window. |
| `Queues:{id}:AllocationTimeoutSeconds` | 60 | Time from `Ready` to the start deadline; it bounds allocation, join, and finalize. |
| `Queues:{id}:FinalizeGraceSeconds` | 15 | Reserved before the start deadline for finalization (capped at half the window). |
| `Queues:{id}:MaxMatchDurationSeconds` | 0 = no limit (3600 in config) | Set at finalize as `CompleteDeadlineAt = StartedAt + this`. An `InProgress` match still running then is cancelled (`complete timeout`). Must be in the REST API's config, because finalize runs there. |
| `Docker:Image`, `Network`, `BackendUrl`, `AllowHttp`, `AdvertisedAddress`, `BindAddress`, `Executable` | | Container settings; `AdvertisedAddress` is the IP sent to clients. |

`Timeouts` section (REST API, cron worker and gRPC API; `TimeoutOptions`, validated at startup). Every timeout, TTL and interval that is not a per-queue rule lives here:

| Key | Default | Notes |
| --- | --- | --- |
| `WorkerScanIntervalSeconds` | 5 | Default tick for every cron loop. |
| `WorkerScanIntervalOverrides:{worker}` | (none) | Per-worker tick that replaces the default: `Matchmaking` (grouping, confirmation deadlines), `MatchStart` (start queue, start deadlines, persisted timeouts), `MatchCleanup` (in-progress matches whose server is lost), `CompleteDeadline` (in-progress matches past `CompleteDeadlineAt`), `ServerCleanup` (stale server rows), `OrphanCleanup` (containers without a live row; defaults to `OrphanScanIntervalSeconds` instead of the shared default). Unknown names fail startup. |
| `OrphanScanIntervalSeconds` | 60 | Default tick of the `OrphanCleanup` worker (an `OrphanCleanup` override wins). |
| `ServerMaxLifetimeMinutes` | 180 | A `Running` server older than this is stopped and its in-progress match cancelled (`max lifetime exceeded`); also the TTL of the server's Redis credential. |
| `ServerAllocationTimeoutMinutes` | 10 | A `Pending` server older than this is removed (`allocation timeout`). |
| `ServerDisposeTimeoutMinutes` | 10 | A `Disposing` server older than this is force-removed. |
| `ServerReadyPollMilliseconds` | 500 | Delay between ready-file checks during allocation. |
| `HeartbeatTtlSeconds` | 30 | Expiry of a server's heartbeat key; at least 10 (Unity sends one every 5 s). An expired key means the server is lost and its in-progress match is cancelled (`game server heartbeat lost`). |
| `HeartbeatStartupGraceSeconds` | 60 | A server younger than this is not judged by its heartbeat. |
| `QueueLockTimeoutSeconds` | 5 | Wait for the queue lock when a player cancels a ticket (503 after). |
| `ConnectionTokenLifetimeSeconds` | 60 | Connection-token lifetime, 1–120. |
| `PlayerProfileCacheTtlSeconds` | 300 | Redis cache lifetime of a player profile. |

`ConnectionTokens:Issuer` and `Audience` must match between the REST API and the Unity server environment. The confirm step runs in the REST API, so `AllocationTimeoutSeconds` comes from the REST API's queue config.

## Endpoint reference

| Endpoint | Auth | Purpose |
| --- | --- | --- |
| `POST /players/initial` | Player JWT | Create or return the gameplay profile. |
| `GET /players/me/profile` | Player JWT | Cached profile; `404` before initialization. |
| `POST /matchmaking/enqueue` | Player JWT | Create a ticket. |
| `GET /matchmaking/{ticketId}` | Player JWT, owner | Poll ticket and match info; mints the connection token. |
| `POST /matchmake/{ticketId}/confirm` | Player JWT, owner | Confirm a matched ticket. |
| `POST /matchmake/{ticketId}/cancel` | Player JWT, owner | Cancel a queued ticket or a still-waiting match. |
| `POST /matches/{matchId}/finalize` | Server key | Report the joined roster; returns the start decision. |
| `POST /matches/{matchId}/heartbeat` | Server key + `X-Game-Server-Id` | Redis-only liveness. |
| `POST /matches/{matchId}/players/{playerId}/join` | Server key | Late join or rejoin: `Pending` or `Leave` to `Joined` in an `InProgress` match, clearing `LeftAt` and `LeaveReason` and keeping the first `JoinedAt`. A retry returns `204`; a player active in another match returns `409`. |
| `POST /matches/{matchId}/players/{playerId}/leave` | Server key | Player left an in-progress match. |
| `POST /matches/{matchId}/complete` | Server key | Store results and end the match. |
| `POST /matches/{matchId}/cancel` | Server key | Force-cancel with a reason. |
| `GET /.well-known/jwks.json` | None | Public keys for connection tokens. |

### gRPC API

`Backend/GrcpAPI` (host port 17779 by default in Compose, HTTP/2 only) exposes the same operations over gRPC. It uses the same services, checks and configuration as the REST API: both compile `Backend/Shared/GameplayHostSetup.cs`, which registers the options, database, Redis, matchmaking services and GoTrue JWT authentication. Contracts are in `GrcpAPI/Protos`.

| gRPC method | REST equivalent | Auth |
| --- | --- | --- |
| `gameplay.players.Players/InitializePlayer` | `POST /players/initial` | Player JWT |
| `gameplay.players.Players/GetMyProfile` | `GET /players/me/profile` | Player JWT |
| `gameplay.matchmaking.Matchmaking/Enqueue` | `POST /matchmaking/enqueue` | Player JWT |
| `gameplay.matchmaking.Matchmaking/GetTicket` | `GET /matchmaking/{ticketId}` | Player JWT, owner |
| `gameplay.matchmaking.Matchmaking/ConfirmTicket` | `POST /matchmake/{ticketId}/confirm` | Player JWT, owner |
| `gameplay.matchmaking.Matchmaking/CancelTicket` | `POST /matchmake/{ticketId}/cancel` | Player JWT, owner |
| `gameplay.gameservers.GameServerMatches/Finalize` | `POST /matches/{matchId}/finalize` | Server key |
| `gameplay.gameservers.GameServerMatches/JoinPlayer` | `POST /matches/{matchId}/players/{playerId}/join` | Server key |
| `gameplay.gameservers.GameServerMatches/LeavePlayer` | `POST /matches/{matchId}/players/{playerId}/leave` | Server key |
| `gameplay.gameservers.GameServerMatches/Complete` | `POST /matches/{matchId}/complete` | Server key |
| `gameplay.gameservers.GameServerMatches/Cancel` | `POST /matches/{matchId}/cancel` | Server key |
| `gameplay.gameservers.GameServerMatches/Heartbeat` | `POST /matches/{matchId}/heartbeat` | Server key; `server_id` field instead of `X-Game-Server-Id` |
| `jwks.Jwks/GetPublicKeys` | `GET /.well-known/jwks.json` | None |

Differences from REST:
- Both kinds of credential go in `authorization: Bearer <token>` metadata: the GoTrue access token for players, `MATCH_SERVER_KEY` for game servers.
- IDs travel as strings in the message; an invalid GUID is `INVALID_ARGUMENT`.
- Errors map as 400 → `INVALID_ARGUMENT`, 401 → `UNAUTHENTICATED`, 403 → `PERMISSION_DENIED`, 404 → `NOT_FOUND`, 409 → `FAILED_PRECONDITION`, 429 → `RESOURCE_EXHAUSTED`, 503 → `UNAVAILABLE`.
- `Ticket.pending` replaces the `202 Accepted` status of `GET /matchmaking/{ticketId}`.
- Timestamps are Unix milliseconds, as in REST. `Complete.results` is a `google.protobuf.Value` and must be set (it may be a null value).
- Game servers still receive `GAMEPLAY_BACKEND_URL` for the REST API; the Unity client and server use REST.

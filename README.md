# GameplayFramework

GameplayFramework will provide a Unity client, an **ASP.NET Core gameplay backend**, and dedicated Unity servers in one repository. The framework will cover the path from signing in and finding friends to joining a match on an automatically allocated server.

## Feature list

- **Friend system** for sending and accepting friend requests and managing friend lists.
- **Direct chat** for one-to-one player messages and conversation history.
- **Groups** for creating groups, sending invitations, and managing membership.
- **Group chat** for messages and conversation history shared by group members.
- **Player management** through an admin dashboard for finding players, viewing profiles, and managing accounts.
- **Player and world state persistence** in the ASP.NET Core backend. Save and restore player data such as progression and inventory, along with shared world changes that need to survive sessions and server restarts.
- **Authentication** through GoTrue for sign-in and session tokens. The ASP.NET Core backend will provide the player and social APIs.
- **Matchmaking** for individual players and parties. The backend matches compatible tickets and requests a dedicated server for each match.
- **Automatic server allocation** to start or reserve a dedicated Unity server, wait for it to become ready, return connection details to players, and release it when the match ends. Unity Netcode for GameObjects carries gameplay traffic.
- **Resource version management** for tracking and distributing Addressables catalogs, asset bundles, and HybridCLR hot-update DLLs by build target. The Unity client checks for updates during startup and downloads the files it needs.

## Design guides

- [Friends, blocks and groups](docs/social-design.md) covers permissions, membership changes and their effects on chat.
- [Chat caching and realtime delivery](docs/chat-flow.md) covers Redis, history queries, streaming, recovery and Unity state.
- [Matchmaking flow](docs/matchmaking-flow.md) follows a player from sign-in through a match.

## Multiplayer flow

```mermaid
flowchart LR
    Client["Unity client"] -->|Player services and matchmaking| Backend["ASP.NET Core backend"]
    Backend -->|Allocate a server for the match| Server["Dedicated Unity server"]
    Backend -->|Return connection details| Client
    Client <-->|Netcode for GameObjects| Server
```

## Implementation checklist

- [x] Unity startup flow with resource download confirmation and retry
- [x] GoTrue email authentication and desktop Google and GitHub sign-in
- [x] HybridCLR DLL export and local Addressables distribution
- [ ] ASP.NET Core gameplay API in this repository
- [ ] Friend requests and friend lists
- [ ] Direct chat and message history
- [ ] Group membership and invitations
- [ ] Group chat and message history
- [ ] Admin dashboard for player management
- [ ] Backend save and load logic for player state and persistent world state
- [ ] Matchmaking for solo players and parties
- [ ] Automatic allocation and release of dedicated Netcode servers
- [ ] Version management for Addressables and hot-update DLL releases

The Unity API client is configured for a local gameplay API at `http://localhost:17778/`.

## Run Docker matchmaking locally

1. Install Unity's Linux Dedicated Server Build Support module. Build a Linux x86-64 **Dedicated Server** development player named `GameplayFramework.x86_64` into `Builds/DedicatedLinux`. Use the gameplay scene and matching Netcode prefabs for the client and server. The local development build can reach the backend over HTTP on the Compose network.
2. Build the image from the Linux player output, then start Compose with a signing key and a match callback secret.

   ```powershell
   docker build -t gameplay-dedicated:local -f docker/game-server/Dockerfile Builds/DedicatedLinux
   $env:Jwk__PrivateKey = node Backend/scripts/create-jwk.ts
   $env:MATCH_SERVER_API_KEY = [Convert]::ToHexString([System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
   docker compose up -d --build
   ```

   Keep both keys stable across restarts of the local stack. Set `DEDICATED_SERVER_IMAGE` to use a different image. The REST container uses the local Docker socket to manage dedicated servers.

   Compose starts the scheduled matchmaking scanner and server allocation worker in `cron-worker`. To run the worker directly, configure `ConnectionStrings__Postgres` for the gameplay database, start Redis and Docker, and use `dotnet run --project Backend/CronWorker`. Keep the queue settings aligned between the REST API and worker. [Worker settings](Backend/CronWorker/appsettings.json)

   For a gameplay database created before the game-server match constraint, apply [the unique match ID upgrade](Backend/Service/Migrations/20261209_unique_game_server_match.sql) before running allocation.
3. Use `DedicatedServerClientManagement.Instance.ConnectToDedicatedServer(matchData)` from the signed-in client. By default, four compatible tickets form a proposal and the client confirms its ticket automatically. The server is allocated once all four confirm. The dedicated server finalizes when the group connects or when the connection window closes. The backend requires at least two joined players. Call `DedicatedServerManagement.Instance.CompleteMatchAsync()` when gameplay ends. The server also completes the match when its last player disconnects.

When upgrading an existing gameplay database, drain old matches and apply [the matchmaking migration](Backend/Service/Migrations/20261209_matchmaking_v2.sql) before starting the new backend. Fresh local Compose databases use the current EF schema. Redis v3 uses new keys, so players with old queue tickets must enqueue again. Rebuild the dedicated-server image for the new callback protocol. Keep `MATCH_SERVER_API_KEY` stable so allocation retries derive the same credential. For a Redlock deployment, configure `Matchmaking__RedlockPrimaries__0`, `__1`, and `__2` with independent Redis primaries. Local Compose uses a single Redis lease.

## Run locally

Use **Unity 6000.3.19f1** and **Docker with Docker Compose**.

1. From the repository root, start the local services.

   ```sh
   docker compose up -d
   ```

2. Open the project in Unity, install the [Unity UI plugins](#unity-ui-plugins), and let Unity finish importing packages.
3. Open [`BooststrapScene.unity`](Assets/Scenes/BooststrapScene.unity), enter Play Mode, and select **Start**. For a standalone build, use this scene as the startup scene in the active Build Profile. Replace the old `SampleScene.unity` entry if it still appears there.
4. Sign up with email or sign in. If you enabled email confirmation, open the [local Mailpit inbox](http://localhost:18025), follow the confirmation link, and return to the game to sign in.

| Service | Default local address | Purpose |
| --- | --- | --- |
| GoTrue | `http://localhost:9999` | Authentication and session tokens |
| REST API | `http://localhost:17778` | Gameplay API used by Unity |
| gRPC API | `http://localhost:17779` | Gameplay API over HTTP/2 |
| Mailpit | `http://localhost:18025` | Captures local confirmation emails |
| Nginx CDN | `http://localhost:8888` | Serves Addressables output from `ServerData/` |
| PostgreSQL | `localhost:5432` | Authentication database |
| Redis | `localhost:6379` | Available to backend services |
| RustFS | API `localhost:9000`, console `localhost:9001` | Local object storage |

If a host port is unavailable, set `REST_API_HOST_PORT`, `GRPC_API_HOST_PORT`, or `MAILPIT_HOST_PORT` in `.env`. If you change the REST port, update the Unity API URL to match.

For desktop OAuth, enable Google or GitHub in [`compose.yaml`](compose.yaml) using the corresponding `GOTRUE_EXTERNAL_*_ENABLED`, `GOTRUE_EXTERNAL_*_CLIENT_ID`, and `GOTRUE_EXTERNAL_*_SECRET` environment variables. Register `http://localhost:9999/callback` with the provider. To use an OAuth-only login screen, set `GOTRUE_EXTERNAL_EMAIL_ENABLED=false` and enable at least one desktop OAuth provider.

## Unity gameplay API transport

REST is the default. To use the local HTTP/2 server, set the address before login or automatic session restore.

```csharp
AuthService.Instance.GrpcUrl = "http://localhost:17779";
```

Set `GrpcUrl` to `null` before the next login to return to REST. Use HTTPS outside local development. WebGL players use REST. GoTrue authentication stays on HTTP in both modes.

After login, `AuthService.Instance.ApiClient` exposes `Players`, `Friends`, `Groups`, `Chat`, and `Matchmaking` through shared interfaces. Existing static API calls use the same selection. The gRPC clients share one channel per session, including the chat event stream.

The source contracts live in `Backend/GrcpAPI/<service>/Dtos`. On Windows, restore the backend with the .NET 10 SDK to install Grpc.Tools 2.64.0, then regenerate and commit the Unity sources after changing a contract.

```powershell
dotnet restore Backend/GrcpAPI/GrcpAPI.csproj
./Tools/GenerateUnityGrpc.ps1
```

## Unity UI plugins

Install these separately after cloning. Git ignores local imports under `Assets/Plugins/`.

- [Unity AnimationUI](https://github.com/DhafinFawwaz/Unity-AnimationUI)
- [Unity UI Rounded Corners](https://github.com/kirevdokimov/Unity-UI-Rounded-Corners)
- [LoopScrollRect](https://github.com/qiankanglai/LoopScrollRect)
- [Dark UI theme](https://assetstore.unity.com/packages/package/199010)

## Build and serve updates

1. Select the build target you want to test. For a code update, run **Tools → Hot Update → Compile and Export DLLs**. The exporter writes the DLLs as `.bytes` assets under `Assets/HotReloadBuild/` and registers them in the `HotUpdate` Addressables group. At startup the player looks up `HotUpdate.dll.bytes`.
2. For a resource update, edit the assets in the appropriate Addressables groups. Use the remote build and load paths for content intended to come from the CDN.
3. Build Addressables for that target with **Build Remote Catalog** enabled. The local profile writes remote output under `ServerData/[BuildTarget]` and loads it from `http://localhost:8888/[BuildTarget]`.
4. Use **Use Existing Build** in the Addressables Play Mode Script menu to test the built catalog and bundles. Unity Editor already has the hot-update assembly loaded, so test DLL loading in a HybridCLR-enabled player build.

## Project layout

| Path | Contents |
| --- | --- |
| [`Assets/Frameworks/Scripts/Core/Bootstrap/`](Assets/Frameworks/Scripts/Core/Bootstrap) | Startup steps, download confirmation, and retry state |
| [`Assets/Frameworks/Scripts/Core/Auth/`](Assets/Frameworks/Scripts/Core/Auth) | Login form, GoTrue client, OAuth callback, and backend API client |
| [`Assets/Frameworks/Scripts/HotUpdate/`](Assets/Frameworks/Scripts/HotUpdate) | Example code built into the hot-update assembly |
| [`Assets/Frameworks/Editor/`](Assets/Frameworks/Editor) | Hot-update DLL export tooling |
| [`Assets/AddressableAssetsData/`](Assets/AddressableAssetsData) | Catalog, profile, and bundle group settings |
| [`docker/`](docker) | Local auth and CDN tooling |

### Chat stress client

The same paired-player flow runs over REST with SSE (default) or gRPC with server streaming. Both use GoTrue over HTTP. To test gRPC, install the Node dependencies and select the transport before running the commands below.

```powershell
npm ci --prefix Backend/scripts
$env:CHAT_TRANSPORT = "grpc"
$env:CHAT_GRPC = "http://localhost:17779"
```

The client loads the server's Players and Chat protos directly. Each player waits for the gRPC `subscribed` event before loading rooms. To compare transports with the same accounts, set `CHAT_TRANSPORT` to `rest` and `SIGNUP` to `0` for the second run.

Use Node.js 25 from the repository root against a disposable local stack. The first run creates numbered accounts such as `chat-load-1@example.com`. GoTrue must auto-confirm signups. Accounts, rooms, read receipts and messages persist.

```powershell
$env:CHAT_PASSWORD = [guid]::NewGuid().ToString()
$env:USERS = "20"
$env:SIGNUP = "1"
node Backend/scripts/chat-stress.ts

# Reuse the same accounts and password for the measured run.
$env:SIGNUP = "0"
$env:MESSAGES = "100"
$env:INTERVAL_MS = "200"
node Backend/scripts/chat-stress.ts
```

Keep the password to reuse these accounts across sessions. Change `CHAT_PREFIX` (default `chat-load`) for a fresh cohort. Set `CHAT_AUTH` and `CHAT_API` to override the local GoTrue and REST URLs on ports 9999 and 17778. Use dedicated test services only.

Each pair starts 100 ms apart (`RAMP_MS`). Each player initializes their profile, opens the event stream and loads the chat list. One player finds or creates the direct room. Both load history, resolve senders, fetch existing reactions, exchange text messages and coalesce seen updates. Defaults are 2 users (must be even), 10 sends each and 500 ms between a response and the next send. Runs should finish within the access token lifetime. The client does not refresh tokens or reconnect streams.

The report includes per-operation latency percentiles, successful sends per second over the whole run including setup, and unique peer deliveries. Errors or missing deliveries after a five-second grace period cause a nonzero exit. After installing dependencies, run `npm test --prefix Backend/scripts` for isolated REST and gRPC tests.

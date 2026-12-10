// Server-only: compiled into Dedicated Server builds (UNITY_SERVER) and the editor; excluded from client player builds.
#if UNITY_SERVER || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Utils;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Networking;

namespace Frameworks.Scripts.Core.Networks
{
    public class DedicatedServerManagement : ServerManagement<DedicatedServerManagement>
    {
        public ushort Port { get; private set; }
        public string ConnectionTokenJwksUrl { get; private set; }
        public string ServerId { get; private set; }
        // MATCH_DATA from the backend (the match's queue data).
        public IReadOnlyDictionary<string, string> MatchData { get; private set; }

        private string _tokenIssuer;
        private string _tokenAudience;
        private string _publicJwks;
        private DateTime _nextKeyRefresh;
        private DateTime _lastKeyRefreshAttempt;
        private readonly SemaphoreSlim _keyRefreshLock = new(1, 1);
        private readonly Dictionary<string, long> _consumedTokens = new();
        private readonly Dictionary<ulong, string> _approvedPlayers = new();
        private Guid _matchId;
        private Uri _backendUrl;
        private string _serverKey;
        private int _groupSize;
        private DateTimeOffset? _connectionCutoff;
        private DateTimeOffset _finalizeDeadline;
        private readonly HashSet<Guid> _rosterPlayerIds = new();
        private readonly HashSet<string> _departedPlayers = new();
        private bool _matchStarted;
        private bool _rosterClosed;
        private bool _completing;
        private bool _cancelling;
        // True once every backend-provided setting validated; nothing talks to the backend otherwise.
        private bool _isConfigured;
        // Set before every intentional exit so the quit hook does not force-cancel the match.
        private bool _exitRequested;
        private string _readyFile;
        private const int MaxCancelReasonLength = 200;
        
        // Decides late joins (missed finalize) and rejoins (left after the roster closed) after finalize.
        public IJoinPolicy JoinPolicy { get; set; } = new AllowJoinPolicy();
        // Clients admitted after finalize; the backend has already recorded them as joined.
        private readonly HashSet<ulong> _lateJoinClients = new();
        // Players whose leave report is still being sent; they cannot rejoin until it settles.
        private readonly HashSet<string> _leavesInFlight = new();
        // How long an in-progress match may stay empty (no connected or approving players) before it completes,
        // so a dropped player can rejoin or a missing one can still late-join.
        public TimeSpan EmptyMatchGracePeriod { get; set; } = TimeSpan.FromSeconds(60);
        private DateTimeOffset _completeWhenEmptyAt;
        private bool _emptyWatchRunning;

        public Dictionary<string, ulong> PlayerIdToClientId { get; } = new();
        public Dictionary<ulong, string> ClientIdToPlayerId { get; } = new();
        
        public override void Start()
        {
            // A dedicated server build only runs as a backend-allocated match server:
            // every setting the backend injects is required.
            var serverId = Environment.GetEnvironmentVariable("SERVER_ID");
            var errors = string.IsNullOrWhiteSpace(serverId)
                ? new List<string> { "SERVER_ID is required." }
                : ReadBackendSettings(serverId);
            if (errors.Count > 0)
            {
                FailStartup(errors);
                return;
            }
            _isConfigured = true;

            ClientManagement.GetOrCreateNetworkManager();
            base.Start();
            Port = CliUtils.GetArgValue<ushort>("-port", 7777);

            var manager = NetworkManager.Singleton;
            manager.NetworkConfig.ConnectionApproval = true;
            manager.ConnectionApprovalCallback = (request, response) =>
            {
                response.Pending = true;
                ApproveConnectionAsync(request, response).Forget();
            };
            manager.OnClientConnectedCallback += clientId =>
            {
                if (_approvedPlayers.Remove(clientId, out var playerId))
                {
                    var lateJoin = _lateJoinClients.Remove(clientId);
                    // An initial-roster approval that finished after the roster closed was not in the finalize roster.
                    if (_rosterClosed && !lateJoin)
                    {
                        NetworkManager.Singleton.DisconnectClient(clientId, "The match roster is closed.");
                        return;
                    }
                    PlayerIdToClientId[playerId] = clientId;
                    ClientIdToPlayerId[clientId] = playerId;
                    _departedPlayers.Remove(playerId);
                }
            };
            manager.OnClientDisconnectCallback += clientId =>
            {
                // A late joiner who drops before finishing the connection is already joined on the backend.
                if (_lateJoinClients.Remove(clientId) 
                    && _approvedPlayers.Remove(clientId, out var lateId))
                {
                    _departedPlayers.Add(lateId);
                    if (_matchStarted)
                        HandleDepartureAsync(lateId, destroyCancellationToken).Forget();
                    return;
                }
                
                _approvedPlayers.Remove(clientId);
                if (ClientIdToPlayerId.Remove(clientId, out var playerId))
                {
                    if (PlayerIdToClientId.TryGetValue(playerId, out var mappedId) && mappedId == clientId)
                        PlayerIdToClientId.Remove(playerId);
                    // Before the roster closes for finalize, a dropped player is just "not connected"
                    // and may rejoin with a fresh connection token. After that, the departure is final.
                    if (!_rosterClosed)
                    {
                        Debug.Log($"Player {playerId} disconnected before finalize; rejoin allowed until the roster closes.");
                        return;
                    }
                    _departedPlayers.Add(playerId);
                    if (_matchStarted)
                        HandleDepartureAsync(playerId, destroyCancellationToken).Forget();
                }
            };
            manager.OnServerStopped += _ =>
            {
                _approvedPlayers.Clear();
                _lateJoinClients.Clear();
                ClientIdToPlayerId.Clear();
                PlayerIdToClientId.Clear();
                // The network server stopping on its own means the match cannot continue.
                if (!_exitRequested && !_completing)
                    CancelMatchAsync("network server stopped unexpectedly").Forget();
            };
            Application.wantsToQuit += OnWantsToQuit;
            RunManagedMatchAsync(destroyCancellationToken).Forget();
        }

        public void StartDedicatedServer()
        {
            InitTransport(Port);
            if (!NetworkManager.Singleton.StartServer())
                throw new InvalidOperationException("Unity could not start the dedicated server.");
        }

        private async UniTask RunManagedMatchAsync(CancellationToken cancellationToken)
        {
            try
            {
                await RefreshPublicKeysAsync(cancellationToken);
                StartDedicatedServer();
                await File.WriteAllTextAsync(_readyFile, string.Empty, cancellationToken);

                HeartbeatAsync(cancellationToken).Forget();
                while (PlayerIdToClientId.Count < _groupSize && DateTimeOffset.UtcNow < _connectionCutoff)
                    await UniTask.Delay(250, ignoreTimeScale: true, cancellationToken: cancellationToken);

                _rosterClosed = true;
                var payload = Newtonsoft.Json.JsonConvert.SerializeObject(PlayerIdToClientId.Keys.ToArray());
                while (DateTimeOffset.UtcNow < _finalizeDeadline)
                {
                    var result = await SendBackendAsync("finalize", payload, cancellationToken);
                    if (result.Status == 200)
                    {
                        var decision = JsonUtility.FromJson<FinalizeResponse>(result.Body);
                        _matchStarted = decision.status == "inprogress";
                        // The backend already cancelled the match for insufficient players.
                        if (!_matchStarted) RequestExit(0);
                        else
                        {
                            foreach (var playerId in _departedPlayers.ToArray())
                                ReportLeaveAsync(playerId, cancellationToken).Forget();
                            if (PlayerIdToClientId.Count == 0) CompleteWhenEmptyAsync(cancellationToken).Forget();
                        }
                        return;
                    }
                    await UniTask.Delay(400, ignoreTimeScale: true, cancellationToken: cancellationToken);
                }
                // The backend start-timeout worker cancels the match after the finalize deadline.
                RequestExit(1);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                await CancelMatchAsync($"server error: {exception.GetType().Name}");
            }
        }

        /// <summary>
        /// Force-cancels the match on the backend (POST /matches/{id}/cancel) and exits.
        /// Call this from game code on an unrecoverable error instead of completing with partial results.
        /// </summary>
        public async UniTask CancelMatchAsync(string reason)
        {
            if (!_isConfigured || _completing || _cancelling || _exitRequested) return;
            _cancelling = true;
            _matchStarted = false;
            _rosterClosed = true;
            reason = string.IsNullOrWhiteSpace(reason) ? "server error" : reason.Trim();
            if (reason.Length > MaxCancelReasonLength) reason = reason.Substring(0, MaxCancelReasonLength);
            Debug.LogWarning($"Cancelling match {_matchId:D}: {reason}");

            // Not tied to destroyCancellationToken: this runs while the app is shutting down.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                var payload = JsonUtility.ToJson(new ReasonRequest { reason = reason });
                for (var attempt = 0; attempt < 3; attempt++)
                {
                    var response = await SendBackendAsync("cancel", payload, timeout.Token);
                    if (response.Status is 204 or 400 or 401 or 404 or 409) break;
                    if (attempt < 2)
                        await UniTask.Delay(500, ignoreTimeScale: true, cancellationToken: timeout.Token);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception exception) { Debug.LogException(exception); }
            finally
            {
                RequestExit(1);
            }
        }

        private bool OnWantsToQuit()
        {
            if (_exitRequested) 
                return true;
            // An unplanned quit (signal, editor stop, game code calling Application.Quit) cancels the match first.
            if (!_cancelling) 
                CancelMatchAsync("server shutting down unexpectedly").Forget();
            return false;
        }

        private void RequestExit(int exitCode)
        {
            _exitRequested = true;
            Application.wantsToQuit -= OnWantsToQuit;
            Application.Quit(exitCode);
        }

        public override void OnInstanceDestroy()
        {
            base.OnInstanceDestroy();
            Application.wantsToQuit -= OnWantsToQuit;
        }

        public async UniTask CompleteMatchAsync(Newtonsoft.Json.Linq.JToken results = null)
        {
            if (!_matchStarted || _completing || _cancelling) return;
            _completing = true;
            var completionToken = destroyCancellationToken;
            var exitCode = 1;
            try
            {
                var payload = Newtonsoft.Json.JsonConvert.SerializeObject(new { results });
                for (var attempt = 0; attempt < 3; attempt++)
                {
                    var response = await SendBackendAsync("complete", payload, completionToken);
                    if (response.Status == 204)
                    {
                        exitCode = 0;
                        return;
                    }
                    if (response.Status is 400 or 401 or 404 or 409) break;
                    if (attempt < 2)
                        await UniTask.Delay(1000, ignoreTimeScale: true, cancellationToken: completionToken);
                }
            }
            catch (OperationCanceledException) when (completionToken.IsCancellationRequested) { }
            catch (Exception exception) { Debug.LogException(exception); }
            finally
            {
                _matchStarted = false;
                if (!completionToken.IsCancellationRequested)
                    RequestExit(exitCode);
            }
        }

        private async UniTask ReportLeaveAsync(string playerId, CancellationToken cancellationToken)
        {
            var payload = JsonUtility.ToJson(new ReasonRequest { reason = "disconnected" });
            _leavesInFlight.Add(playerId);
            try
            {
                for (var attempt = 0; attempt < 3; attempt++)
                {
                    // The player came back before the report went out: nothing to report.
                    if (PlayerIdToClientId.ContainsKey(playerId)) return;
                    var response = await SendBackendAsync($"players/{Uri.EscapeDataString(playerId)}/leave", payload, cancellationToken);
                    if (response.Status is 204 or 401 or 404 or 409) return;
                    await UniTask.Delay(500, ignoreTimeScale: true, cancellationToken: cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
            finally
            {
                _leavesInFlight.Remove(playerId);
            }
        }

        private async UniTask HandleDepartureAsync(string playerId, CancellationToken cancellationToken)
        {
            await ReportLeaveAsync(playerId, cancellationToken);
            if (!cancellationToken.IsCancellationRequested && PlayerIdToClientId.Count == 0)
                await CompleteWhenEmptyAsync(cancellationToken);
        }

        // Completes the match once it has stayed empty for EmptyMatchGracePeriod; any join in the meantime stops it.
        private async UniTask CompleteWhenEmptyAsync(CancellationToken cancellationToken)
        {
            // Each new departure restarts the grace period.
            _completeWhenEmptyAt = DateTimeOffset.UtcNow + EmptyMatchGracePeriod;
            if (_emptyWatchRunning)
                return;
            _emptyWatchRunning = true;
            try
            {
                while (_matchStarted && !_completing && !_cancelling && !_exitRequested)
                {
                    if (PlayerIdToClientId.Count > 0 || _approvedPlayers.Count > 0)
                        return;
                    if (DateTimeOffset.UtcNow >= _completeWhenEmptyAt)
                    {
                        await CompleteMatchAsync();
                        return;
                    }
                    await UniTask.Delay(1000, ignoreTimeScale: true, cancellationToken: cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
            finally
            {
                _emptyWatchRunning = false;
            }
        }

        private async UniTask HeartbeatAsync(CancellationToken cancellationToken)
        {
            try
            {
                // Redis-only liveness signal; the backend keeps it out of PostgreSQL.
                while (!cancellationToken.IsCancellationRequested && !_cancelling && !_exitRequested)
                {
                    var response = await SendBackendAsync("heartbeat", "{}", cancellationToken);
                    if (_matchStarted && (response.Status is 401 or 409)) return;
                    await UniTask.Delay(5000, ignoreTimeScale: true, cancellationToken: cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        }

        private async UniTask<(long Status, string Body)> SendBackendAsync(string operation, string json,
            CancellationToken cancellationToken)
        {
            using var request = new UnityWebRequest(new Uri(_backendUrl, $"/matches/{_matchId:D}/{operation}"),
                UnityWebRequest.kHttpVerbPOST);
            request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json ?? "{}"));
            request.downloadHandler = new DownloadHandlerBuffer();
            request.timeout = 3;
            request.redirectLimit = 0;
            request.SetRequestHeader("Content-Type", "application/json");
            request.SetRequestHeader("Authorization", "Bearer " + _serverKey);
            request.SetRequestHeader("X-Game-Server-Id", ServerId);
            try
            {
                await request.SendWebRequest().WithCancellation(cancellationToken);
                return (request.responseCode, request.downloadHandler.text);
            }
            catch (UnityWebRequestException)
            {
                Debug.LogWarning($"Match {operation} callback returned {request.responseCode}.");
                cancellationToken.ThrowIfCancellationRequested();
                return (request.responseCode, null);
            }
        }

        [Serializable]
        private struct ReasonRequest { public string reason; }

        [Serializable]
        private struct FinalizeResponse { public string status; }

        public bool VerifyToken(string token, out string playerId)
        {
            return VerifyRosterToken(token, out playerId, out _, out _);
        }

        private bool VerifyRosterToken(string token, out string playerId, out string tokenId, out long expiresAt)
        {
            return ConnectionTokenVerifier.VerifyToken(token, _publicJwks, _tokenIssuer, _tokenAudience,
                       _matchId, out playerId, out tokenId, out expiresAt)
                   && _rosterPlayerIds.Contains(Guid.Parse(playerId));
        }

        // Reads and validates every variable the allocator injects. Returns all problems at once.
        private List<string> ReadBackendSettings(string serverId)
        {
            var errors = new List<string>();
            string Required(string name)
            {
                var value = Environment.GetEnvironmentVariable(name);
                if (string.IsNullOrWhiteSpace(value))
                {
                    errors.Add($"{name} is required.");
                    return null;
                }
                return value.Trim();
            }

            if (!Guid.TryParse(serverId, out var parsedServerId) || parsedServerId == Guid.Empty)
                errors.Add("SERVER_ID must be a non-empty GUID.");
            ServerId = serverId.Trim();

            var matchIdValue = Required("MATCH_ID");
            if (matchIdValue != null && (!Guid.TryParse(matchIdValue, out _matchId) || _matchId == Guid.Empty))
                errors.Add("MATCH_ID must be a non-empty GUID.");

            var allowHttpValue = Environment.GetEnvironmentVariable("MATCH_ALLOW_HTTP");
            var allowInternalHttp = false;
            if (!string.IsNullOrWhiteSpace(allowHttpValue) && !bool.TryParse(allowHttpValue.Trim(), out allowInternalHttp))
                errors.Add("MATCH_ALLOW_HTTP must be true or false.");

            var backendValue = Required("GAMEPLAY_BACKEND_URL");
            if (backendValue != null &&
                (!Uri.TryCreate(backendValue, UriKind.Absolute, out _backendUrl) ||
                 (_backendUrl.Scheme != Uri.UriSchemeHttps && !(allowInternalHttp && _backendUrl.Scheme == Uri.UriSchemeHttp))))
            {
                _backendUrl = null;
                errors.Add("GAMEPLAY_BACKEND_URL must be an absolute https URL (http only with MATCH_ALLOW_HTTP=true).");
            }

            _serverKey = Required("MATCH_SERVER_KEY");

            var groupSizeValue = Required("MATCH_GROUP_SIZE");
            if (groupSizeValue != null &&
                (!int.TryParse(groupSizeValue, NumberStyles.None, CultureInfo.InvariantCulture, out _groupSize) || _groupSize < 1))
                errors.Add("MATCH_GROUP_SIZE must be a positive integer.");

            var playerIdsValue = Required("MATCH_PLAYER_IDS");
            if (playerIdsValue != null)
            {
                foreach (var value in playerIdsValue.Split(','))
                {
                    if (!Guid.TryParse(value.Trim(), out var playerId) || playerId == Guid.Empty || !_rosterPlayerIds.Add(playerId))
                    {
                        errors.Add("MATCH_PLAYER_IDS must be distinct, non-empty GUIDs separated by commas.");
                        break;
                    }
                }
                if (_groupSize >= 1 && _rosterPlayerIds.Count != _groupSize)
                    errors.Add("MATCH_PLAYER_IDS does not match MATCH_GROUP_SIZE.");
            }

            var hasJoin = TryReadDeadline("MATCH_JOIN_DEADLINE", out var joinDeadline, errors);
            var hasFinalize = TryReadDeadline("MATCH_FINALIZE_DEADLINE", out _finalizeDeadline, errors);
            if (hasJoin && hasFinalize)
            {
                if (joinDeadline >= _finalizeDeadline)
                    errors.Add("MATCH_JOIN_DEADLINE must be before MATCH_FINALIZE_DEADLINE.");
                else if (_finalizeDeadline <= DateTimeOffset.UtcNow)
                    errors.Add("MATCH_FINALIZE_DEADLINE has already passed.");
                _connectionCutoff = joinDeadline;
            }

            var matchDataValue = Required("MATCH_DATA");
            if (matchDataValue != null)
            {
                try
                {
                    MatchData = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, string>>(matchDataValue)
                                ?? throw new FormatException();
                }
                catch (Exception)
                {
                    errors.Add("MATCH_DATA must be a JSON object of strings.");
                }
            }

            ConnectionTokenJwksUrl = Required("CONNECTION_TOKEN_JWKS_URL");
            if (ConnectionTokenJwksUrl != null &&
                (!Uri.TryCreate(ConnectionTokenJwksUrl, UriKind.Absolute, out var jwksUri) ||
                 (jwksUri.Scheme != Uri.UriSchemeHttps &&
                  !(jwksUri.Scheme == Uri.UriSchemeHttp && (jwksUri.IsLoopback ||
                    (allowInternalHttp && _backendUrl != null && jwksUri.Authority == _backendUrl.Authority))))))
                errors.Add("CONNECTION_TOKEN_JWKS_URL must be https (http only on loopback or the backend host with MATCH_ALLOW_HTTP=true).");
            _tokenIssuer = Required("CONNECTION_TOKEN_ISSUER");
            _tokenAudience = Required("CONNECTION_TOKEN_AUDIENCE");
            _readyFile = Required("MATCH_READY_FILE");
            return errors;
        }

        private static void FailStartup(List<string> errors)
        {
            Debug.LogError("Dedicated server cannot start without its matchmaking backend settings:\n- " +
                           string.Join("\n- ", errors));
            Application.Quit(1);
        }

        private static bool TryReadDeadline(string variable, out DateTimeOffset deadline, List<string> errors)
        {
            if (TryReadDeadline(variable, out deadline))
                return true;
            errors.Add($"{variable} must be Unix milliseconds.");
            return false;
        }

        private static bool TryReadDeadline(string variable, out DateTimeOffset deadline)
        {
            deadline = default;
            if (!long.TryParse(CliUtils.GetEnvVarValue<string>(variable), NumberStyles.None, CultureInfo.InvariantCulture,
                    out var milliseconds) || milliseconds > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds())
                return false;
            deadline = DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
            return true;
        }

        // Initial joins are open until the roster closes for finalize.
        private bool AcceptingInitialJoins => !_rosterClosed;
        // Late joins are open while the match is in progress and not shutting down.
        private bool AcceptingLateJoins => _matchStarted && !_completing && !_cancelling && !_exitRequested;
        private bool AcceptingJoins => AcceptingInitialJoins || AcceptingLateJoins;

        private async UniTask ApproveConnectionAsync(NetworkManager.ConnectionApprovalRequest request,
            NetworkManager.ConnectionApprovalResponse response)
        {
            response.Approved = false;
            response.Reason = "Invalid or expired connection token.";
            try
            {
                if (!AcceptingJoins || request.Payload == null || request.Payload.Length == 0 || request.Payload.Length > 4096)
                    return;
                var destroyToken = this.GetCancellationTokenOnDestroy();
                await RefreshPublicKeysAsync(destroyToken);
                var manager = NetworkManager.Singleton;
                bool StillPending() => AcceptingJoins && manager.IsListening && manager.IsServer && response.Pending &&
                                       manager.PendingClients.ContainsKey(request.ClientNetworkId);
                if (!StillPending())
                    return;
                var token = System.Text.Encoding.UTF8.GetString(request.Payload);
                if (!VerifyRosterToken(token, out var playerId, out var tokenId, out var expiresAt))
                {
                    // A rotated signing key may not be in the cached JWKS yet.
                    await RefreshPublicKeysAsync(destroyToken, true);
                    if (!VerifyRosterToken(token, out playerId, out tokenId, out expiresAt))
                        return;
                }
                if (!StillPending())
                    return;

                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var expired = new List<string>();
                foreach (var entry in _consumedTokens)
                    if (entry.Value <= now - 5)
                        expired.Add(entry.Key);
                foreach (var id in expired)
                    _consumedTokens.Remove(id);
                if (_consumedTokens.ContainsKey(tokenId) ||
                    PlayerIdToClientId.ContainsKey(playerId) 
                    || _approvedPlayers.ContainsValue(playerId))
                    return;

                var lateJoin = !AcceptingInitialJoins;
                if (lateJoin)
                {
                    // Reserve the token and player while the policy and backend are consulted.
                    _consumedTokens[tokenId] = expiresAt;
                    _approvedPlayers[request.ClientNetworkId] = playerId;
                    var admitted = false;
                    try
                    {
                        // A pending leave report could land after the join and undo it; let the client retry.
                        response.Reason = "Leaving the match is still being recorded. Try again shortly.";
                        if (_leavesInFlight.Contains(playerId))
                            return;
                        // Left after the roster closed -> rejoin; never connected at finalize -> late join.
                        var rejoining = _departedPlayers.Contains(playerId);
                        response.Reason = rejoining ? "Rejoin is not allowed." : "Late join is not allowed.";
                        var allowed = rejoining
                            ? await JoinPolicy.CanRejoinAsync(playerId, destroyToken)
                            : await JoinPolicy.CanLateJoinAsync(playerId, destroyToken);
                        if (!allowed || !StillPending())
                            return;
                        response.Reason = "The match rejected the late join.";
                        var joined = await SendBackendAsync($"players/{Uri.EscapeDataString(playerId)}/join", "{}",
                            destroyToken);
                        if (joined.Status != 204)
                            return;
                        if (!StillPending())
                        {
                            // Recorded as joined but the client is gone: report the departure.
                            _departedPlayers.Add(playerId);
                            HandleDepartureAsync(playerId, destroyToken).Forget();
                            return;
                        }

                        admitted = true;
                    }
                    finally
                    {
                        if (!admitted) _approvedPlayers.Remove(request.ClientNetworkId);
                    }

                    _lateJoinClients.Add(request.ClientNetworkId);
                }
                else
                {
                    if (_connectionCutoff is { } cutoff && DateTimeOffset.UtcNow >= cutoff)
                        return;
                }

                _consumedTokens[tokenId] = expiresAt;
                _approvedPlayers[request.ClientNetworkId] = playerId;
                response.Approved = true;
                response.CreatePlayerObject = manager.NetworkConfig.PlayerPrefab != null;
                response.Reason = string.Empty;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Debug.LogWarning($"Connection approval failed: {ex.GetType().Name}");
            }
            finally
            {
                response.Pending = false;
            }
        }

        private async UniTask RefreshPublicKeysAsync(CancellationToken cancellationToken, bool force = false)
        {
            await _keyRefreshLock.WaitAsync(cancellationToken);
            try
            {
                var now = DateTime.UtcNow;
                if ((!force && now < _nextKeyRefresh) || now < _lastKeyRefreshAttempt.AddSeconds(10))
                    return;
                // Throttle failed fetches as well, so connection attempts cannot flood the backend.
                _lastKeyRefreshAttempt = now;
                _nextKeyRefresh = now.AddSeconds(10);
                using var request = UnityWebRequest.Get(ConnectionTokenJwksUrl);
                request.timeout = 5;
                request.redirectLimit = 0;
                await request.SendWebRequest().WithCancellation(cancellationToken);
                if (request.result != UnityWebRequest.Result.Success)
                    throw new InvalidOperationException("Could not retrieve connection-token public keys.");
                _publicJwks = request.downloadHandler.text;
                _nextKeyRefresh = DateTime.UtcNow.AddMinutes(5);
            }
            finally
            {
                _keyRefreshLock.Release();
            }
        }
    }
}
#endif

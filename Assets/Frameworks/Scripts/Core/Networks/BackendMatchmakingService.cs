using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Auth.Services;
using Frameworks.Scripts.Utils;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Frameworks.Scripts.Core.Networks
{
    public class BackendMatchmakingService : IMatchmakingService
    {
        private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
        // Survives app restarts so a returning player can get back into their match.
        private const string LastMatchedTicketFile = "last-matched-ticket.json";
        private CancellationTokenSource _activeSearch;
        private UniTaskCompletionSource _searchFinished;

        public bool IsMatchmaking => _activeSearch != null;
        public Guid? CurrentTicketId { get; private set; }
        public Guid? LastMatchedTicketId { get; private set; }

        public async UniTask<ServerInfo> StartMatch<T>(T matchData, CancellationToken cancellationToken = default)
            where T : struct
        {
            if (IsMatchmaking)
                throw new InvalidOperationException("A matchmaking search is already active.");

            using var search = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var finished = new UniTaskCompletionSource();
            _activeSearch = search;
            _searchFinished = finished;
            Guid? ticketId = null;
            try
            {
                // Let explicit cancellation finish enqueue so we can cancel the returned ticket.
                ticketId = await EnqueueAsync(matchData, cancellationToken);
                CurrentTicketId = ticketId;
                var server = await PollForServerAsync(ticketId.Value, search.Token);
                await SaveLastMatchedTicketAsync(ticketId.Value);
                return server;
            }
            finally
            {
                if (search.IsCancellationRequested && ticketId is { } id)
                    await TryCancelTicketAsync(id);
                CurrentTicketId = null;
                _activeSearch = null;
                _searchFinished = null;
                finished.TrySetResult();
            }
        }

        public async UniTask<ServerInfo> RejoinAsync(CancellationToken cancellationToken = default)
        {
            if (LastMatchedTicketId is not { } ticketId)
                throw new InvalidOperationException("There is no match to rejoin.");
            // The backend mints a new token while the match is Starting (until the join deadline)
            // and while it is InProgress; the game server decides whether to admit a late join or rejoin.
            try
            {
                return await PollForServerAsync(ticketId, cancellationToken);
            }
            catch (InvalidOperationException)
            {
                // Cancelled or ended: nothing left to rejoin.
                ClearLastMatchedTicket();
                throw;
            }
        }

        public async UniTask<ServerInfo?> TryRejoinSavedMatchAsync(CancellationToken cancellationToken = default)
        {
            var saved = LoadSavedTicket();
            if (saved == null)
                return null;
            // The saved ticket belongs to another account (or the file is damaged).
            var playerId = AuthService.Instance.PlayerSession?.PlayerId;
            if (!Guid.TryParse(saved.ticketId, out var ticketId) || ticketId == Guid.Empty ||
                string.IsNullOrEmpty(playerId) || !string.Equals(saved.playerId, playerId, StringComparison.OrdinalIgnoreCase))
            {
                ClearLastMatchedTicket();
                return null;
            }

            MatchConnection connection;
            try
            {
                connection = await GetTicketAsync(ticketId, cancellationToken);
            }
            catch (RestApiException exception) when (exception.StatusCode is >= 400 and < 500)
            {
                // The ticket expired or no longer belongs to this player.
                ClearLastMatchedTicket();
                return null;
            }

            var match = connection.matchInfo;
            if (connection.status == "cancel" || match?.status is MatchStatus.Cancelled or MatchStatus.Completed)
            {
                ClearLastMatchedTicket();
                return null;
            }
            if (TryReadServer(match, out var server))
            {
                LastMatchedTicketId = ticketId;
                return server;
            }
            // Still alive but no connection yet (e.g. the server is still being allocated): keep it for later.
            return null;
        }

        public UniTask CancelMatchmakingAsync()
        {
            var finished = _searchFinished;
            _activeSearch?.Cancel();
            return finished?.Task ?? UniTask.CompletedTask;
        }

        private async UniTask<ServerInfo> PollForServerAsync(Guid ticketId, CancellationToken cancellationToken)
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var connection = await GetTicketAsync(ticketId, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                var match = connection.matchInfo;
                if (connection.status == "cancel" || match?.status == MatchStatus.Cancelled)
                    throw new InvalidOperationException("Matchmaking cancelled. Enqueue a new ticket to try again.");
                if (connection.status == "matched" && match?.status == MatchStatus.Waiting)
                {
                    await ConfirmTicketAsync(ticketId, cancellationToken);
                }
                else if (!string.IsNullOrWhiteSpace(match?.connectToken))
                {
                    if (!TryReadServer(match, out var server))
                        throw new InvalidOperationException("The backend returned invalid match connection details.");
                    return server;
                }
                else if (match?.status is MatchStatus.InProgress or MatchStatus.Completed)
                    throw new InvalidOperationException("The match has already started or ended.");

                await UniTask.Delay(PollInterval, ignoreTimeScale: true, cancellationToken: cancellationToken);
            }
        }

        // Connection details are only usable when the token, IP and port are all present and valid.
        private static bool TryReadServer(MatchInfo match, out ServerInfo server)
        {
            server = default;
            if (string.IsNullOrWhiteSpace(match?.connectToken) || string.IsNullOrWhiteSpace(match.gameServerIp) ||
                !int.TryParse(match.gameServerPort, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var port) ||
                port is not (>= 1 and <= 65535))
                return false;
            server = new ServerInfo { IPAddress = match.gameServerIp, Port = port, Token = match.connectToken };
            return true;
        }

        private async UniTask SaveLastMatchedTicketAsync(Guid ticketId)
        {
            LastMatchedTicketId = ticketId;
            try
            {
                await SimpleStorage.SaveObject(LastMatchedTicketFile, new SavedTicket
                {
                    ticketId = ticketId.ToString("D"),
                    playerId = AuthService.Instance.PlayerSession?.PlayerId
                });
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"Could not save the matched ticket: {exception.Message}");
            }
        }

        private static SavedTicket LoadSavedTicket()
        {
            try
            {
                var path = System.IO.Path.Combine(Application.persistentDataPath, LastMatchedTicketFile);
                return System.IO.File.Exists(path)
                    ? JsonUtility.FromJson<SavedTicket>(System.IO.File.ReadAllText(path))
                    : null;
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"Could not read the saved matched ticket: {exception.Message}");
                return null;
            }
        }

        public void ClearLastMatchedTicket()
        {
            LastMatchedTicketId = null;
            try
            {
                SimpleStorage.Remove(LastMatchedTicketFile);
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"Could not delete the saved matched ticket: {exception.Message}");
            }
        }

        [Serializable]
        private class SavedTicket
        {
            public string ticketId;
            // Player.Id of the account that owns the ticket.
            public string playerId;
        }

        private async UniTask TryCancelTicketAsync(Guid ticketId)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try
            {
                await PostCancelTicketAsync(ticketId, timeout.Token);
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"Could not cancel matchmaking ticket {ticketId}: {exception.Message}");
            }
        }

        public async UniTask<Guid> EnqueueAsync<T>(T matchData, CancellationToken cancellationToken = default)
            where T : struct
        {
            var values = JObject.Parse(UnityEngine.JsonUtility.ToJson(matchData)).Properties().ToDictionary(field => field.Name,
                field => field.Value.Type is JTokenType.String or JTokenType.Null
                    ? field.Value.Value<string>() : field.Value.ToString(Formatting.None));
            var payload = JsonConvert.SerializeObject(new { matchData = values });
            var ticket = await Api.PostJsonAsync<EnqueueResponse>("/matchmaking/enqueue", payload, cancellationToken);
            if (!Guid.TryParse(ticket.ticketId, out var ticketId) || ticketId == Guid.Empty)
                throw new InvalidOperationException("The backend returned an invalid matchmaking ticket ID.");
            return ticketId;
        }

        public async UniTask<MatchConnection> GetTicketAsync(Guid ticketId, CancellationToken cancellationToken = default) =>
            JsonConvert.DeserializeObject<MatchConnection>(await Api.GetAsync<string>($"/matchmaking/{ticketId:D}", cancellationToken: cancellationToken));

        public async UniTask<MatchConnection> ConfirmTicketAsync(Guid ticketId, CancellationToken cancellationToken = default) =>
            JsonConvert.DeserializeObject<MatchConnection>(await Api.PostJsonAsync<string>($"/matchmake/{ticketId:D}/confirm", "{}", cancellationToken));

        public async UniTask CancelTicketAsync(Guid ticketId, CancellationToken cancellationToken = default)
        {
            // The active search cancels its own ticket on the way out.
            if (CurrentTicketId == ticketId && IsMatchmaking)
            {
                await CancelMatchmakingAsync();
                return;
            }
            await PostCancelTicketAsync(ticketId, cancellationToken);
        }

        private async UniTask<MatchConnection> PostCancelTicketAsync(Guid ticketId, CancellationToken cancellationToken) =>
            JsonConvert.DeserializeObject<MatchConnection>(await Api.PostJsonAsync<string>($"/matchmake/{ticketId:D}/cancel", "{}", cancellationToken));

        private static BackendApiClient Api => AuthService.Instance.ApiClient
            ?? throw new InvalidOperationException("Sign in before starting matchmaking.");

        [Serializable]
        private struct EnqueueResponse
        {
            public string ticketId;
        }

        [Serializable]
        public struct MatchConnection
        {
            public string id;
            public string playerId;
            public string queueId;
            public Dictionary<string, string> MatchData;
            public long enqueuedAt;
            public string status;
            public string matchId;
            public long? ConfirmedAt;
            public string cancelReason;
            public MatchInfo matchInfo;
        }

        [JsonConverter(typeof(StringEnumConverter))]
        public enum MatchStatus
        {
            Waiting,
            Ready,
            Starting,
            InProgress,
            Completed,
            Cancelled
        }

        [Serializable]
        public class MatchInfo
        {
            public string id;
            public long confirmDeadline;
            // Connect-by time (Unix ms). Meaningful only while status is Starting.
            public long? JoinDeadlineAt;
            public string connectToken;
            public string gameServerIp;
            // Stored as a string in the backend's Redis match record.
            public string gameServerPort;
            public MatchStatus status;
        }
    }
}

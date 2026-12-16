using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Auth.Services;
using Newtonsoft.Json;
using P = GrcpAPI.Matchmaking.Dtos;
using static Frameworks.Scripts.Core.Networks.BackendMatchmakingService;

namespace Frameworks.Scripts.Core.Networks
{
    public interface IMatchmakingApi
    {
        UniTask<string> EnqueueAsync(Dictionary<string, string> matchData, CancellationToken token);
        UniTask<MatchConnection> GetTicketAsync(Guid id, CancellationToken token);
        UniTask<MatchConnection> ConfirmTicketAsync(Guid id, CancellationToken token);
        UniTask<MatchConnection> CancelTicketAsync(Guid id, CancellationToken token);
    }

    internal sealed class RestMatchmakingApi : IMatchmakingApi
    {
        private readonly BackendApiClient _api;

        internal RestMatchmakingApi(BackendApiClient api) => _api = api;

        [Serializable]
        private struct EnqueueResponse
        {
            public string ticketId;
        }

        public async UniTask<string> EnqueueAsync(Dictionary<string, string> matchData, CancellationToken token)
        {
            var payload = JsonConvert.SerializeObject(new { matchData });
            return (await _api.PostJsonAsync<EnqueueResponse>("/matchmaking/enqueue", payload, token)).ticketId;
        }

        public async UniTask<MatchConnection> GetTicketAsync(Guid id, CancellationToken token) =>
            JsonConvert.DeserializeObject<MatchConnection>(await _api.GetAsync<string>($"/matchmaking/{id:D}", cancellationToken: token));

        public async UniTask<MatchConnection> ConfirmTicketAsync(Guid id, CancellationToken token) =>
            JsonConvert.DeserializeObject<MatchConnection>(await _api.PostJsonAsync<string>($"/matchmake/{id:D}/confirm", "{}", token));

        public async UniTask<MatchConnection> CancelTicketAsync(Guid id, CancellationToken token) =>
            JsonConvert.DeserializeObject<MatchConnection>(await _api.PostJsonAsync<string>($"/matchmake/{id:D}/cancel", "{}", token));
    }

    internal sealed class GrpcMatchmakingApi : IMatchmakingApi
    {
        private readonly GrpcSession _session;
        private readonly P.Matchmaking.MatchmakingClient _client;

        internal GrpcMatchmakingApi(GrpcSession session)
        {
            _session = session;
            _client = new P.Matchmaking.MatchmakingClient(session.Channel);
        }

        public async UniTask<string> EnqueueAsync(Dictionary<string, string> matchData, CancellationToken token)
        {
            var request = new P.EnqueueRequest();
            foreach (var pair in matchData)
                request.MatchData[pair.Key] = pair.Value ?? string.Empty;
            return (await _session.Call(options => _client.EnqueueAsync(request, options), token)).TicketId;
        }

        public async UniTask<MatchConnection> GetTicketAsync(Guid id, CancellationToken token) =>
            Map(await _session.Call(options => _client.GetTicketAsync(Request(id), options), token));

        public async UniTask<MatchConnection> ConfirmTicketAsync(Guid id, CancellationToken token) =>
            Map(await _session.Call(options => _client.ConfirmTicketAsync(Request(id), options), token));

        public async UniTask<MatchConnection> CancelTicketAsync(Guid id, CancellationToken token) =>
            Map(await _session.Call(options => _client.CancelTicketAsync(Request(id), options), token));

        private static P.TicketRequest Request(Guid id) => new() { TicketId = id.ToString("D") };

        private static MatchConnection Map(P.Ticket ticket)
        {
            var match = ticket.MatchInfo;
            return new MatchConnection
            {
                id = ticket.Id,
                playerId = ticket.PlayerId,
                queueId = ticket.QueueId,
                MatchData = new Dictionary<string, string>(ticket.MatchData),
                enqueuedAt = ticket.EnqueuedAt,
                status = ticket.Status,
                matchId = ticket.HasMatchId ? ticket.MatchId : null,
                ConfirmedAt = ticket.HasConfirmedAt ? ticket.ConfirmedAt : null,
                cancelReason = ticket.HasCancelReason ? ticket.CancelReason : null,
                matchInfo = match == null ? null : new MatchInfo
                {
                    id = match.Id,
                    confirmDeadline = match.ConfirmDeadline,
                    JoinDeadlineAt = match.HasJoinDeadlineAt ? match.JoinDeadlineAt : null,
                    connectToken = match.HasConnectToken ? match.ConnectToken : null,
                    gameServerIp = match.HasGameServerIp ? match.GameServerIp : null,
                    gameServerPort = match.HasGameServerPort ? match.GameServerPort : null,
                    status = match.Status switch
                    {
                        P.MatchStatus.Waiting => MatchStatus.Waiting,
                        P.MatchStatus.Ready => MatchStatus.Ready,
                        P.MatchStatus.Starting => MatchStatus.Starting,
                        P.MatchStatus.InProgress => MatchStatus.InProgress,
                        P.MatchStatus.Completed => MatchStatus.Completed,
                        P.MatchStatus.Cancelled => MatchStatus.Cancelled,
                        _ => throw new InvalidOperationException("Unknown match status.")
                    }
                }
            };
        }
    }
}

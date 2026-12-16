using Frameworks.Scripts.Core.Chat;
using Frameworks.Scripts.Core.Profile;
using Frameworks.Scripts.Core.Social;
using Frameworks.Scripts.Core.Networks;
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Frameworks.Scripts.Core.Auth.Services
{
    public enum BackendTransport
    {
        Rest,
        Grpc
    }

    public sealed class BackendService : IDisposable
    {
        private readonly GrpcSession _grpc;
        private readonly BackendApiClient _restful;

        public IPlayerProfileApi Players { get; }
        public IFriendApi Friends { get; }
        public IGroupApi Groups { get; }
        public IChatApi Chat { get; }
        public IMatchmakingApi Matchmaking { get; }

        public void Dispose() => _grpc?.Dispose();

        public BackendService(
            string restfulUrl,
            string grpcUrl,
            BackendTransport transport,
            Func<string> getAccessTokenFunc,
            Func<CancellationToken, UniTask> refreshTokenFunc,
            Dictionary<string, string> defaultHeaders = null)
        {
            if (string.IsNullOrWhiteSpace(restfulUrl))
                throw new ArgumentException("A REST URL is required.", nameof(restfulUrl));
            if (string.IsNullOrWhiteSpace(grpcUrl))
                throw new ArgumentException("A gRPC URL is required.", nameof(grpcUrl));
            if (transport != BackendTransport.Rest && transport != BackendTransport.Grpc)
                throw new ArgumentOutOfRangeException(nameof(transport));

#if UNITY_WEBGL && !UNITY_EDITOR
            transport = BackendTransport.Rest;
#endif
            if (transport == BackendTransport.Grpc)
            {
                _grpc = new GrpcSession(grpcUrl, getAccessTokenFunc, refreshTokenFunc);
                Players = new GrpcPlayerProfileApi(_grpc);
                Friends = new GrpcFriendApi(_grpc);
                Groups = new GrpcGroupApi(_grpc);
                Chat = new GrpcChatApi(_grpc, Players);
                Matchmaking = new GrpcMatchmakingApi(_grpc);
            }
            else
            {
                _restful = new BackendApiClient(restfulUrl, getAccessTokenFunc, refreshTokenFunc, defaultHeaders);
                Players = new RestPlayerProfileApi(_restful);
                Friends = new RestFriendApi(_restful);
                Groups = new RestGroupApi(_restful);
                Chat = new RestChatApi(_restful, Players);
                Matchmaking = new RestMatchmakingApi(_restful);
            }
        }
    }
}

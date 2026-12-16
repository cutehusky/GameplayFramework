using System;
using System.Threading;
using Cysharp.Net.Http;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Utils;
using Grpc.Core;
using Grpc.Net.Client;
using Newtonsoft.Json;
using UnityEngine.Networking;

namespace Frameworks.Scripts.Core.Auth.Services
{
    // A single HTTP/2 connection pool for all services in a signed-in session.
    internal sealed class GrpcSession : IDisposable
    {
        internal GrpcChannel Channel { get; }
        private readonly Func<string> _token;
        private readonly Func<CancellationToken, UniTask> _refresh;

        internal GrpcSession(string address, Func<string> token, Func<CancellationToken, UniTask> refresh)
        {
            _token = token;
            _refresh = refresh;
            Channel = GrpcChannel.ForAddress(address, new GrpcChannelOptions
            {
                HttpHandler = new YetAnotherHttpHandler { Http2Only = true },
                DisposeHttpClient = true
            });
        }

        internal async UniTask<T> Call<T>(Func<CallOptions, AsyncUnaryCall<T>> start, CancellationToken token)
        {
            return await Execute(async options =>
            {
                using var call = start(options);
                return await call.ResponseAsync;
            }, token);
        }

        internal async UniTask Listen<T>(Func<CallOptions, AsyncServerStreamingCall<T>> start,
            Action<T> onEvent, CancellationToken token)
        {
            await Execute(async options =>
            {
                using var call = start(options);
                while (await call.ResponseStream.MoveNext(token))
                    onEvent(call.ResponseStream.Current);
                return true;
            }, token);
        }

        private async UniTask<T> Execute<T>(Func<CallOptions, System.Threading.Tasks.Task<T>> send,
            CancellationToken token)
        {
            for (var attempt = 0; ; attempt++)
            {
                token.ThrowIfCancellationRequested();
                var bearer = _token();
                if (string.IsNullOrEmpty(bearer))
                {
                    if (attempt != 0)
                        throw new InvalidOperationException("The API request requires an access token.");
                    await _refresh(token);
                    continue;
                }

                var headers = new Metadata { { "authorization", "Bearer " + bearer } };
                try
                {
                    return await send(new CallOptions(headers, cancellationToken: token));
                }
                catch (RpcException error)
                {
                    token.ThrowIfCancellationRequested();
                    if (attempt == 0 && error.StatusCode == StatusCode.Unauthenticated)
                    {
                        await _refresh(token);
                        continue;
                    }

                    // Existing UI and matchmaking code consume HTTP problem details.
                    var status = error.StatusCode switch
                    {
                        StatusCode.InvalidArgument or StatusCode.OutOfRange => 400,
                        StatusCode.Unauthenticated => 401,
                        StatusCode.PermissionDenied => 403,
                        StatusCode.NotFound => 404,
                        StatusCode.AlreadyExists or StatusCode.FailedPrecondition or StatusCode.Aborted => 409,
                        StatusCode.ResourceExhausted => 429,
                        StatusCode.DeadlineExceeded => 504,
                        StatusCode.Unavailable => 0,
                        _ => 500
                    };
                    var detail = error.Status.Detail;
                    throw new RestApiException(detail, status,
                        status is >= 400 and < 500 ? JsonConvert.SerializeObject(new { detail }) : null,
                        "gRPC", Channel.Target, status == 0 ? UnityWebRequest.Result.ConnectionError :
                        UnityWebRequest.Result.ProtocolError, error);
                }
            }
        }

        public void Dispose() => Channel.Dispose();
    }
}

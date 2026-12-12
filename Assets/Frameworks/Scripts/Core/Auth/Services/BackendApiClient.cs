using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Utils;
using UnityEngine.Networking;

namespace Frameworks.Scripts.Core.Auth.Services
{
    public class BackendApiClient : RestApiClient
    {
        private Func<CancellationToken, UniTask> RefreshTokenFunc { get; }
        private Func<string> GetAccessTokenFunc { get; }
        
        public BackendApiClient(
            string baseUrl, 
            Func<string> getAccessTokenFunc,
            Func<CancellationToken, UniTask> refreshTokenFunc,
            Dictionary<string, string> defaultHeaders = null) 
            : base(baseUrl, defaultHeaders)
        {
            RefreshTokenFunc = refreshTokenFunc;
            GetAccessTokenFunc = getAccessTokenFunc;
        }

        public async UniTask ListenServerEventsAsync(string path, Action<string> onEvent, CancellationToken token)
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var accessToken = GetAccessTokenFunc();
                if (string.IsNullOrEmpty(accessToken))
                {
                    if (attempt != 0)
                        throw new InvalidOperationException("The event stream requires an access token.");
                    await RefreshTokenFunc(token);
                    continue;
                }

                using var request = new UnityWebRequest(BuildRequestUrl(path, null, null), UnityWebRequest.kHttpVerbGET);
                var handler = new EventDownloadHandler(onEvent);
                request.downloadHandler = handler;
                if (DefaultHeaders != null)
                    foreach (var header in DefaultHeaders)
                        request.SetRequestHeader(header.Key, header.Value);
                request.SetRequestHeader("Accept", "text/event-stream");
                request.SetRequestHeader("Authorization", $"Bearer {accessToken}");
                try
                {
                    await request.SendWebRequest().WithCancellation(token);
                    return;
                }
                catch (UnityWebRequestException) when (request.responseCode == 401 && attempt == 0)
                {
                    await RefreshTokenFunc(token);
                }
                catch (UnityWebRequestException exception)
                {
                    throw new RestApiException(handler.Error?.Message ?? request.error, request.responseCode, null,
                        request.method, request.url, request.result, handler.Error ?? exception);
                }
            }
        }

        private sealed class EventDownloadHandler : DownloadHandlerScript
        {
            private readonly Action<string> _onEvent;
            private readonly byte[] _line = new byte[65536];
            private readonly StringBuilder _data = new();
            private int _length;

            public Exception Error { get; private set; }

            public EventDownloadHandler(Action<string> onEvent) : base(new byte[8192]) => _onEvent = onEvent;

            protected override bool ReceiveData(byte[] data, int dataLength)
            {
                try
                {
                    for (var i = 0; i < dataLength; i++)
                    {
                        if (data[i] == (byte)'\n')
                        {
                            ReadLine();
                            _length = 0;
                        }
                        else
                        {
                            if (_length == _line.Length)
                                throw new FormatException("The event stream sent an oversized line.");
                            _line[_length++] = data[i];
                        }
                    }
                    return true;
                }
                catch (Exception exception)
                {
                    Error = exception;
                    return false;
                }
            }

            private void ReadLine()
            {
                var length = _length > 0 && _line[_length - 1] == (byte)'\r' ? _length - 1 : _length;
                if (length == 0)
                {
                    if (_data.Length > 0)
                    {
                        _onEvent(_data.ToString(0, _data.Length - 1));
                        _data.Clear();
                    }
                    return;
                }

                var line = Encoding.UTF8.GetString(_line, 0, length);
                if (!line.StartsWith("data:", StringComparison.Ordinal))
                    return;
                var offset = line.Length > 5 && line[5] == ' ' ? 6 : 5;
                if (_data.Length + line.Length > _line.Length)
                    throw new FormatException("The event stream sent an oversized event.");
                _data.Append(line, offset, line.Length - offset).Append('\n');
            }
        }
        
        protected override async UniTask<TResponse> SendRequestAsync<TResponse>(
            UnityWebRequest request,
            Dictionary<string, string> headers = null,
            CancellationToken cancellationToken = default)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var accessToken = GetAccessTokenFunc.Invoke();
                if (string.IsNullOrEmpty(accessToken))
                {
                    if (attempt != 0)
                        throw new InvalidOperationException("The API request requires an access token.");

                    await RefreshTokenFunc(cancellationToken);
                    continue;
                }
                // UnityWebRequest instances cannot be sent more than once.
                using var attemptRequest = new UnityWebRequest(request.url, request.method);
                attemptRequest.downloadHandler = new DownloadHandlerBuffer();
                attemptRequest.timeout = request.timeout;
                attemptRequest.redirectLimit = request.redirectLimit;
                if (request.uploadHandler != null)
                    attemptRequest.uploadHandler = new UploadHandlerRaw(request.uploadHandler.data);
                var contentType = request.GetRequestHeader("Content-Type");
                if (!string.IsNullOrEmpty(contentType))
                    attemptRequest.SetRequestHeader("Content-Type", contentType);
                attemptRequest.SetRequestHeader("Authorization", $"Bearer {accessToken}");
                try
                {
                    return await base.SendRequestAsync<TResponse>(attemptRequest, headers, cancellationToken);
                }
                catch (RestApiException ex) when (ex.StatusCode == 401 && attempt == 0)
                {
                    await RefreshTokenFunc(cancellationToken);
                }
            }
            throw new InvalidOperationException("Unexpected end of the request retry loop.");
        }
    }
}

using System;
using System.Collections.Generic;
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

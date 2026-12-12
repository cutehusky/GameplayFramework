using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using JetBrains.Annotations;
using UnityEngine;
using UnityEngine.Networking;

namespace Frameworks.Scripts.Utils
{
    public class RestApiClient: Singleton<RestApiClient>
    {
        [CanBeNull] 
        private Uri BaseUrl { get; }

        [CanBeNull] 
        protected Dictionary<string, string> DefaultHeaders { get; }
        public RestApiClient(
            string baseUrl,
            Dictionary<string, string> defaultHeaders = null
        )
        {
            BaseUrl = new Uri(baseUrl);
            DefaultHeaders = defaultHeaders;
        }

        public RestApiClient()
        {
            BaseUrl = null;
        }

        public async UniTask<TResponse> GetAsync<TResponse>(
            string url, 
            Dictionary<string, string> pathParams = null,
            Dictionary<string, string> queryParams = null,
            Dictionary<string, string> headers = null,
            CancellationToken cancellationToken = default
        )
        {
            return await SendWithoutBodyAsync<TResponse>(url, UnityWebRequest.kHttpVerbGET, pathParams, queryParams, headers, cancellationToken);
        }
        
        public  async UniTask<TResponse> DeleteAsync<TResponse>(
            string url, 
            Dictionary<string, string> pathParams = null,
            Dictionary<string, string> queryParams = null,
            Dictionary<string, string> headers = null,
            CancellationToken cancellationToken = default)
        {
            return await SendWithoutBodyAsync<TResponse>(url, UnityWebRequest.kHttpVerbDELETE, pathParams, queryParams, headers, cancellationToken);
        }
        
        
        private  async UniTask<TResponse> SendWithoutBodyAsync<TResponse>(
            string url, 
            string method,
            Dictionary<string, string> pathParams = null,
            Dictionary<string, string> queryParams = null,
            Dictionary<string, string> headers = null,
            CancellationToken cancellationToken = default
        )
        {
            var finalUrl = BuildRequestUrl(url, pathParams, queryParams);
            using var request = new UnityWebRequest(finalUrl, method);
            return await SendRequestAsync<TResponse>(request, headers, cancellationToken);
        }

        protected string BuildRequestUrl(string url, Dictionary<string, string> pathParams, Dictionary<string, string> queryParams)
        {
            if (!url.StartsWith("http://") && !url.StartsWith("https://"))
            {
                if (BaseUrl == null)
                {
                    throw new InvalidOperationException("BaseUrl is not set. Please provide a full URL or set the BaseUrl in the RestApiClient constructor.");
                }
                url = new Uri(BaseUrl, url).ToString();
            }
            
            if (pathParams != null)
            {
                url = pathParams.Aggregate(url, (current, param) => current.Replace($"{{{param.Key}}}", Uri.EscapeDataString(param.Value)));
            }

            if (queryParams is not { Count: > 0 }) 
                return url;
            {
                var queryString = new StringBuilder("?");
                foreach (var param in queryParams)
                {
                    queryString.Append($"{Uri.EscapeDataString(param.Key)}={Uri.EscapeDataString(param.Value)}&");
                }
                // Remove the trailing '&'
                queryString.Length--;
                url += queryString.ToString();
            }
            return url;
        }

        public  async UniTask<TResponse> PostAsync<TRequest, TResponse>(
            string url, 
            TRequest payload,
            Dictionary<string, string> pathParams = null,
            Dictionary<string, string> queryParams = null,
            Dictionary<string, string> headers = null,
            CancellationToken cancellationToken = default)
        {
            return await SendWithBodyAsync<TRequest, TResponse>(url, UnityWebRequest.kHttpVerbPOST, payload, pathParams, queryParams, headers, cancellationToken);
        }

        public UniTask<TResponse> PostJsonAsync<TResponse>(string url, string jsonPayload,
            CancellationToken cancellationToken = default)
        {
            return SendJsonAsync<TResponse>(BuildRequestUrl(url, null, null), UnityWebRequest.kHttpVerbPOST,
                jsonPayload, null, cancellationToken);
        }
        
        // Raw-JSON variants, for bodies JsonUtility can't express (null fields, anonymous objects).
        public UniTask<TResponse> PutJsonAsync<TResponse>(string url, string jsonPayload,
            CancellationToken cancellationToken = default)
        {
            return SendJsonAsync<TResponse>(BuildRequestUrl(url, null, null), UnityWebRequest.kHttpVerbPUT,
                jsonPayload, null, cancellationToken);
        }

        public UniTask<TResponse> PatchJsonAsync<TResponse>(string url, string jsonPayload,
            CancellationToken cancellationToken = default)
        {
            return SendJsonAsync<TResponse>(BuildRequestUrl(url, null, null), "PATCH", jsonPayload, null,
                cancellationToken);
        }

        public  async UniTask<TResponse> QueryAsync<TRequest, TResponse>(
            string url, 
            TRequest payload,
            Dictionary<string, string> pathParams = null,
            Dictionary<string, string> queryParams = null,
            Dictionary<string, string> headers = null, 
            CancellationToken cancellationToken = default)
        {
            return await SendWithBodyAsync<TRequest, TResponse>(url, "QUERY", payload, pathParams, queryParams, headers, cancellationToken);
        }
        
        public  async UniTask<TResponse> PutAsync<TRequest, TResponse>(
            string url, 
            TRequest payload,
            Dictionary<string, string> pathParams = null,
            Dictionary<string, string> queryParams = null,
            Dictionary<string, string> headers = null,
            CancellationToken cancellationToken = default)
        {
            return await SendWithBodyAsync<TRequest, TResponse>(url, UnityWebRequest.kHttpVerbPUT, payload, pathParams, queryParams, headers, cancellationToken);
        }
        
        public  async UniTask<TResponse> DeleteAsync<TRequest, TResponse>(
            string url, 
            TRequest payload,
            Dictionary<string, string> pathParams = null,
            Dictionary<string, string> queryParams = null,
            Dictionary<string, string> headers = null,
            CancellationToken cancellationToken = default)
        {
            return await SendWithBodyAsync<TRequest, TResponse>(url, UnityWebRequest.kHttpVerbDELETE, payload, pathParams, queryParams, headers, cancellationToken);
        }
        
        public  async UniTask<TResponse> PatchAsync<TRequest, TResponse>(
            string url, 
            TRequest payload,
            Dictionary<string, string> pathParams = null,
            Dictionary<string, string> queryParams = null,
            Dictionary<string, string> headers = null,
            CancellationToken cancellationToken = default)
        {
            return await SendWithBodyAsync<TRequest, TResponse>(url, "PATCH", payload, pathParams, queryParams, headers, cancellationToken);
        }
        
        private UniTask<TResponse> SendWithBodyAsync<TRequest, TResponse>(
            string url, 
            string method,
            TRequest payload,
            Dictionary<string, string> pathParams = null,
            Dictionary<string, string> queryParams = null,
            Dictionary<string, string> headers = null,
            CancellationToken cancellationToken = default)
        {
            return SendJsonAsync<TResponse>(BuildRequestUrl(url, pathParams, queryParams), method,
                JsonUtility.ToJson(payload), headers, cancellationToken);
        }

        private async UniTask<TResponse> SendJsonAsync<TResponse>(string url, string method, string jsonPayload,
            Dictionary<string, string> headers, CancellationToken cancellationToken)
        {
            using var request = new UnityWebRequest(url, method);
            var bodyRaw = Encoding.UTF8.GetBytes(jsonPayload);
        
            request.uploadHandler = new UploadHandlerRaw(bodyRaw);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");
            return await SendRequestAsync<TResponse>(request, headers, cancellationToken);
        }

        protected virtual async UniTask<TResponse> SendRequestAsync<TResponse>(
            UnityWebRequest request,
            Dictionary<string, string> headers = null,
            CancellationToken cancellationToken = default
        ) {
            request.SetRequestHeader("Accept", "application/json");
            if (headers != null)
            {
                foreach (var header in headers)
                {
                    request.SetRequestHeader(header.Key, header.Value);
                }
            }
            if (DefaultHeaders != null)
            {
                foreach (var header in DefaultHeaders)
                {
                    request.SetRequestHeader(header.Key, header.Value);
                }
            }
            request.downloadHandler ??= new DownloadHandlerBuffer();
            try
            {
                await request.SendWebRequest().WithCancellation(cancellationToken);
            }
            catch (UnityWebRequestException ex)
            {
                cancellationToken.ThrowIfCancellationRequested();
                throw new RestApiException(
                    $"API request failed [{request.responseCode}]: {request.error}",
                    request.responseCode, request.downloadHandler?.text, request.method,
                    request.url, request.result, ex);
            }
            if (request.result != UnityWebRequest.Result.Success)
            {
                throw new RestApiException(
                    $"API request failed [{request.responseCode}]: {request.error}",
                    request.responseCode, request.downloadHandler?.text, request.method,
                    request.url, request.result);
            }

            var responseJson = request.downloadHandler.text;
            if (typeof(TResponse) == typeof(string))
                return (TResponse)(object)responseJson;
        
            try
            {
                return JsonUtility.FromJson<TResponse>(responseJson);
            }
            catch (ArgumentException ex)
            {
                throw new RestApiException(
                    "API response could not be deserialized.", request.responseCode,
                    responseJson, request.method, request.url,
                    UnityWebRequest.Result.DataProcessingError, ex);
            }
        }
    }
}

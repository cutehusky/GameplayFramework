using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace Frameworks.Scripts.Utils
{
    public static class RestApiClient
    {
        public static async UniTask<TResponse> GetAsync<TResponse>(
            string url, 
            Dictionary<string, string> pathParams = null,
            Dictionary<string, string> queryParams = null,
            Dictionary<string, string> headers = null,
            CancellationToken cancellationToken = default
        )
        {
            return await SendWithoutBodyAsync<TResponse>(url, UnityWebRequest.kHttpVerbGET, pathParams, queryParams, headers, cancellationToken);
        }
        
        public static async UniTask<TResponse> DeleteAsync<TResponse>(
            string url, 
            Dictionary<string, string> pathParams = null,
            Dictionary<string, string> queryParams = null,
            Dictionary<string, string> headers = null,
            CancellationToken cancellationToken = default)
        {
            return await SendWithoutBodyAsync<TResponse>(url, UnityWebRequest.kHttpVerbDELETE, pathParams, queryParams, headers, cancellationToken);
        }
        
        
        private static async UniTask<TResponse> SendWithoutBodyAsync<TResponse>(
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

        private static string BuildRequestUrl(string url, Dictionary<string, string> pathParams, Dictionary<string, string> queryParams)
        {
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

        public static async UniTask<TResponse> PostAsync<TRequest, TResponse>(
            string url, 
            TRequest payload,
            Dictionary<string, string> pathParams = null,
            Dictionary<string, string> queryParams = null,
            Dictionary<string, string> headers = null,
            CancellationToken cancellationToken = default)
        {
            return await SendWithBodyAsync<TRequest, TResponse>(url, UnityWebRequest.kHttpVerbPOST, payload, pathParams, queryParams, headers, cancellationToken);
        }
        
        public static async UniTask<TResponse> QueryAsync<TRequest, TResponse>(
            string url, 
            TRequest payload,
            Dictionary<string, string> pathParams = null,
            Dictionary<string, string> queryParams = null,
            Dictionary<string, string> headers = null, 
            CancellationToken cancellationToken = default)
        {
            return await SendWithBodyAsync<TRequest, TResponse>(url, "QUERY", payload, pathParams, queryParams, headers, cancellationToken);
        }
        
        public static async UniTask<TResponse> PutAsync<TRequest, TResponse>(
            string url, 
            TRequest payload,
            Dictionary<string, string> pathParams = null,
            Dictionary<string, string> queryParams = null,
            Dictionary<string, string> headers = null,
            CancellationToken cancellationToken = default)
        {
            return await SendWithBodyAsync<TRequest, TResponse>(url, UnityWebRequest.kHttpVerbPUT, payload, pathParams, queryParams, headers, cancellationToken);
        }
        
        public static async UniTask<TResponse> DeleteAsync<TRequest, TResponse>(
            string url, 
            TRequest payload,
            Dictionary<string, string> pathParams = null,
            Dictionary<string, string> queryParams = null,
            Dictionary<string, string> headers = null,
            CancellationToken cancellationToken = default)
        {
            return await SendWithBodyAsync<TRequest, TResponse>(url, UnityWebRequest.kHttpVerbDELETE, payload, pathParams, queryParams, headers, cancellationToken);
        }
        
        public static async UniTask<TResponse> PatchAsync<TRequest, TResponse>(
            string url, 
            TRequest payload,
            Dictionary<string, string> pathParams = null,
            Dictionary<string, string> queryParams = null,
            Dictionary<string, string> headers = null,
            CancellationToken cancellationToken = default)
        {
            return await SendWithBodyAsync<TRequest, TResponse>(url, "PATCH", payload, pathParams, queryParams, headers, cancellationToken);
        }
        
        private static async UniTask<TResponse> SendWithBodyAsync<TRequest, TResponse>(
            string url, 
            string method,
            TRequest payload,
            Dictionary<string, string> pathParams = null,
            Dictionary<string, string> queryParams = null,
            Dictionary<string, string> headers = null,
            CancellationToken cancellationToken = default)
        {
            var finalUrl = BuildRequestUrl(url, pathParams, queryParams);
            
            var jsonPayload = JsonUtility.ToJson(payload); 
            using var request = new UnityWebRequest(finalUrl, method);
            var bodyRaw = Encoding.UTF8.GetBytes(jsonPayload);
        
            request.uploadHandler = new UploadHandlerRaw(bodyRaw);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");
            return await SendRequestAsync<TResponse>(request, headers, cancellationToken);
        }

        private static async UniTask<TResponse> SendRequestAsync<TResponse>(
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
            // Send the request and await completion without blocking the main thread
            await request.SendWebRequest().WithCancellation(cancellationToken);
            if (request.result != UnityWebRequest.Result.Success)
            {
                throw new Exception($"API Error [{request.responseCode}]: {request.error}\n{request.downloadHandler.text}");
            }

            var responseJson = request.downloadHandler.text;
        
            return JsonUtility.FromJson<TResponse>(responseJson);
            // Or with Newtonsoft: return JsonConvert.DeserializeObject<TResponse>(responseJson);
        }
    }
}
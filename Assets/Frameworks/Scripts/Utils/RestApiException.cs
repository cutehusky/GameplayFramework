using System;
using UnityEngine.Networking;

namespace Frameworks.Scripts.Utils
{
    public class RestApiException : Exception
    {
        public long StatusCode { get; }
        public string ResponseBody { get; }
        public string RequestMethod { get; }
        public string RequestUrl { get; }
        public UnityWebRequest.Result Result { get; }

        public RestApiException(
            string message,
            long statusCode,
            string responseBody,
            string requestMethod,
            string requestUrl,
            UnityWebRequest.Result result,
            Exception innerException = null) : base(message, innerException)
        {
            StatusCode = statusCode;
            ResponseBody = responseBody;
            RequestMethod = requestMethod;
            RequestUrl = requestUrl;
            Result = result;
        }
    }
}
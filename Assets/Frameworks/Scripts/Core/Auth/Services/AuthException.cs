using System;
using Frameworks.Scripts.Utils;
using UnityEngine;
using UnityEngine.Networking;

namespace Frameworks.Scripts.Core.Auth.Services
{
    public class AuthException : RestApiException
    {
        public string ErrorCode { get; }

        public AuthException(string message, string errorCode, RestApiException innerException = null)
            : base(message, innerException?.StatusCode ?? 0, innerException?.ResponseBody,
                innerException?.RequestMethod, innerException?.RequestUrl,
                innerException?.Result ?? UnityWebRequest.Result.DataProcessingError, innerException)
        {
            ErrorCode = errorCode;
        }

        internal static AuthException FromResponse(RestApiException exception)
        {
            ErrorResponse error = null;
            if (!string.IsNullOrWhiteSpace(exception.ResponseBody))
            {
                try
                {
                    error = JsonUtility.FromJson<ErrorResponse>(exception.ResponseBody);
                }
                catch (ArgumentException)
                {
                    // Proxies and connection failures may not return GoTrue JSON.
                }
            }

            return new AuthException(
                error?.error_description ?? error?.msg ?? error?.message ?? exception.Message,
                error?.error_code ?? error?.error,
                exception);
        }

        [Serializable]
        private class ErrorResponse
        {
            public string error_code;
            public string error;
            public string error_description;
            public string msg;
            public string message;
        }
    }
}
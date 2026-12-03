using System;

namespace Frameworks.Scripts.Core.Auth.Services.DTO
{
    [Serializable]
    public class RefreshTokenRequest
    {
        public string refresh_token;
    }
}
using System;

namespace Frameworks.Scripts.Core.Auth.Services.DTO
{
    [Serializable]
    public class UserInfo
    {
        public string id;
        public string email;
        public string role;
    }
    
    [Serializable]
    public class TokenResponse
    {
        public string access_token;
        public string token_type;
        public long expires_in;
        public long expires_at;
        public string refresh_token;
        public UserInfo user;
    }
}
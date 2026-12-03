namespace Frameworks.Scripts.Core.Auth.Services
{
    public class UserSession
    {
        public string UserId;
        public string AccessToken;
        public string RefreshToken;
        public long ExpiresAt;
    }
}
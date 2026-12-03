using System;

namespace Frameworks.Scripts.Core.Auth.Services.DTO
{
    [Serializable]
    public class LoginRequest
    {
        public string email;
        public string password;
    }
}
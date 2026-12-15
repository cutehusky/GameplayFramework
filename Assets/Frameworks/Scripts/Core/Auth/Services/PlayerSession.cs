namespace Frameworks.Scripts.Core.Auth.Services
{
    public class PlayerSession
    {
        // GoTrue user ID (the JWT "sub").
        public string AuthId;
        public string AccessToken;
        public string RefreshToken;
        public long ExpiresAt;

        // Gameplay profile from POST /players/initial or GET /players/me/profile.
        // PlayerId is Player.Id, used for tickets, rosters and connection tokens; it differs from AuthId.
        public string PlayerId;
        public string Name;
        // Ids from GET /players/appearances.
        public string AvatarId;
        public string BackgroundId;
    }
}
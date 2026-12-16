using Frameworks.Scripts.Core.Profile;
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Auth.Services.DTO;
using Frameworks.Scripts.Utils;
using UnityEngine;

namespace Frameworks.Scripts.Core.Auth.Services
{
    [Flags]
    public enum OAuthProvider
    {
        Google = 1,
        GitHub = 2
    }

    public readonly struct LoginOptions
    {
        public bool EmailEnabled { get; }
        public bool EmailSignUpEnabled { get; }
        public List<OAuthProvider> OAuthProviders { get; }

        public LoginOptions(bool emailEnabled, bool signUpAllowed, List<OAuthProvider> oauthProviders)
        {
            EmailEnabled = emailEnabled;
            EmailSignUpEnabled = emailEnabled && signUpAllowed;
            OAuthProviders = oauthProviders;
        }
    }

    public class AuthService: Singleton<AuthService>
    {
        private const string RefreshTokenFile = "refresh-token";
        private readonly string _restfulUrl;
        private readonly string _grpcUrl;
        private readonly BackendTransport _transport;
        private readonly Uri _authBaseUri;
        private readonly RestApiClient _authClient;

        // Tokens plus the gameplay profile. PlayerId/Name are set once the API client is ready.
        public PlayerSession PlayerSession { get; private set; }
        public BackendService ApiClient { get; private set; }


        public AuthService() : this("http://localhost:17778/",
            "http://localhost:17779/",
            "http://localhost:9999/", BackendTransport.Grpc)
        {
        }

        public AuthService(
            string restfulUrl, 
            string grpcUrl,
            string authBaseUrl,
            BackendTransport transport)
        {
            _restfulUrl = restfulUrl;
            _grpcUrl = grpcUrl;
            _transport = transport;
            _authBaseUri = new Uri(authBaseUrl.TrimEnd('/') + "/");
            _authClient = new RestApiClient(authBaseUrl);
        }


        public async UniTask<TokenResponse> RefreshToken(string refreshToken, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(refreshToken))
                throw new ArgumentException("A refresh token is required.", nameof(refreshToken));

            return await ExchangeToken(
                new RefreshTokenRequest { refresh_token = refreshToken },
                "refresh_token", cancellationToken);
        }

        private async UniTask<TokenResponse> ExchangeToken<TRequest>(
            TRequest request, 
            string grantType,
            CancellationToken cancellationToken)
        {
            TokenResponse response;
            try
            {
                response = await _authClient.PostAsync<TRequest, TokenResponse>(
                    "token", request,
                    queryParams: new Dictionary<string, string> { { "grant_type", grantType } },
                    cancellationToken: cancellationToken);
            }
            catch (RestApiException ex)
            {
                throw AuthException.FromResponse(ex);
            }

            cancellationToken.ThrowIfCancellationRequested();
            await SaveSession(response);
            return response;
        }

        private async UniTask SaveSession(TokenResponse response)
        {
            if (response == null || string.IsNullOrEmpty(response.access_token) ||
                string.IsNullOrEmpty(response.refresh_token) || string.IsNullOrEmpty(response.user?.id))
            {
                throw new AuthException("GoTrue returned an incomplete token response.", "invalid_token_response");
            }

            // GoTrue rotates refresh tokens; persist the replacement after each exchange.
            // SimpleStorage is plaintext; use secure storage in production.
            await SimpleStorage.SaveString(RefreshTokenFile, response.refresh_token);
            var expiresAt = response.expires_at > 0
                ? response.expires_at
                : DateTimeOffset.UtcNow.ToUnixTimeSeconds() + response.expires_in;
            // A token refresh for the same account keeps the loaded profile; a different account starts fresh.
            if (PlayerSession != null && PlayerSession.AuthId == response.user.id)
            {
                PlayerSession.AccessToken = response.access_token;
                PlayerSession.RefreshToken = response.refresh_token;
                PlayerSession.ExpiresAt = expiresAt;
                return;
            }
            PlayerSession = new PlayerSession
            {
                AuthId = response.user.id,
                AccessToken = response.access_token,
                RefreshToken = response.refresh_token,
                ExpiresAt = expiresAt
            };
        }

        
        public async UniTask Login(string email, string password, CancellationToken cancellationToken = default)
        {
            await ExchangeToken(
                new LoginRequest { email = email, password = password },
                "password", cancellationToken);
            await InitializeApiClientAsync(cancellationToken);
        }

        public async UniTask<LoginOptions> GetLoginOptionsAsync(CancellationToken cancellationToken = default)
        {
            var settings = await _authClient.GetAsync<LoginSettings>("settings", cancellationToken: cancellationToken);
            var external = settings?.external;
            if (external == null)
                throw new AuthException("GoTrue returned incomplete login settings.", "invalid_login_settings");

            var providers = new List<OAuthProvider>();
            if (CanUseBrowserOAuth)
            {
                if (external.google)
                    providers.Add(OAuthProvider.Google);
                if (external.github)
                    providers.Add(OAuthProvider.GitHub);
            }

            return new LoginOptions(external.email, !settings.disable_signup, providers);
        }

        public async UniTask<UserInfo> SignInWithOAuthAsync(OAuthProvider provider, CancellationToken cancellationToken = default)
        {
            if (!CanUseBrowserOAuth)
                throw new AuthException("Browser sign-in requires a desktop build.", "oauth_platform_unsupported");

            var providerName = provider switch
            {
                OAuthProvider.Google => "google",
                OAuthProvider.GitHub => "github",
                _ => throw new ArgumentOutOfRangeException(nameof(provider))
            };
            cancellationToken.ThrowIfCancellationRequested();

            using var callback = OAuthLoopbackCallback.Start();
            var authorize = new UriBuilder(new Uri(_authBaseUri, "authorize"))
            {
                Query = $"provider={providerName}&redirect_to={Uri.EscapeDataString(callback.RedirectUri.AbsoluteUri)}" +
                        $"&code_challenge={callback.CodeChallenge}&code_challenge_method=s256"
            };
            Application.OpenURL(authorize.Uri.AbsoluteUri);
            var code = await callback.ReceiveCodeAsync(cancellationToken);
            var response = await ExchangeToken(
                new OAuthCodeRequest { auth_code = code, code_verifier = callback.CodeVerifier },
                "pkce", cancellationToken);
            await InitializeApiClientAsync(cancellationToken);
            return response.user;
        }

        private bool CanUseBrowserOAuth =>
            (_authBaseUri.Scheme == Uri.UriSchemeHttps || (_authBaseUri.Scheme == Uri.UriSchemeHttp && _authBaseUri.IsLoopback)) &&
            Application.platform is RuntimePlatform.WindowsEditor or RuntimePlatform.OSXEditor or RuntimePlatform.LinuxEditor
                or RuntimePlatform.WindowsPlayer or RuntimePlatform.OSXPlayer or RuntimePlatform.LinuxPlayer;

        public async UniTask<bool> SignUp(string email, string password, CancellationToken cancellationToken = default)
        {
            SignUpResponse response;
            try
            {
                response = await _authClient.PostAsync<LoginRequest, SignUpResponse>(
                    "signup", new LoginRequest { email = email, password = password },
                    cancellationToken: cancellationToken);
            }
            catch (RestApiException exception)
            {
                throw AuthException.FromResponse(exception);
            }

            // A signup that requires email confirmation returns the user without a session.
            if (response != null && !string.IsNullOrEmpty(response.id) &&
                string.IsNullOrEmpty(response.access_token) && string.IsNullOrEmpty(response.refresh_token))
            {
                return false;
            }

            await SaveSession(response);
            await InitializeApiClientAsync(cancellationToken);
            return true;
        }

        private async UniTask InitializeApiClientAsync(CancellationToken cancellationToken)
        {
            var api = new BackendService(
                _restfulUrl,
                _grpcUrl,
                _transport,
                () => PlayerSession?.AccessToken,
                async cancellationToken =>
                {
                    await RefreshToken(PlayerSession.RefreshToken, cancellationToken);
                });
            // Creates the gameplay profile on first login; idempotent afterwards.
            var session = PlayerSession;
            try
            {
                ApplyProfile(session, await api.Players.InitializePlayerAsync(cancellationToken));
            }
            catch
            {
                api.Dispose();
                throw;
            }
            ApiClient?.Dispose();
            ApiClient = api;
            try
            {
                SignedIn?.Invoke(session);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        // Raised after every successful sign-in (password, OAuth or restored session), once the API client is ready.
        public event Action<PlayerSession> SignedIn;
        public event Action SignedOut;

        // Returns the session with its gameplay profile; forceRefresh reloads the profile from GET /players/me/profile.
        public async UniTask<PlayerSession> GetPlayerSessionAsync(bool forceRefresh = false,
            CancellationToken cancellationToken = default)
        {
            var api = ApiClient ?? throw new InvalidOperationException("Sign in before loading the player profile.");
            var session = PlayerSession;
            if (!forceRefresh && !string.IsNullOrEmpty(session?.PlayerId))
                return session;
            var profile = await api.Players.GetMyProfileAsync(cancellationToken);
            // Ignore the result if the player signed out or switched accounts meanwhile.
            if (ReferenceEquals(api, ApiClient) && ReferenceEquals(session, PlayerSession))
                ApplyProfile(session, profile);
            return session;
        }

        private static void ApplyProfile(PlayerSession session, PlayerProfileInfo profile)
        {
            if (session == null || string.IsNullOrEmpty(profile?.Id))
                throw new InvalidOperationException("The backend returned an incomplete player profile.");
            session.PlayerId = profile.Id;
            session.Name = profile.Name;
            session.AvatarId = profile.AvatarId;
            session.BackgroundId = profile.BackgroundId;
        }

        public async UniTask<TokenResponse> RestoreSession(
            CancellationToken cancellationToken
        )
        {
            var refreshToken = await SimpleStorage.LoadString(RefreshTokenFile);
            if (string.IsNullOrWhiteSpace(refreshToken))
                throw new Exception("Invalid Token");
            return await RefreshToken(refreshToken, cancellationToken);
        }
        
        public async UniTask<bool> AutoLogin(CancellationToken cancellationToken = default)
        {
            try
            {
                await RestoreSession(cancellationToken);
                await InitializeApiClientAsync(cancellationToken);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public void Logout()
        {
            // Local logout only; this does not revoke the session on the GoTrue server.
            SimpleStorage.Remove(RefreshTokenFile);
            PlayerSession = null;
            ApiClient?.Dispose();
            ApiClient = null;
            SignedOut?.Invoke();
        }

        [Serializable]
        private class SignUpResponse : TokenResponse
        {
            public string id;
        }

        [Serializable]
        private class OAuthCodeRequest
        {
            public string auth_code;
            public string code_verifier;
        }

        [Serializable]
        private class LoginSettings
        {
            public ExternalProviders external;
            public bool disable_signup;
        }

        [Serializable]
        private class ExternalProviders
        {
            public bool email;
            public bool google;
            public bool github;
        }
    }
}

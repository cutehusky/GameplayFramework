// Client-only: excluded from Dedicated Server builds (UNITY_SERVER).
#if !UNITY_SERVER
using Cysharp.Threading.Tasks;

using System;
using Frameworks.Scripts.Core.Auth.Services;
using Frameworks.Scripts.Utils;
using UnityEngine;

namespace Frameworks.Scripts.Core.Networks
{
    public class DedicatedServerClientManagement : GlobalSingleton<DedicatedServerClientManagement>
    {
        public readonly IMatchmakingService MatchmakingService = new BackendMatchmakingService();
        private bool _quitting;
        private bool _allowQuit;

        // When true, signing in reconnects to the match saved by a previous app session, if it is still joinable.
        public bool AutoRejoinOnSignIn { get; set; } = true;
        // Raised when the saved match was rejoined automatically after sign-in.
        public event Action<ServerInfo> RejoinedSavedMatch;
        private bool _rejoinCheckRunning;

        public override void OnInstanceInitialize()
        {
            Application.wantsToQuit += OnWantsToQuit;
            AuthService.Instance.SignedIn += OnSignedIn;
        }

        public override void OnInstanceDestroy()
        {
            Application.wantsToQuit -= OnWantsToQuit;
            AuthService.Instance.SignedIn -= OnSignedIn;
            CancelMatchmakingAsync().Forget();
        }

        public UniTask CancelMatchmakingAsync() => MatchmakingService.CancelMatchmakingAsync();

        public UniTask CancelTicketAsync(Guid ticketId) =>
            MatchmakingService.CancelTicketAsync(ticketId, destroyCancellationToken);

        private void OnApplicationPause(bool paused)
        {
            if (paused)
                CancelMatchmakingAsync().Forget();
        }

        private void OnApplicationQuit() => CancelMatchmakingAsync().Forget();

        private bool OnWantsToQuit()
        {
            if (_allowQuit || !MatchmakingService.IsMatchmaking)
                return true;

            if (!_quitting)
            {
                _quitting = true;
                CancelBeforeQuitAsync().Forget();
            }
            return false;
        }

        private async UniTask CancelBeforeQuitAsync()
        {
            try
            {
                await UniTask.Yield();
                await UniTask.WhenAny(CancelMatchmakingAsync(),
                    UniTask.Delay(TimeSpan.FromSeconds(3), ignoreTimeScale: true));
            }
            finally
            {
                _allowQuit = true;
                Application.Quit();
            }
        }
        
        public async UniTask ConnectToDedicatedServer<T>(T matchData) where T : struct
        {
            var serverInfo = await MatchmakingService.StartMatch(matchData, destroyCancellationToken);
            ClientManagement.Instance.ConnectToServer(serverInfo, requireApproval: true);
        }

        private void OnSignedIn(PlayerSession session)
        {
            if (AutoRejoinOnSignIn)
                TryRejoinSavedMatchAsync().Forget();
        }

        // Reconnects to the match saved by a previous app session if its ticket still has a game server and token.
        // Returns false when there is nothing to rejoin.
        public async UniTask<bool> TryRejoinSavedMatchAsync()
        {
            if (_rejoinCheckRunning || MatchmakingService.IsMatchmaking)
                return false;
            _rejoinCheckRunning = true;
            try
            {
                var serverInfo = await MatchmakingService.TryRejoinSavedMatchAsync(destroyCancellationToken);
                if (serverInfo is not { } server)
                    return false;
                await ClientManagement.WaitForNetworkShutdownAsync(destroyCancellationToken);
                ClientManagement.Instance.ConnectToServer(server, requireApproval: true);
                RejoinedSavedMatch?.Invoke(server);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"Could not rejoin the saved match: {exception.Message}");
                return false;
            }
            finally
            {
                _rejoinCheckRunning = false;
            }
        }

        // Reconnects to the matched server after a disconnect; the game server decides whether to admit it.
        public async UniTask RejoinDedicatedServer()
        {
            var serverInfo = await MatchmakingService.RejoinAsync(destroyCancellationToken);
            await ClientManagement.WaitForNetworkShutdownAsync(destroyCancellationToken);
            ClientManagement.Instance.ConnectToServer(serverInfo, requireApproval: true);
        }
    }
}
#endif

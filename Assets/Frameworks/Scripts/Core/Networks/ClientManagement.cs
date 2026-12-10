using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Utils;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace Frameworks.Scripts.Core.Networks
{
    public class ClientManagement : GlobalSingleton<ClientManagement>
    {
        public ClientState CurrentClientState { get; private set; } = ClientState.None;

        public ServerInfo CurrentConnectedServerInfo { get; private set; }

        public void Start()
        {
            if (NetworkManager.Singleton != null) ObserveConnections(NetworkManager.Singleton);
        }

        private NetworkManager _observedManager;

        private void ObserveConnections(NetworkManager manager)
        {
            if (_observedManager == manager) return;
            _observedManager = manager;
            manager.OnClientConnectedCallback += (clientId) =>
            {
                Debug.Log($"Client connected: {clientId}");
                CurrentClientState = ClientState.Connected;
            };
            manager.OnClientDisconnectCallback += (clientId) =>
            {
                Debug.Log($"Client disconnected: {clientId}");
                CurrentClientState = ClientState.Disconnected;
            };
        }
        
        protected internal void ConnectToServer(
            ServerInfo serverInfo, bool requireApproval = false
        )
        {
            var manager = GetOrCreateNetworkManager();
            ObserveConnections(manager);
            var unityTransport = manager.GetComponent<UnityTransport>();
            unityTransport.SetConnectionData(serverInfo.IPAddress, (ushort)serverInfo.Port);
            manager.NetworkConfig.NetworkTransport = unityTransport;
            if (requireApproval) manager.NetworkConfig.ConnectionApproval = true;
            manager.NetworkConfig.ConnectionData = System.Text.Encoding.UTF8.GetBytes(serverInfo.Token ?? string.Empty);
            CurrentConnectedServerInfo = serverInfo;
            if (!manager.StartClient()) throw new System.InvalidOperationException("Unity could not start the network client.");
        }

        // StartClient fails while Netcode is still shutting down the previous connection (e.g. right after a disconnect).
        protected internal static async UniTask WaitForNetworkShutdownAsync(CancellationToken cancellationToken)
        {
            var manager = NetworkManager.Singleton;
            if (manager == null)
                return;
            if (manager.IsListening && !manager.ShutdownInProgress)
                manager.Shutdown();
            while (manager.ShutdownInProgress || manager.IsListening)
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
        }

        internal static NetworkManager GetOrCreateNetworkManager()
        {
            if (NetworkManager.Singleton != null) return NetworkManager.Singleton;

            var network = new GameObject(nameof(NetworkManager));
            var transport = network.AddComponent<UnityTransport>();
            var manager = network.AddComponent<NetworkManager>();
            manager.NetworkConfig = new NetworkConfig { NetworkTransport = transport };
            DontDestroyOnLoad(network);
            return manager;
        }
    }
}

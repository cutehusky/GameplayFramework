using Frameworks.Scripts.Utils;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace Frameworks.Scripts.Core.Networks
{
    public abstract class ServerManagement<T> : GlobalSingleton<T> where T : ServerManagement<T>
    {
        public ServerState CurrentServerState { get; private set; } = ServerState.None;

        public virtual void Start()
        {
            if (NetworkManager.Singleton == null) return;
            NetworkManager.Singleton.OnClientConnectedCallback += (clientId) =>
            { 
                if (clientId == NetworkManager.Singleton.LocalClientId)
                {
                    Debug.Log($"Connected to server: {clientId}");
                }
                else
                {
                    Debug.Log($"Client connected: {clientId}");
                }
            };
            NetworkManager.Singleton.OnServerStarted += () =>
            {
                CurrentServerState = ServerState.Started;
                Debug.Log("Server started.");
            };
            NetworkManager.Singleton.OnServerStopped += (bool isHost) =>
            {
                CurrentServerState = ServerState.Stopped;
                Debug.Log("Server stopped.");
            };
        }
     
        protected void InitTransport(ushort port)
        {
            var unityTransport = NetworkManager.Singleton.GetComponent<UnityTransport>();
            unityTransport.SetConnectionData("127.0.0.1", port, "0.0.0.0");
            NetworkManager.Singleton.NetworkConfig.NetworkTransport = unityTransport;
        }
    }
}

namespace Frameworks.Scripts.Core.Networks
{
    public struct ServerInfo
    {
        public string IPAddress;
        public int Port;
        public string Token;
    }

    public enum ServerState
    {
        None,
        Started,
        Stopped
    }
    
    public enum ClientState
    {
        None,
        Connected,
        Disconnected
    }
}

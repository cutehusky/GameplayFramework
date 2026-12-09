namespace Frameworks.Scripts.Core.Networks
{
    public class SelfHostedServerClientManagement : ClientManagement
    {
        public void ConnectToSelfHostedServer(
            string ipAddress, 
            ushort port, 
            string token
        )
        {
            var serverInfo = new ServerInfo
            {
                IPAddress = ipAddress,
                Port = port,
                Token = token
            };
            ConnectToServer(serverInfo);
        }
    }
}
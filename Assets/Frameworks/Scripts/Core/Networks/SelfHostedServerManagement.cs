using Unity.Netcode;

namespace Frameworks.Scripts.Core.Networks
{
    public class SelfHostedServerManagement : ServerManagement<SelfHostedServerManagement>
    {
        public void SelfHostedHostStart(ushort port, string token)
        {
            var manager = ClientManagement.GetOrCreateNetworkManager();
            InitTransport(port);
            manager.ConnectionApprovalCallback = (request, response) =>
            {
                var connectionData = System.Text.Encoding.UTF8.GetString(request.Payload);
                if (connectionData == token)
                {
                    response.Approved = true;
                    response.CreatePlayerObject = true;
                    // response.PlayerPrefabHash = null;
                    return;
                }
                response.Approved = false;
            };
            manager.StartHost();
        }
    }
}

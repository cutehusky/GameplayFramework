using Service.GameServerModule.Models;

namespace Service.GameServerModule.Services;

public class ServerInfo
{
    public required string ContainerId { get; set; }
    public required string IpAddress { get; set; }
    public int Port { get; set; }
}

public sealed record GameServerMatchSettings(
    IReadOnlyList<Guid> PlayerIds,
    DateTimeOffset JoinDeadline,
    DateTimeOffset FinalizeDeadline);

public interface IServerAllocator
{
    // Repeated allocation of the same serverId must return the same server, including after a timeout.
    Task<ServerInfo> AllocateServerAsync(
        Guid serverId, 
        Guid matchId,
        Dictionary<string, string> matchData,
        string callbackKey,
        GameServerMatchSettings settings,
        CancellationToken cancellationToken
    );

    ContainerRuntime GetRuntime();
    Task<bool> IsRunningAsync(Guid serverId, CancellationToken cancellationToken);
    // should do nothing and dont throw error if the server if it is already removed or not existed.
    Task RemoveServerAsync(Guid serverId, CancellationToken cancellationToken);
    Task<Guid[]> ListManagedServersAsync(CancellationToken cancellationToken);
}

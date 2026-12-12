using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Service.GameServerModule.Models;
using Service.MatchmakingModule.Models;

namespace Service.GameServerModule.Services;

public sealed class GameServerManager(
    IServerAllocator allocator, 
    GameServerHeartbeatStore heartbeats,
    AppDbContext db,
    TimeoutOptions timeouts)
{
    private static string GenerateServerKey(Guid serverId)
    {
        Span<byte> buffer = stackalloc byte[48]; // 16 bytes (Guid) + 32 bytes (Random)
    
        serverId.TryWriteBytes(buffer[..16]);
        RandomNumberGenerator.Fill(buffer[16..]);

        return "gs_" + Convert.ToBase64String(buffer);
    }

    internal static string HashServerKey(string serverKey)
    {
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(serverKey));
        return Convert.ToBase64String(hashBytes);
    }

    public async Task<GameServer> AllocateServerAsync(
        Guid matchId,
        Dictionary<string, string> matchData,
        GameServerMatchSettings settings,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var remaining = settings.FinalizeDeadline - DateTimeOffset.UtcNow;
        if (remaining <= TimeSpan.Zero)
            throw new TimeoutException($"The start deadline for match {matchId} has passed.");

        using var allocationCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        allocationCancellation.CancelAfter(remaining);
        var allocationToken = allocationCancellation.Token;
        var serverId = Guid.CreateVersion7();
        var callbackKey = GenerateServerKey(serverId);
        var hashedCallbackKey = HashServerKey(callbackKey);
        var newServer = new GameServer
        {
            ServerId = serverId,
            MatchId = matchId,
            Runtime = allocator.GetRuntime(),
            MatchData = matchData,
            CallbackKeyHash = hashedCallbackKey,
            InitializedAt = DateTime.UtcNow
        };
        db.GameServers.Add(newServer);
        await db.SaveChangesAsync(allocationToken);
        db.Entry(newServer).State = EntityState.Detached;

        var allocatedServer = await allocator.AllocateServerAsync(
            serverId,
            matchId,
            matchData,
            callbackKey,
            settings,
            allocationToken);

        var allocatedAt = DateTime.UtcNow;
        var updated = await db.GameServers
            .Where(server => server.ServerId == serverId && server.MatchId == matchId && server.Status == GameServerStatus.Pending)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(server => server.ContainerId, allocatedServer.ContainerId)
                .SetProperty(server => server.IpAddress, allocatedServer.IpAddress)
                .SetProperty(server => server.Port, allocatedServer.Port)
                .SetProperty(server => server.Status, GameServerStatus.Running)
                .SetProperty(server => server.AllocatedAt, allocatedAt), cancellationToken);
        if (updated == 0)
            throw new DbUpdateConcurrencyException($"Game server {serverId} is no longer pending for match {matchId}.");

        newServer.ContainerId = allocatedServer.ContainerId;
        newServer.IpAddress = allocatedServer.IpAddress;
        newServer.Port = allocatedServer.Port;
        newServer.Status = GameServerStatus.Running;
        newServer.AllocatedAt = allocatedAt;
        return newServer;
    }

    public async Task<Guid?> VerifyMatchCallbackKeyAsync(
        Guid matchId, string callbackKey, CancellationToken cancellationToken, bool allowTerminalReplay = false)
    {
        var server = await db.GameServers.AsNoTracking()
            .Where(server => server.MatchId == matchId &&
                (server.Status == GameServerStatus.Running ||
                    (allowTerminalReplay &&
                        (server.Match.Status == MatchStatus.Completed || server.Match.Status == MatchStatus.Cancelled) &&
                        (server.Status == GameServerStatus.Disposing || server.Status == GameServerStatus.Removed))))
            .Select(server => new { server.ServerId, server.CallbackKeyHash })
            .SingleOrDefaultAsync(cancellationToken);
        if (server?.CallbackKeyHash is not { } verifier)
            return null;

        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(HashServerKey(callbackKey)), Encoding.ASCII.GetBytes(verifier))
            ? server.ServerId
            : null;
    }
    
    
    // Releases the server's MatchId so a replacement can be allocated for the same match
    // (GameServers.MatchId is unique), then removes its container.
    public async Task DetachServerAsync(Guid serverId, string stopReason, CancellationToken cancellationToken)
    {
        // Release the MatchId first, so a failed container removal cannot block the replacement.
        // The cleanup worker retries removal of Disposing servers by status, not by match.
        var updated = await db.GameServers
            .Where(row => row.ServerId == serverId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(row => row.MatchId, (Guid?)null)
                .SetProperty(row => row.Status, row => row.Status != GameServerStatus.Removed && row.Status != GameServerStatus.Disposing ? GameServerStatus.Disposing : row.Status)
                .SetProperty(row => row.DisposedAt, row => row.DisposedAt ?? DateTime.UtcNow)
                .SetProperty(row => row.StopReason, row => row.StopReason ?? stopReason), cancellationToken);
        // Filtered by ServerId only, so 0 means the row does not exist: nothing holds the MatchId and
        // there is no container to remove. Do not add a status filter here, or a Disposing/Removed row
        // would keep the MatchId and block the replacement.
        if (updated == 0)
            return;

        await allocator.RemoveServerAsync(serverId, cancellationToken);
        await heartbeats.RemoveAsync(serverId, cancellationToken);

        await db.GameServers
            .Where(row => row.ServerId == serverId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(row => row.Status, GameServerStatus.Removed)
                .SetProperty(row => row.RemovedAt, DateTime.UtcNow), cancellationToken);
    }
    
    // Force-remove the server and its container, regardless of its status or match assignment. 
    public async Task ForceRemoveServerAsync(Guid serverId, CancellationToken cancellationToken)
    {
        await allocator.RemoveServerAsync(serverId, cancellationToken);
        await heartbeats.RemoveAsync(serverId, cancellationToken);

        await db.GameServers
            .Where(row => row.ServerId == serverId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(row => row.Status, GameServerStatus.Removed)
                .SetProperty(row => row.RemovedAt, DateTime.UtcNow), cancellationToken);
    }
    
    public async Task ScheduleRemoveServerAsync(
        Guid serverId,
        string stopReason,
        CancellationToken cancellationToken
    ) {
        await db.GameServers
            .Where(row => row.ServerId == serverId
                          && row.Status != GameServerStatus.Removed
                          && row.Status != GameServerStatus.Disposing)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(row => row.Status, GameServerStatus.Disposing)
                .SetProperty(row => row.DisposedAt, DateTime.UtcNow)
                .SetProperty(row => row.StopReason, row => row.StopReason ?? stopReason), cancellationToken);
    }
    
    
    
    // Removes managed containers that no live server row owns: no row at all, or a Removed row.
    // These are left behind when a container is created after its row was removed (a lost match
    // lock during allocation) or when a worker crashes. Pending rows are skipped: their row is
    // inserted before the container is created, so an in-flight allocation always has a live row.
    public async Task<int> RemoveOrphanServersAsync(CancellationToken cancellationToken)
    {
        var managed = await allocator.ListManagedServersAsync(cancellationToken);
        if (managed.Length == 0)
            return 0;

        var owned = await db.GameServers.AsNoTracking()
            .Where(server => managed.Contains(server.ServerId) && server.Status != GameServerStatus.Removed)
            .Select(server => server.ServerId)
            .ToListAsync(cancellationToken);
        var removed = 0;
        foreach (var serverId in managed.Except(owned))
        {
            try
            {
                await allocator.RemoveServerAsync(serverId, cancellationToken);
                await heartbeats.RemoveAsync(serverId, cancellationToken);
                removed++;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                await Console.Error.WriteLineAsync($"Failed to remove orphan server container {serverId}: {ex.Message}");
            }
        }
        return removed;
    }

    // for cron job run
    public async Task CleanupStaleServersAsync(CancellationToken cancellationToken)
    {
        var staleServers = await db.GameServers
            .Where(s => s.Status == GameServerStatus.Disposing && s.DisposedAt < DateTime.UtcNow - timeouts.ServerDisposeTimeout)
            .ToListAsync(cancellationToken);
        foreach (var server in staleServers)
        {
            try
            {
                await allocator.RemoveServerAsync(server.ServerId, cancellationToken);
                await heartbeats.RemoveAsync(server.ServerId, cancellationToken);
                
                server.Status = GameServerStatus.Removed;
                server.RemovedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                // Log the error and continue with the next server.
                await Console.Error.WriteLineAsync($"Failed to remove server {server.ServerId}: {ex.Message}");
            }
        }

        
        staleServers = await db.GameServers
            .Where(s => s.Status == GameServerStatus.Running && s.AllocatedAt < DateTime.UtcNow - timeouts.ServerMaxLifetime)
            .ToListAsync(cancellationToken);
        foreach (var server in staleServers)
        {
            try
            {
                server.Status = GameServerStatus.Disposing;
                server.DisposedAt = DateTime.UtcNow;
                server.StopReason ??= "max lifetime exceeded";
                await db.SaveChangesAsync(cancellationToken);
                
                await allocator.RemoveServerAsync(server.ServerId, cancellationToken);
                await heartbeats.RemoveAsync(server.ServerId, cancellationToken);
                
                server.Status = GameServerStatus.Removed;
                server.RemovedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                // Log the error and continue with the next server.
                await Console.Error.WriteLineAsync($"Failed to remove server {server.ServerId}: {ex.Message}");
            }
        }
        
        staleServers = await db.GameServers
            .Where(s => s.Status == GameServerStatus.Pending && s.InitializedAt < DateTime.UtcNow - timeouts.ServerAllocationTimeout)
            .ToListAsync(cancellationToken);
        foreach (var server in staleServers)
        {
            try
            {
                server.Status = GameServerStatus.Disposing;
                server.DisposedAt = DateTime.UtcNow;
                server.StopReason ??= "allocation timeout";
                await db.SaveChangesAsync(cancellationToken);
                
                await allocator.RemoveServerAsync(server.ServerId, cancellationToken);
                await heartbeats.RemoveAsync(server.ServerId, cancellationToken);
                
                server.Status = GameServerStatus.Removed;
                server.RemovedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                // Log the error and continue with the next server.
                await Console.Error.WriteLineAsync($"Failed to remove server {server.ServerId}: {ex.Message}");
            }
        }
    }
}

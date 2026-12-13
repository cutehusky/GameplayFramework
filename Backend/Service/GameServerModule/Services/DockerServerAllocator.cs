using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Service.GameServerModule.Models;

namespace Service.GameServerModule.Services;

public sealed class DockerServerAllocator(IConfiguration configuration, TimeoutOptions timeouts) : IServerAllocator
{
    private const string OwnerLabel = "io.gameplayframework.server";
    private const string ScopeLabel = "io.gameplayframework.scope";
    private const string ReadyFile = "/tmp/gameplay-ready";
    private string Scope => configuration["Matchmaking:Docker:Network"] ?? "local";

    public ContainerRuntime GetRuntime() => ContainerRuntime.Docker;

    public async Task<ServerInfo> AllocateServerAsync(
        Guid serverId, 
        Guid matchId, 
        Dictionary<string, string> matchData,
        string callbackKey,
        GameServerMatchSettings settings,
        CancellationToken cancellationToken)
    {
        var image = configuration["Matchmaking:Docker:Image"] ?? "gameplay-dedicated:local";
        var network = configuration["Matchmaking:Docker:Network"];
        var address = configuration["Matchmaking:Docker:AdvertisedAddress"] ?? "127.0.0.1";
        var bindAddress = configuration["Matchmaking:Docker:BindAddress"] ?? "127.0.0.1";
        var backend = configuration["Matchmaking:Docker:BackendUrl"] ?? "http://host.docker.internal:17778";
        var name = ContainerName(serverId);
        var container = await InspectAsync(serverId, cancellationToken);
        if (container is null)
        {
            var arguments = new List<string>
            {
                "create", "--name", name, "--label", $"{OwnerLabel}={serverId:D}",
                "--label", $"{ScopeLabel}={Scope}",
                "--publish", $"{bindAddress}::7777/udp", "--env", "MATCH_SERVER_KEY",
                "--env", $"MATCH_ID={matchId:D}", 
                "--env", $"SERVER_ID={serverId:D}",
                "--env", $"MATCH_GROUP_SIZE={settings.PlayerIds.Count.ToString(CultureInfo.InvariantCulture)}",
                "--env", $"MATCH_PLAYER_IDS={string.Join(",", settings.PlayerIds.Select(id => id.ToString("D")))}",
                "--env", $"MATCH_JOIN_DEADLINE={settings.JoinDeadline.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)}",
                "--env", $"MATCH_FINALIZE_DEADLINE={settings.FinalizeDeadline.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)}",
                "--env", $"GAMEPLAY_BACKEND_URL={backend}",
                "--env", $"MATCH_ALLOW_HTTP={configuration["Matchmaking:Docker:AllowHttp"] ?? "false"}",
                "--env", $"CONNECTION_TOKEN_JWKS_URL={backend.TrimEnd('/')}/.well-known/jwks.json",
                "--env", $"CONNECTION_TOKEN_ISSUER={configuration["ConnectionTokens:Issuer"] ?? "gameplay-backend"}",
                "--env", $"CONNECTION_TOKEN_AUDIENCE={configuration["ConnectionTokens:Audience"] ?? "unity-dedicated-server"}",
                "--env", $"MATCH_DATA={JsonSerializer.Serialize(matchData)}",
                "--env", $"MATCH_READY_FILE={ReadyFile}"
            };
            if (!string.IsNullOrWhiteSpace(network)) arguments.AddRange(["--network", network]);
            arguments.Add(image);
            var created = await DockerAsync(arguments, cancellationToken, callbackKey);
            if (created.ExitCode != 0 && await InspectAsync(serverId, cancellationToken) is null)
                throw new InvalidOperationException($"Could not create Unity server container: {created.Error.Trim()}");
        }
        if (container?.Running != true)
        {
            // A previous attempt may have exited before becoming ready.
            await RequireDockerAsync(["start", name], cancellationToken);
        }

        while (true)
        {
            container = await InspectAsync(serverId, cancellationToken);
            if (container is not { Running: true })
                throw new InvalidOperationException($"Unity server container {name} exited during startup.");
            var ready = await DockerAsync(["exec", name, "test", "-f", ReadyFile], cancellationToken);
            if (ready.ExitCode == 0 && container.Port is { } port)
                return new ServerInfo { ContainerId = container.Id, IpAddress = address, Port = port };
            await Task.Delay(timeouts.ServerReadyPoll, cancellationToken);
        }
    }

    public async Task<bool> IsRunningAsync(Guid serverId, CancellationToken cancellationToken) =>
        (await InspectAsync(serverId, cancellationToken))?.Running == true;

    public async Task<Guid[]> ListManagedServersAsync(CancellationToken cancellationToken)
    {
        var result = await DockerAsync(["container", "ls", "--all", "--filter", $"label={ScopeLabel}={Scope}",
            "--format", "{{.Label \"" + OwnerLabel + "\"}}"], cancellationToken);
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"Could not list Unity server containers: {result.Error.Trim()}");
        return result.Output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(line => Guid.TryParse(line, out _)).Select(Guid.Parse).ToArray();
    }

    public async Task RemoveServerAsync(Guid serverId, CancellationToken cancellationToken)
    {
        if (await InspectAsync(serverId, cancellationToken) is not { } container) return;

        var removed = await DockerAsync(["rm", "-f", container.Id], cancellationToken);
        if (removed.ExitCode != 0 && await InspectAsync(serverId, cancellationToken) is not null)
            throw new InvalidOperationException($"Could not remove Unity server container: {removed.Error.Trim()}");
    }

    private async Task<Container?> InspectAsync(Guid serverId, CancellationToken cancellationToken)
    {
        var name = ContainerName(serverId);
        var result = await DockerAsync(["inspect", "--type", "container", "--format",
            "{{.Id}}|{{index .Config.Labels \"" + OwnerLabel + "\"}}|{{.State.Running}}|{{json (index .NetworkSettings.Ports \"7777/udp\")}}",
            name], cancellationToken);
        if (result.ExitCode != 0 && (result.Error.Contains("No such object", StringComparison.OrdinalIgnoreCase) ||
            result.Error.Contains("No such container", StringComparison.OrdinalIgnoreCase)))
            return null;
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"Could not inspect Unity server container: {result.Error.Trim()}");

        var fields = result.Output.Trim().Split('|', 4);
        if (fields.Length != 4 || fields[1] != serverId.ToString("D"))
            throw new InvalidOperationException($"Container {name} does not belong to this game server.");
        using var ports = JsonDocument.Parse(fields[3]);
        var port = ports.RootElement is { ValueKind: JsonValueKind.Array } bindings && bindings.GetArrayLength() > 0 &&
            int.TryParse(bindings[0].GetProperty("HostPort").GetString(), CultureInfo.InvariantCulture, out var hostPort)
            ? (int?)hostPort : null;
        return new(fields[0], fields[2] == "true", port);
    }

    private async Task RequireDockerAsync(string[] arguments, CancellationToken cancellationToken)
    {
        var result = await DockerAsync(arguments, cancellationToken);
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"Docker {arguments[0]} failed: {result.Error.Trim()}");
    }

    private async Task<(int ExitCode, string Output, string Error)> DockerAsync(
        IEnumerable<string> arguments, CancellationToken cancellationToken, string? callbackKey = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(configuration["Matchmaking:Docker:Executable"] ?? "docker")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        if (callbackKey is not null) start.Environment["MATCH_SERVER_KEY"] = callbackKey;
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start Docker.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            await process.WaitForExitAsync(cancellationToken);
            throw;
        }
        return (process.ExitCode, await output, await error);
    }

    private static string ContainerName(Guid serverId) => $"gameplay-server-{serverId:N}";
    private sealed record Container(string Id, bool Running, int? Port);
}

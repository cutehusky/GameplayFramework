namespace Service;

/// <summary>
/// Every backend timeout, TTL and interval that is not a per-queue matchmaking rule, bound from the
/// "Timeouts" configuration section. Per-queue rules (ticket TTL, confirmation, allocation, finalize grace)
/// stay in Matchmaking:Queues:{queue}.
/// </summary>
public sealed class TimeoutOptions
{
    public const string SectionName = "Timeouts";

    // --- Workers ---
    // Worker names accepted in WorkerScanIntervalOverrides.
    public const string MatchmakingWorker = "Matchmaking";   // grouping and confirmation deadlines
    public const string MatchStartWorker = "MatchStart";     // start queue, start deadlines, persisted timeouts
    public const string MatchCleanupWorker = "MatchCleanup"; // in-progress matches whose server is lost
    public const string CompleteDeadlineWorker = "CompleteDeadline"; // in-progress matches past CompleteDeadlineAt
    public const string ServerCleanupWorker = "ServerCleanup"; // stale server rows and their containers
    public const string OrphanCleanupWorker = "OrphanCleanup"; // containers without a live server row
    private static readonly string[] WorkerNames =
    [
        MatchmakingWorker, MatchStartWorker, MatchCleanupWorker, CompleteDeadlineWorker, ServerCleanupWorker,
        OrphanCleanupWorker
    ];

    // Default scan interval for every cron worker.
    public int WorkerScanIntervalSeconds { get; set; } = 5;
    // Optional per-worker scan interval, keyed by worker name (e.g. "Timeouts:WorkerScanIntervalOverrides:ServerCleanup": 30).
    // A worker without an entry uses WorkerScanIntervalSeconds.
    public Dictionary<string, int> WorkerScanIntervalOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    // Default tick of the OrphanCleanup worker, which lists containers through Docker (so less often).
    // WorkerScanIntervalOverrides:OrphanCleanup takes precedence.
    public int OrphanScanIntervalSeconds { get; set; } = 60;

    // --- Game servers ---
    // A Running server older than this is stopped and its in-progress match cancelled.
    // Also the lifetime of the server's Redis callback credential.
    public int ServerMaxLifetimeMinutes { get; set; } = 180;
    // A Pending server (allocation never finished) older than this is removed.
    public int ServerAllocationTimeoutMinutes { get; set; } = 10;
    // A Disposing server older than this is force-removed.
    public int ServerDisposeTimeoutMinutes { get; set; } = 10;
    // Delay between checks for the container's ready file during allocation.
    public int ServerReadyPollMilliseconds { get; set; } = 500;
    // A heartbeat key expires this long after the last heartbeat; no key means the server is considered lost.
    // Must be well above the Unity server's heartbeat interval (5 s).
    public int HeartbeatTtlSeconds { get; set; } = 30;
    // A new server is not judged by its heartbeat until it is this old.
    public int HeartbeatStartupGraceSeconds { get; set; } = 60;

    // --- Matchmaking ---
    // How long a player's ticket cancel waits for the queue lock before answering 503.
    public int QueueLockTimeoutSeconds { get; set; } = 5;

    // --- Tokens and caches ---
    // Lifetime of a game-server connection token (1-120).
    public int ConnectionTokenLifetimeSeconds { get; set; } = 60;
    // Redis cache lifetime of a player profile.
    public int PlayerProfileCacheTtlSeconds { get; set; } = 300;

    public TimeSpan WorkerScanInterval => TimeSpan.FromSeconds(WorkerScanIntervalSeconds);

    // The worker's override if set, else its own default (when it has one), else WorkerScanIntervalSeconds.
    public TimeSpan ScanIntervalFor(string worker, int? defaultSeconds = null) =>
        TimeSpan.FromSeconds(WorkerScanIntervalOverrides.TryGetValue(worker, out var seconds)
            ? seconds
            : defaultSeconds ?? WorkerScanIntervalSeconds);
    public TimeSpan OrphanScanInterval => TimeSpan.FromSeconds(OrphanScanIntervalSeconds);
    public TimeSpan ServerMaxLifetime => TimeSpan.FromMinutes(ServerMaxLifetimeMinutes);
    public TimeSpan ServerAllocationTimeout => TimeSpan.FromMinutes(ServerAllocationTimeoutMinutes);
    public TimeSpan ServerDisposeTimeout => TimeSpan.FromMinutes(ServerDisposeTimeoutMinutes);
    public TimeSpan ServerReadyPoll => TimeSpan.FromMilliseconds(ServerReadyPollMilliseconds);
    public TimeSpan HeartbeatTtl => TimeSpan.FromSeconds(HeartbeatTtlSeconds);
    public TimeSpan HeartbeatStartupGrace => TimeSpan.FromSeconds(HeartbeatStartupGraceSeconds);
    public TimeSpan QueueLockTimeout => TimeSpan.FromSeconds(QueueLockTimeoutSeconds);
    public TimeSpan PlayerProfileCacheTtl => TimeSpan.FromSeconds(PlayerProfileCacheTtlSeconds);

    public void Validate()
    {
        void Positive(int value, string name)
        {
            if (value < 1)
                throw new InvalidOperationException($"{SectionName}:{name} must be positive.");
        }

        Positive(WorkerScanIntervalSeconds, nameof(WorkerScanIntervalSeconds));
        foreach (var (worker, seconds) in WorkerScanIntervalOverrides)
        {
            // Catch typos: an unknown name would otherwise be ignored silently.
            if (!WorkerNames.Contains(worker, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"{SectionName}:{nameof(WorkerScanIntervalOverrides)}:{worker} is not a " +
                                                    $"known worker. Use one of: {string.Join(", ", WorkerNames)}.");
            Positive(seconds, $"{nameof(WorkerScanIntervalOverrides)}:{worker}");
        }
        Positive(OrphanScanIntervalSeconds, nameof(OrphanScanIntervalSeconds));
        Positive(ServerMaxLifetimeMinutes, nameof(ServerMaxLifetimeMinutes));
        Positive(ServerAllocationTimeoutMinutes, nameof(ServerAllocationTimeoutMinutes));
        Positive(ServerDisposeTimeoutMinutes, nameof(ServerDisposeTimeoutMinutes));
        Positive(ServerReadyPollMilliseconds, nameof(ServerReadyPollMilliseconds));
        Positive(HeartbeatStartupGraceSeconds, nameof(HeartbeatStartupGraceSeconds));
        Positive(QueueLockTimeoutSeconds, nameof(QueueLockTimeoutSeconds));
        Positive(PlayerProfileCacheTtlSeconds, nameof(PlayerProfileCacheTtlSeconds));
        if (HeartbeatTtlSeconds < 10)
            throw new InvalidOperationException($"{SectionName}:{nameof(HeartbeatTtlSeconds)} must be at least 10 " +
                                                "(the Unity server sends a heartbeat every 5 seconds).");
        if (ConnectionTokenLifetimeSeconds is < 1 or > 120)
            throw new InvalidOperationException($"{SectionName}:{nameof(ConnectionTokenLifetimeSeconds)} must be from 1 to 120.");
    }
}

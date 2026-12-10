using Microsoft.Extensions.Logging;

namespace Service.Shared;

public class DualCacheInvalidate
{
    // Invalidates now, then again after a delay, so a reader that loaded the old value just before the
    // database change and wrote it back to the cache afterwards gets cleared too.
    public static async Task InvalidateCacheWithDelayAsync(
        Func<CancellationToken, Task> invalidateCacheFunc,
        TimeSpan delay,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        await invalidateCacheFunc(cancellationToken);
        // The second pass must not depend on the request: it outlives it, and a client disconnect
        // would otherwise cancel the delay and skip the invalidation.
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, CancellationToken.None);
                await invalidateCacheFunc(CancellationToken.None);
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Delayed cache invalidation failed.");
            }
        }, CancellationToken.None);
    }
}

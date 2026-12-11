using Microsoft.EntityFrameworkCore;

namespace Service.Shared;

public class DbLock
{
    public static async Task WithLockAsync(AppDbContext db, string lockKey, CancellationToken cancellationToken = default)
    {
        // Acquire a lock using PostgreSQL advisory locks.
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtext({0}))", [lockKey], cancellationToken);
    }


    public static async Task LockItemsAsync(AppDbContext db,
        string lockKey,
        List<Guid> itemIds, 
        CancellationToken token)
    {
        itemIds.Sort();
        await WithLockAsync(db, $"{lockKey}_{string.Join(":", itemIds)}", token);
    }
}
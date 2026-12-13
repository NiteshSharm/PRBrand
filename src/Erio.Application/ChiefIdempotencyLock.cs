using System.Data;
using Erio.Application.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

internal static class ChiefIdempotencyLock
{
    public static Task AcquireResearchAsync(EditorialDbContext db, Guid ownerId, Guid key,
        CancellationToken ct) => AcquireAsync(db, "ChiefResearchRun", ownerId, key, ct);

    public static Task AcquireDiscoveryAsync(EditorialDbContext db, Guid ownerId, Guid key,
        CancellationToken ct) => AcquireAsync(db, "ChiefDiscoveryRun", ownerId, key, ct);

    public static Task AcquireScoutAsync(EditorialDbContext db, Guid ownerId, Guid key,
        CancellationToken ct) => AcquireAsync(db, "ChiefScoutRun", ownerId, key, ct);

    public static Task AcquireWatchAsync(EditorialDbContext db, Guid ownerId, Guid key,
        CancellationToken ct) => AcquireAsync(db, "ChiefWebsiteWatch", ownerId, key, ct);

    private static async Task AcquireAsync(EditorialDbContext db, string operation,
        Guid ownerId, Guid key, CancellationToken ct)
    {
        var result = new SqlParameter("@lockResult", SqlDbType.Int)
        { Direction = ParameterDirection.Output };
        var resource = new SqlParameter("@resource", SqlDbType.NVarChar, 255)
        { Value = $"Erio:{operation}:{ownerId:N}:{key:N}" };
        await db.Database.ExecuteSqlRawAsync("""
            EXEC @lockResult = sys.sp_getapplock
                @Resource = @resource,
                @LockMode = N'Exclusive',
                @LockOwner = N'Transaction',
                @LockTimeout = 15000;
            """, [result, resource], ct);
        if (result.Value is not int lockResult)
            throw new InvalidOperationException("SQL Server did not return an idempotency lock result.");
        if (lockResult < 0)
            throw EditorialException.Conflict("idempotencyBusy",
                "A request with this idempotency key is in progress. Retry with the same key.");
    }
}

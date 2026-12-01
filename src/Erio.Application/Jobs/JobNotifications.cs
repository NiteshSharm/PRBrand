using Erio.Application.Capture;
using Erio.Application.Persistence;
using Erio.Ports;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application.Jobs;

// Notifications contain only scope/ID/correlation. A lost, duplicate or forged
// wakeup cannot bypass the SQL ledger or create a second result. SQL polling is
// always available, including after a queue outage.
public sealed class JobNotifications(EditorialDbContext db, JobQueue transport)
{
    public async Task DispatchPendingAsync(CancellationToken ct)
    {
        var queue = transport.Transport;
        if (queue is null) return; // Explicit SQL-polling mode; no transport exists.
        var now = DateTimeOffset.UtcNow;
        var pending = await db.BackgroundJobs.AsNoTracking().Where(x => x.PurgedAt == null &&
                x.NotificationPending && x.NotificationAttempts < 3 &&
                (x.NotificationNextAt == null || x.NotificationNextAt <= now) &&
                (x.Status == "queued" || x.Status == "failed"))
            .OrderBy(x => x.CreatedAt).Take(20)
            .Select(x => new { x.Id, x.WorkspaceId, x.ExecutiveId, x.CorrelationId }).ToArrayAsync(ct);
        foreach (var job in pending)
        {
            var succeeded = false;
            try
            {
                await queue.EnqueueAsync(new(job.Id, job.WorkspaceId, job.ExecutiveId, job.CorrelationId), ct);
                succeeded = true;
            }
            catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException and not StackOverflowException)
            {
                CaptureTelemetry.Provider("queueNotification", "failedSqlPollingAvailable");
            }
            await db.BackgroundJobs.Where(x => x.Id == job.Id && x.PurgedAt == null && x.NotificationPending)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.NotificationPending, !succeeded)
                    .SetProperty(x => x.NotificationAttempts, x => x.NotificationAttempts + 1)
                    .SetProperty(x => x.NotificationErrorCode, succeeded ? null : "queueNotificationFailed")
                    .SetProperty(x => x.NotificationNextAt, succeeded ? null : (DateTimeOffset?)DateTimeOffset.UtcNow.AddSeconds(30)), ct);
        }
    }
}

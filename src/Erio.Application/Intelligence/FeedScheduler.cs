using Erio.Application.Capture;
using Erio.Application.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application.Intelligence;

public sealed class FeedScheduler(
    EditorialDbContext db, SourceService sources, IntelligenceRuntime runtime, CaptureRuntime capture, TimeProvider time)
{
    public async Task<int> ScheduleDueAsync(CancellationToken ct = default)
    {
        if (!runtime.Configured || !capture.Queue.Configured) return 0;
        var now = time.GetUtcNow();
        // Metadata discovery is not resource authorization; every enqueue below
        // reacquires the workspace guard and the responsible editor's grant.
        var due = await db.Sources.AsNoTracking().Where(x => x.Enabled && x.NextRunAt <= now)
            .OrderBy(x => x.NextRunAt).ThenBy(x => x.Id)
            .Select(x => new { x.ActorId, x.WorkspaceId, x.ExecutiveId, x.Id }).Take(100).ToArrayAsync(ct);
        var scheduled = 0;
        foreach (var source in due)
        {
            try
            {
                if (await sources.ScheduleAsync(source.ActorId, source.WorkspaceId, source.ExecutiveId, source.Id, ct)) scheduled++;
            }
            catch (EditorialException e) when (e.Status is 403 or 404 or 409)
            {
                // A withdrawn editor/changed source is not authority to enqueue.
                db.ChangeTracker.Clear();
            }
        }
        return scheduled;
    }
}

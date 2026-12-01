using System.Data;
using Erio.Application.Persistence;
using Erio.Ports;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application.Capture;

// Narrow capture erasure repository. It never disables immutability or returns
// private data. System sweeps can only purge already-tombstoned capture objects.
public sealed class CaptureErasure(EditorialDbContext db, IAudioStore audio)
{
    public async Task TombstoneRecordingAsync(Recording recording, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Workspace guard required.");
        recording.Status = "deleted"; recording.Transcript = null; recording.TranscriptReviewed = false;
        recording.FileName = ""; recording.Size = 0; recording.ErrorCode = null;
        recording.AudioPurgePending = true; recording.Version++;
        var jobs = await db.BackgroundJobs.Where(x => x.WorkspaceId == recording.WorkspaceId &&
            x.ExecutiveId == recording.ExecutiveId && x.ResourceId == recording.Id).ToArrayAsync(ct);
        foreach (var job in jobs)
        {
            job.Status = "cancelled"; job.InputPayload = null; job.ResultVersionId = null;
            job.PurgedAt = DateTimeOffset.UtcNow; job.Recoverable = false; job.NextAttemptAt = null;
            job.LeaseToken = null; job.LeaseExpiresAt = null; job.ErrorCode = "resourceDeleted";
            job.NotificationPending = false; job.Version++;
        }
    }

    public async Task TombstoneAcceptedInsightAsync(Guid w, Guid e, Guid insightId, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Workspace guard required.");
        var recordings = await db.Recordings.Where(x => x.WorkspaceId == w && x.ExecutiveId == e &&
            x.AcceptedInsightId == insightId && x.Status != "deleted").ToArrayAsync(ct);
        foreach (var recording in recordings) await TombstoneRecordingAsync(recording, ct);
        var interviews = await db.Interviews.Where(x => x.WorkspaceId == w && x.ExecutiveId == e &&
            x.AcceptedInsightId == insightId && x.Status != "deleted").ToArrayAsync(ct);
        foreach (var interview in interviews)
        {
            interview.Status = "deleted"; interview.Transcript = ""; interview.QuestionsJson = "[]";
            interview.TurnsJson = "[]"; interview.SuggestedInsight = null;
            interview.SuggestedPositioning = null; interview.SuggestionJson = null; interview.Version++;
        }
    }

    public async Task AbortUploadAsync(Guid w, Guid e, Guid id, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct))
        {
            await LockWorkspaceAsync(w, ct);
            var r = await db.Recordings.SingleOrDefaultAsync(x => x.WorkspaceId == w && x.ExecutiveId == e &&
                x.Id == id && x.Status == "uploading", ct);
            if (r is not null) await TombstoneRecordingAsync(r, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        await PurgeAudioAsync(w, e, id, ct);
    }

    public async Task<bool> PurgeAudioAsync(Guid w, Guid e, Guid id, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var pending = await db.Recordings.AsNoTracking().AnyAsync(x => x.WorkspaceId == w &&
            x.ExecutiveId == e && x.Id == id && x.Status == "deleted" && x.AudioPurgePending, ct);
        if (!pending) return true;
        try { await audio.DeleteAsync(new(w, e, id), ct); }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException and not StackOverflowException)
        {
            CaptureTelemetry.Provider("audioDeletion", "pending");
            return false;
        }
        // This conditional non-content update cannot revive material or touch an
        // active object. Blob version/soft-delete/backups are an operator policy.
        await db.Recordings.Where(x => x.WorkspaceId == w && x.ExecutiveId == e && x.Id == id &&
            x.Status == "deleted" && x.AudioPurgePending).ExecuteUpdateAsync(s =>
                s.SetProperty(x => x.AudioPurgePending, false).SetProperty(x => x.Version, x => x.Version + 1), ct);
        return true;
    }

    public async Task<int> PurgePendingAsync(CancellationToken ct)
    {
        var pending = await db.Recordings.AsNoTracking().Where(x => x.Status == "deleted" && x.AudioPurgePending)
            .OrderBy(x => x.Id).Select(x => new { x.WorkspaceId, x.ExecutiveId, x.Id }).Take(20).ToArrayAsync(ct);
        var purged = 0;
        foreach (var r in pending)
            if (await PurgeAudioAsync(r.WorkspaceId, r.ExecutiveId, r.Id, ct)) purged++;
        return purged;
    }

    public async Task<bool> PurgeAcceptedInsightAudioAsync(Guid w, Guid e, Guid id, CancellationToken ct)
    {
        var recordings = await db.Recordings.AsNoTracking().Where(x => x.WorkspaceId == w &&
            x.ExecutiveId == e && x.AcceptedInsightId == id && x.Status == "deleted" && x.AudioPurgePending)
            .Select(x => x.Id).ToArrayAsync(ct);
        var complete = true;
        foreach (var recording in recordings)
            if (!await PurgeAudioAsync(w, e, recording, ct)) complete = false;
        return complete;
    }

    private async Task LockWorkspaceAsync(Guid w, CancellationToken ct) =>
        _ = await db.Workspaces.FromSqlInterpolated($"SELECT * FROM [Workspaces] WITH (UPDLOCK,HOLDLOCK) WHERE [Id]={w}")
            .SingleAsync(ct);
}

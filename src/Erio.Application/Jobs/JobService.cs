using System.Text.Json;
using Erio.Application.Capture;
using Erio.Application.Persistence;
using Erio.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application.Jobs;

public sealed class JobService(EditorialDbContext db, WorkspaceGate gate, JobLedger ledger, JobHandlerRegistry handlers)
{
    public Task<JobDto[]> ListAsync(EditorialActor actor, Guid w, Guid e, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Scope, async scope =>
        {
            var kinds = handlers.Kinds.Where(kind => JobHandlerRegistry.CanRead(scope, handlers.Find(kind)!.Capability)).ToArray();
            return (await db.BackgroundJobs.Where(x => x.WorkspaceId == w && x.ExecutiveId == e &&
                    x.PurgedAt == null && kinds.Contains(x.Kind))
                .OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Take(100).ToArrayAsync(ct)).Select(JobLedger.Dto).ToArray();
        }, ct);

    public Task<JobDto> GetAsync(EditorialActor actor, Guid w, Guid e, Guid id, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Scope, async scope =>
        {
            var job = await FindAsync(w, e, id, ct);
            Authorize(scope, job);
            return JobLedger.Dto(job);
        }, ct);

    public Task<JobDto> RetryAsync(EditorialActor actor, Guid w, Guid e, Guid id, Guid key, VersionRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Scope, async scope =>
        {
            var job = await FindAsync(w, e, id, ct);
            Authorize(scope, job);
            var fingerprint = Validation.Hash(JsonSerializer.Serialize(new
            {
                operation = "retry",
                workspaceId = w,
                executiveId = e,
                actorId = actor.AccountId,
                jobId = id,
                expectedVersion = r.ExpectedVersion
            }));
            if (await ledger.ReplayAsync(w, e, actor.AccountId, key, "retry", fingerprint, ct) is { } replay)
                return JobLedger.Dto(replay);
            Validation.Version(r.ExpectedVersion, job.Version);
            if (job.Status == "needsReconciliation")
                throw EditorialException.Conflict("reconciliationRequired", "The previous external outcome is unknown. Reconcile it before any resend.");
            if (job.Status != "failed" || !job.Recoverable || job.Attempts >= job.MaxAttempts)
                throw EditorialException.Conflict("jobNotRetryable", "Only a recoverable failed job below its attempt limit can be retried.");
            await handlers.Find(job.Kind)!.PrepareRetryAsync(job, ct);
            job.Status = "queued"; job.Recoverable = false; job.ErrorCode = null;
            job.DispatchedAt = null; job.NextAttemptAt = await ledger.DatabaseNowAsync(ct);
            job.FinishedAt = null; job.NotificationPending = true; job.NotificationAttempts = 0;
            job.NotificationNextAt = null; job.NotificationErrorCode = null; job.Version++;
            ledger.AddReceipt(job, actor.AccountId, key, "retry", fingerprint);
            CaptureAudit.Add(db, actor, w, e, "job.retry.requested", "job", id);
            return JobLedger.Dto(job);
        }, ct);

    private async Task<BackgroundJob> FindAsync(Guid w, Guid e, Guid id, CancellationToken ct) =>
        await db.BackgroundJobs.SingleOrDefaultAsync(x => x.WorkspaceId == w && x.ExecutiveId == e &&
            x.Id == id && x.PurgedAt == null, ct) ?? throw EditorialException.Missing();

    private void Authorize(AuthorizedScope scope, BackgroundJob job)
    {
        var handler = handlers.Find(job.Kind) ?? throw EditorialException.Missing();
        if (!JobHandlerRegistry.CanRead(scope, handler.Capability)) throw EditorialException.Denied();
    }
}

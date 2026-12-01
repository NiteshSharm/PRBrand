using Erio.Application.Capture;
using Erio.Application.Persistence;
using Erio.Ports;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erio.Application.Jobs;

public sealed class JobProcessor(
    EditorialDbContext db, WorkspaceGate gate, JobLedger ledger,
    JobHandlerRegistry handlers, IServiceScopeFactory scopes)
{
    public async Task<bool> ProcessOneAsync(WorkNotification? notification = null, CancellationToken ct = default)
    {
        var lease = await ledger.ClaimAsync(handlers.Kinds, notification, ct);
        if (lease is null) return false;
        await ProcessLeaseAsync(lease, ct);
        return true;
    }

    public async Task ProcessLeaseAsync(JobLease lease, CancellationToken ct = default)
    {
        var handler = handlers.Find(lease.Kind);
        if (handler is null)
        {
            await ledger.FailAsync(lease, "unsupportedJobKind", false, false, false, ct);
            return;
        }
        try
        {
            var input = await gate.RunAsync(lease.ActorId, lease.WorkspaceId, lease.ExecutiveId, handler.Capability, async _ =>
            {
                var job = await ledger.LockLeaseAsync(lease, ct) ?? throw new JobLeaseLostException();
                var prepared = await handler.PrepareAsync(job, ct);
                await ledger.MarkDispatchedAsync(job, lease, ct);
                return prepared;
            }, ct);
            JobOutput output;
            using (var work = CancellationTokenSource.CreateLinkedTokenSource(ct))
            using (var renewal = new CancellationTokenSource())
            {
                work.CancelAfter(TimeSpan.FromMinutes(5));
                var renewer = RenewAsync(lease, work, renewal.Token);
                try
                {
                    if (db.Database.CurrentTransaction is not null)
                        throw new InvalidOperationException("Provider work cannot run inside a SQL transaction.");
                    output = await handler.ExecuteAsync(input, work.Token);
                    work.Token.ThrowIfCancellationRequested();
                }
                finally
                {
                    await renewal.CancelAsync();
                    await renewer;
                }
            }
            await gate.RunAsync(lease.ActorId, lease.WorkspaceId, lease.ExecutiveId, handler.Capability, async _ =>
            {
                var job = await ledger.LockLeaseAsync(lease, ct) ?? throw new JobLeaseLostException();
                var resultVersion = await handler.CommitAsync(job, input, output, ct);
                await ledger.CompleteAsync(job, lease, resultVersion, ct);
                return true;
            }, ct);
            CaptureTelemetry.Job(lease.Kind, "succeeded");
        }
        catch (JobLeaseLostException)
        {
            // A lease loss is not permission to overwrite another result.
            db.ChangeTracker.Clear();
            CaptureTelemetry.Job(lease.Kind, "leaseLost");
        }
        catch (ProviderFailureException e)
        {
            await RecordFailureAsync(lease, handler, e.Code, e.Retryable, e.OutcomeUncertain, false);
        }
        catch (ProviderOutputException e)
        {
            await RecordFailureAsync(lease, handler, e.Code, false, false, false);
        }
        catch (EditorialException e)
        {
            await RecordFailureAsync(lease, handler,
                e.Status is 403 or 404 ? "authorizationOrResourceChanged" : e.Code, false, false, e.Status is 403 or 404 or 409);
        }
        catch (OperationCanceledException)
        {
            // Dispatch was persisted before provider IO. Shutdown/timeout is
            // potentially ambiguous, never an automatic external resend.
            await RecordFailureAsync(lease, handler, "jobInterruptedAfterDispatch", false, true, false);
        }
        catch (Exception e) when (e is not OutOfMemoryException and not StackOverflowException)
        {
            // Do not log exception messages/provider bodies or private payloads.
            await RecordFailureAsync(lease, handler, "jobExecutionFailed", false, false, false);
        }
    }

    private async Task RecordFailureAsync(
        JobLease lease, IJobHandler handler, string code, bool recoverable, bool uncertain, bool invalidated)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var ct = timeout.Token;
        code = JobLedger.SafeCode(code);
        db.ChangeTracker.Clear();
        try
        {
            await gate.RunAsync(lease.ActorId, lease.WorkspaceId, lease.ExecutiveId, handler.Capability, async _ =>
            {
                var job = await ledger.LockLeaseAsync(lease, ct) ?? throw new JobLeaseLostException();
                await handler.ApplyFailureAsync(job, code, ct);
                await db.SaveChangesAsync(ct);
                if (!await ledger.FailAsync(lease, code, recoverable, uncertain, invalidated, ct))
                    throw new JobLeaseLostException();
                db.Entry(job).State = EntityState.Detached;
                CaptureAudit.Add(db, new(lease.ActorId, lease.CorrelationId), lease.WorkspaceId, lease.ExecutiveId,
                    uncertain ? "job.needsReconciliation" : "job.failed", "job", lease.JobId);
                return true;
            }, ct);
        }
        catch (EditorialException)
        {
            // Revoked actors cannot retrieve resource content even to fail a job.
            // Only a token/epoch-fenced metadata update is allowed here.
            db.ChangeTracker.Clear();
            await ledger.FailAsync(lease, "authorizationOrResourceChanged", false, false, true, ct);
        }
        catch (JobLeaseLostException) { db.ChangeTracker.Clear(); }
    }

    private async Task RenewAsync(JobLease lease, CancellationTokenSource work, CancellationToken stop)
    {
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(30), stop);
                await using var scope = scopes.CreateAsyncScope();
                if (!await scope.ServiceProvider.GetRequiredService<JobLedger>().RenewAsync(lease, stop))
                {
                    await work.CancelAsync();
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception e) when (e is not OutOfMemoryException and not StackOverflowException)
        {
            await work.CancelAsync();
        }
    }
}

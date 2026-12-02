using System.Data;
using System.Data.Common;
using Erio.Application.Capture;
using Erio.Application.Persistence;
using Erio.Contracts;
using Erio.Ports;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Erio.Application.Jobs;

public sealed class JobLedger(EditorialDbContext db, JobHandlerRegistry handlers)
{
    public const int LeaseSeconds = 120;
    public static JobDto Dto(BackgroundJob j) => new(j.Id, j.ExecutiveId, j.Kind, j.ResourceId, j.Status,
        j.Attempts, j.MaxAttempts, j.NextAttemptAt, j.ErrorCode, j.Provider, j.Version, j.CreatedAt)
    { ResultVersionId = j.ResultVersionId };

    // Called inside a feature's authorized workspace guard. The unique index is
    // a second line of defense, not a substitute for scope/permission checks.
    public async Task<BackgroundJob?> ReplayAsync(
        Guid w, Guid e, Guid actor, Guid key, string operation, string fingerprint, CancellationToken ct)
    {
        RequireTransaction();
        Validation.Id(key, "Idempotency-Key");
        var receipt = await db.JobCommandReceipts.SingleOrDefaultAsync(x => x.WorkspaceId == w && x.IdempotencyKey == key, ct);
        if (receipt is null) return null;
        if (receipt.ExecutiveId != e || receipt.ActorId != actor ||
            !string.Equals(receipt.Operation, operation, StringComparison.Ordinal) ||
            !string.Equals(receipt.Fingerprint, fingerprint, StringComparison.Ordinal))
            throw EditorialException.Conflict("idempotencyConflict", "This Idempotency-Key was already used for a different command.");
        var job = await db.BackgroundJobs.SingleOrDefaultAsync(x => x.WorkspaceId == w && x.ExecutiveId == e &&
            x.Id == receipt.JobId && x.PurgedAt == null, ct) ?? throw EditorialException.Missing();
        return job;
    }

    public async Task<BackgroundJob> EnqueueAsync(EnqueueJob r, CancellationToken ct)
    {
        RequireTransaction();
        if (handlers.Find(r.Kind) is null)
            throw EditorialException.Invalid("This job kind has no implemented handler.");
        Validation.Id(r.WorkspaceId, "workspaceId"); Validation.Id(r.ExecutiveId, "executiveId");
        Validation.Id(r.ActorId, "actorId"); Validation.Id(r.ResourceId, "resourceId");
        if (r.ResourceVersion < 1) throw EditorialException.Invalid("A positive resource revision is required.");
        Validation.Text(r.Provider, "provider", 100); Validation.Text(r.Model, "model", 200, false);
        Validation.Text(r.PromptVersion, "promptVersion", 100, false);
        if (r.Fingerprint.Length != 64 || !r.Fingerprint.All(char.IsAsciiHexDigit))
            throw EditorialException.Invalid("A SHA-256 command fingerprint is required.");
        if (await ReplayAsync(r.WorkspaceId, r.ExecutiveId, r.ActorId, r.IdempotencyKey, "enqueue", r.Fingerprint, ct) is { } replay)
            return replay;
        Validation.Text(r.PrivatePayload, "job input", 262144);
        var job = new BackgroundJob
        {
            Id = Guid.NewGuid(),
            WorkspaceId = r.WorkspaceId,
            ExecutiveId = r.ExecutiveId,
            ActorId = r.ActorId,
            ResourceId = r.ResourceId,
            ResourceVersion = r.ResourceVersion,
            Kind = r.Kind,
            Provider = r.Provider,
            Model = r.Model,
            PromptVersion = r.PromptVersion,
            InputPayload = r.PrivatePayload,
            CorrelationId = Guid.NewGuid().ToString("N"),
            CreatedAt = DateTimeOffset.UtcNow,
            NotificationPending = true
        };
        db.BackgroundJobs.Add(job);
        AddReceipt(job, r.ActorId, r.IdempotencyKey, "enqueue", r.Fingerprint);
        CaptureTelemetry.Job(job.Kind, "queued");
        return job;
    }

    public void AddReceipt(BackgroundJob job, Guid actor, Guid key, string operation, string fingerprint)
    {
        RequireTransaction();
        db.JobCommandReceipts.Add(new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = job.WorkspaceId,
            ExecutiveId = job.ExecutiveId,
            ActorId = actor,
            JobId = job.Id,
            IdempotencyKey = key,
            Operation = operation,
            Fingerprint = fingerprint
        });
    }

    public async Task<JobLease?> ClaimAsync(
        IReadOnlyList<string> kinds, WorkNotification? notification = null, CancellationToken ct = default)
    {
        if (kinds.Count == 0) return null;
        if (db.Database.CurrentTransaction is not null) throw new InvalidOperationException("Claim must be outside a workspace transaction.");
        await RecoverExpiredAsync(ct);
        await using var command = await CommandAsync(ct);
        var names = kinds.Select((kind, i) => { Add(command, "@kind" + i, kind); return "@kind" + i; }).ToArray();
        var token = Guid.NewGuid();
        Add(command, "@token", token);
        Add(command, "@leaseSeconds", LeaseSeconds);
        var scope = "";
        if (notification is not null)
        {
            if (notification.JobId == Guid.Empty || notification.WorkspaceId == Guid.Empty ||
                notification.ExecutiveId == Guid.Empty || notification.SchemaVersion != 1)
                return null;
            scope = " AND [Id]=@job AND [WorkspaceId]=@workspace AND [ExecutiveId]=@executive";
            Add(command, "@job", notification.JobId);
            Add(command, "@workspace", notification.WorkspaceId);
            Add(command, "@executive", notification.ExecutiveId);
        }
        // A single atomic SQL statement chooses AND claims a row. DB time, a
        // random token and monotonic epoch fence restarts and competing workers.
        command.CommandText = $"""
            ;WITH candidate AS (
              SELECT TOP (1) * FROM [BackgroundJobs] WITH (UPDLOCK,READPAST,READCOMMITTEDLOCK)
              WHERE [PurgedAt] IS NULL AND [Attempts] < [MaxAttempts]
                AND [Kind] IN ({string.Join(",", names)})
                AND (([Status]=N'queued' AND ([NextAttemptAt] IS NULL OR [NextAttemptAt]<=SYSUTCDATETIME()))
                  OR ([Status]=N'failed' AND [Recoverable]=1 AND [NextAttemptAt]<=SYSUTCDATETIME())
                  OR ([Status]=N'processing' AND [DispatchedAt] IS NULL AND [LeaseExpiresAt]<=SYSUTCDATETIME()))
                {scope}
              ORDER BY [CreatedAt],[Id]
            )
            UPDATE candidate SET [Status]=N'processing', [Attempts]=[Attempts]+1,
              [LeaseToken]=@token, [LeaseEpoch]=[LeaseEpoch]+1,
              [LeaseExpiresAt]=DATEADD(second,@leaseSeconds,SYSUTCDATETIME()),
              [DispatchedAt]=NULL,[NextAttemptAt]=NULL,[ErrorCode]=NULL,[Recoverable]=0,[Version]=[Version]+1
            OUTPUT INSERTED.[Id],INSERTED.[WorkspaceId],INSERTED.[ExecutiveId],INSERTED.[ActorId],
              INSERTED.[ResourceId],INSERTED.[Kind],INSERTED.[LeaseEpoch],INSERTED.[CorrelationId];
            """;
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        return new(reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetGuid(3),
            reader.GetGuid(4), reader.GetString(5), token, reader.GetInt64(6), reader.GetString(7));
    }

    private Task<int> RecoverExpiredAsync(CancellationToken ct) => db.Database.ExecuteSqlRawAsync("""
        UPDATE [BackgroundJobs] SET
          [Status]=CASE WHEN [DispatchedAt] IS NOT NULL THEN N'needsReconciliation' ELSE N'failed' END,
          [ErrorCode]=CASE WHEN [DispatchedAt] IS NOT NULL THEN N'leaseExpiredAfterDispatch' ELSE N'attemptLimitReached' END,
          [Recoverable]=0,[LeaseToken]=NULL,[LeaseExpiresAt]=NULL,[NextAttemptAt]=NULL,
          [FinishedAt]=SYSUTCDATETIME(),[Version]=[Version]+1
        WHERE [Status]=N'processing' AND [LeaseExpiresAt]<=SYSUTCDATETIME()
          AND ([DispatchedAt] IS NOT NULL OR [Attempts]>=[MaxAttempts]);
        """, ct);

    public async Task<BackgroundJob?> LockLeaseAsync(JobLease lease, CancellationToken ct)
    {
        RequireTransaction();
        return await db.BackgroundJobs.FromSqlInterpolated($"""
            SELECT * FROM [BackgroundJobs] WITH (UPDLOCK,HOLDLOCK)
            WHERE [Id]={lease.JobId} AND [WorkspaceId]={lease.WorkspaceId} AND [ExecutiveId]={lease.ExecutiveId}
              AND [LeaseToken]={lease.Token} AND [LeaseEpoch]={lease.Epoch} AND [Status]=N'processing'
              AND [LeaseExpiresAt]>SYSUTCDATETIME() AND [PurgedAt] IS NULL
            """).SingleOrDefaultAsync(ct);
    }

    public async Task MarkDispatchedAsync(BackgroundJob job, JobLease lease, CancellationToken ct)
    {
        // Persist handler preparation first; the enclosing workspace transaction
        // rolls it back if the final conditional fencing update fails.
        await db.SaveChangesAsync(ct);
        var changed = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [BackgroundJobs] SET [DispatchedAt]=SYSUTCDATETIME(),[Version]=[Version]+1
            WHERE [Id]={lease.JobId} AND [LeaseToken]={lease.Token} AND [LeaseEpoch]={lease.Epoch}
              AND [Status]=N'processing' AND [LeaseExpiresAt]>SYSUTCDATETIME() AND [PurgedAt] IS NULL
            """, ct);
        if (changed != 1) throw new JobLeaseLostException();
        db.Entry(job).State = EntityState.Detached;
    }

    public async Task<bool> RenewAsync(JobLease lease, CancellationToken ct)
    {
        var changed = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [BackgroundJobs] SET [LeaseExpiresAt]=DATEADD(second,{LeaseSeconds},SYSUTCDATETIME())
            WHERE [Id]={lease.JobId} AND [LeaseToken]={lease.Token} AND [LeaseEpoch]={lease.Epoch}
              AND [Status]=N'processing' AND [LeaseExpiresAt]>SYSUTCDATETIME() AND [PurgedAt] IS NULL
            """, ct);
        return changed == 1;
    }

    public async Task CompleteAsync(BackgroundJob job, JobLease lease, Guid? resultVersionId, CancellationToken ct)
    {
        RequireTransaction();
        await db.SaveChangesAsync(ct);
        // This is the last fencing check, at the actual result commit, not a
        // comparison against a worker's potentially skewed wall clock.
        var changed = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [BackgroundJobs] SET [Status]=N'succeeded',[ResultVersionId]={resultVersionId},
              [LeaseToken]=NULL,[LeaseExpiresAt]=NULL,[Recoverable]=0,[NextAttemptAt]=NULL,
              [ErrorCode]=NULL,[FinishedAt]=SYSUTCDATETIME(),[InputPayload]=NULL,[Version]=[Version]+1
            WHERE [Id]={lease.JobId} AND [LeaseToken]={lease.Token} AND [LeaseEpoch]={lease.Epoch}
              AND [Status]=N'processing' AND [LeaseExpiresAt]>SYSUTCDATETIME() AND [PurgedAt] IS NULL
            """, ct);
        if (changed != 1) throw new JobLeaseLostException();
        db.Entry(job).State = EntityState.Detached;
    }

    public async Task<bool> FailAsync(
        JobLease lease, string code, bool recoverable, bool uncertain, bool invalidated, CancellationToken ct)
    {
        code = SafeCode(code);
        var status = invalidated ? "invalidated" : uncertain ? "needsReconciliation" : "failed";
        var canRetry = recoverable && !uncertain && !invalidated;
        var changed = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [BackgroundJobs] SET [Status]={status},[ErrorCode]={code},
              [Recoverable]={canRetry},
              [NextAttemptAt]=CASE WHEN {canRetry}=1 AND [Attempts]<[MaxAttempts]
                THEN DATEADD(second,30*[Attempts],SYSUTCDATETIME()) ELSE NULL END,
              [LeaseToken]=NULL,[LeaseExpiresAt]=NULL,[FinishedAt]=SYSUTCDATETIME(),[Version]=[Version]+1
            WHERE [Id]={lease.JobId} AND [LeaseToken]={lease.Token} AND [LeaseEpoch]={lease.Epoch}
              AND [Status]=N'processing' AND [LeaseExpiresAt]>SYSUTCDATETIME() AND [PurgedAt] IS NULL
            """, ct);
        if (changed == 1) CaptureTelemetry.Job(lease.Kind, status);
        return changed == 1;
    }

    public async Task<DateTimeOffset> DatabaseNowAsync(CancellationToken ct)
    {
        await using var command = await CommandAsync(ct);
        command.CommandText = "SELECT TODATETIMEOFFSET(SYSUTCDATETIME(),'+00:00');";
        return (DateTimeOffset)(await command.ExecuteScalarAsync(ct))!;
    }

    internal static string SafeCode(string code) =>
        code.Length is > 0 and <= 100 && code.All(char.IsAsciiLetterOrDigit) ? code : "jobExecutionFailed";

    private void RequireTransaction()
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("An authorized workspace transaction is required.");
    }

    private async Task<DbCommand> CommandAsync(CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open) await db.Database.OpenConnectionAsync(ct);
        var command = connection.CreateCommand();
        command.CommandTimeout = 30;
        if (db.Database.CurrentTransaction is { } tx) command.Transaction = tx.GetDbTransaction();
        return command;
    }

    private static void Add(DbCommand command, string name, object value)
    {
        var p = command.CreateParameter();
        p.ParameterName = name; p.Value = value;
        command.Parameters.Add(p);
    }
}

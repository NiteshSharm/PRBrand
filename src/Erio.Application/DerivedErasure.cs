using System.Text.Json;
using Erio.Application.Generation;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

public sealed partial class EditorialService
{
    private async Task EraseDerivedPayloadsUnderGuardAsync(
        EditorialActor actor, Guid w, Guid e, Guid[] sources, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Derived erasure requires the authorized workspace guard.");
        var drafts = await db.DraftEvidence.Where(dependency =>
                dependency.WorkspaceId == w && dependency.ExecutiveId == e && sources.Contains(dependency.SourceId))
            .Select(dependency => dependency.DraftId).Distinct().ToArrayAsync(ct);
        // The narrow bulk purge intentionally bypasses ordinary snapshot
        // immutability, only after authoritative deletion and invalidation.
        await db.DraftVersions.Where(version => version.WorkspaceId == w && drafts.Contains(version.DraftId))
            .ExecuteUpdateAsync(setters => setters.SetProperty(version => version.Text, "")
                .SetProperty(version => version.ClaimsJson, "[]")
                .SetProperty(version => version.EvidenceJson, "[]")
                .SetProperty(version => version.RevisionInstruction, ""), ct);
        var affected = await db.Drafts.Where(draft => draft.WorkspaceId == w &&
            draft.ExecutiveId == e && drafts.Contains(draft.Id)).ToArrayAsync(ct);
        foreach (var draft in affected)
        {
            draft.Title = "Deleted source dependency";
            draft.Audience = ""; draft.Tone = ""; draft.Angle = "";
            draft.CurrentApprovalId = null;
            draft.State = Erio.Contracts.DraftState.Invalidated;
            draft.Version++;
            draft.UpdatedAt = time.GetUtcNow();
        }
        var jobs = await db.BackgroundJobs.Where(job => job.WorkspaceId == w && job.ExecutiveId == e &&
            job.Kind == GenerationJobHandler.JobKind && job.InputPayload != null && job.PurgedAt == null).ToArrayAsync(ct);
        foreach (var job in jobs)
        {
            GenerationPayload? payload;
            try { payload = JsonSerializer.Deserialize<GenerationPayload>(job.InputPayload!, GenerationService.Json); }
            catch (JsonException)
            {
                throw EditorialException.Conflict("erasureNeedsRepair",
                    "A stored generation dependency is corrupt. Repair or tombstone that job before retrying deletion.");
            }
            if (payload?.Dependencies is null)
                throw EditorialException.Conflict("erasureNeedsRepair", "A stored generation dependency is missing. Operator repair is required.");
            if (!sources.Any(payload.Dependencies.ContainsKey)) continue;
            job.InputPayload = null; job.Status = "cancelled"; job.PurgedAt = time.GetUtcNow();
            job.LeaseToken = null; job.LeaseExpiresAt = null; job.NextAttemptAt = null;
            job.NotificationPending = false; job.Recoverable = false; job.ErrorCode = "evidenceDeleted"; job.Version++;
            Audit(actor, w, e, "generation.erased.deletedEvidence", "job", job.Id);
        }
        Audit(actor, w, e, "knowledge.derivedPayloads.erased", "executive", e);
    }
}

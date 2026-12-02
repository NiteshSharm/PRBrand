using System.Text.Json;
using Erio.Application.Intelligence;
using Erio.Application.Jobs;
using Erio.Application.Persistence;
using Erio.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application.Operations;

public sealed class OperationsService(
    EditorialDbContext db, WorkspaceGate gate, JobHandlerRegistry handlers, IntelligenceRuntime runtime, TimeProvider time)
{
    private static readonly (string Key, string Label, string Unit)[] Definitions =
    [
        ("effort", "Active editorial effort", "minutes per draft"),
        ("participation", "Weekly executive participation", "captures per week"),
        ("acceptance", "Draft acceptance", "percent"),
        ("evidenceCoverage", "Evidence coverage", "percent"),
        ("renewal", "Pilot renewal", "percent")
    ];

    public Task<EditorialQueueDto> QueueAsync(EditorialActor actor, Guid w, Guid e, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Review, async scope =>
        {
            var now = time.GetUtcNow();
            var opportunities = IntelligenceData.EligibleOpportunities(db, w, e)
                .Where(x => x.Status != "dismissed" && (x.Status != "deferred" || x.DeferredUntil <= now));
            var drafts = VisibleDrafts(w, e, scope);
            var review = drafts.Where(x => x.State == DraftState.InReview);
            var approved = drafts.Where(x => x.State == DraftState.Approved && x.CurrentApprovalId != null);
            var kinds = handlers.Kinds.Where(kind => JobHandlerRegistry.CanRead(scope, handlers.Find(kind)!.Capability)).ToArray();
            var failures = db.BackgroundJobs.Where(x => x.WorkspaceId == w && x.ExecutiveId == e &&
                x.PurgedAt == null && kinds.Contains(x.Kind) && (x.Status == "failed" || x.Status == "needsReconciliation"));
            var items = new List<QueueItemDto>();
            items.AddRange(await opportunities.OrderByDescending(x => x.UpdatedAt).ThenBy(x => x.Id).Take(100)
                .Select(x => new QueueItemDto(x.Id, "opportunity", x.Title, x.Status, x.UpdatedAt)).ToArrayAsync(ct));
            items.AddRange(await review.Concat(approved).OrderByDescending(x => x.UpdatedAt).ThenBy(x => x.Id).Take(100)
                .Select(x => new QueueItemDto(x.Id, "draft", x.Title,
                    x.State == DraftState.Approved ? "approved" : "inReview", x.UpdatedAt)).ToArrayAsync(ct));
            items.AddRange(await failures.OrderByDescending(x => x.FinishedAt ?? x.CreatedAt).ThenBy(x => x.Id).Take(100)
                .Select(x => new QueueItemDto(x.Id, "job", x.Kind, x.Status, x.FinishedAt ?? x.DispatchedAt ?? x.CreatedAt)).ToArrayAsync(ct));
            return new EditorialQueueDto(await opportunities.CountAsync(ct), await review.CountAsync(ct),
                await approved.CountAsync(ct), await failures.CountAsync(ct),
                items.OrderByDescending(x => x.UpdatedAt).ThenBy(x => x.Id).Take(100).ToArray());
        }, ct);

    public Task<MetricsDto> MetricsAsync(EditorialActor actor, Guid w, Guid e, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Review, async scope =>
        {
            var drafts = await VisibleDrafts(w, e, scope).ToArrayAsync(ct);
            var ids = drafts.Select(x => x.Id).ToArray();
            var versions = await db.DraftVersions.Where(x => x.WorkspaceId == w && ids.Contains(x.DraftId)).ToArrayAsync(ct);
            var approvals = await db.Approvals.Where(x => x.WorkspaceId == w && ids.Contains(x.DraftId)).ToArrayAsync(ct);
            var effort = await db.ActiveTimes.Where(x => x.WorkspaceId == w && x.ExecutiveId == e && ids.Contains(x.DraftId))
                .GroupBy(x => x.DraftId).Select(g => (decimal)g.Sum(x => (long)x.Minutes)).ToArrayAsync(ct);
            var elapsed = await ElapsedHoursAsync(w, e, approvals, ct);
            var (covered, claims) = await CoverageAsync(w, e, drafts, versions, ct);
            // Count acquisition events, not subsequent extraction/acceptance as
            // another capture. Only metadata counts leave this authorized scope.
            var captures = await db.AuditEvents.CountAsync(x => x.WorkspaceId == w && x.ExecutiveId == e &&
                (x.Action == "insight.created.private" || x.Action == "interview.consent.created.private" ||
                    x.Action == "recording.uploaded.private"), ct);
            var approvedDrafts = approvals.Select(x => x.DraftId).Distinct().Count();
            return new MetricsDto(captures, drafts.Length, approvedDrafts,
                drafts.Count(x => x.State == DraftState.ChangesRequested),
                await db.ExportReceipts.CountAsync(x => x.WorkspaceId == w && x.ExecutiveId == e && ids.Contains(x.DraftId), ct),
                0, // No handoff ledger is implemented by this module.
                Median(effort), Median(elapsed),
                drafts.Length == 0 ? null : decimal.Round((decimal)versions.Length / drafts.Length, 2),
                drafts.Length == 0 ? null : decimal.Round(100m * approvedDrafts / drafts.Length, 2),
                claims == 0 ? null : decimal.Round(100m * covered / claims, 2), runtime.Synthetic);
        }, ct);

    public Task<bool> ActiveTimeAsync(EditorialActor actor, Guid w, Guid e, ActiveTimeRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Review, async scope =>
        {
            Validation.Id(r.DraftId, "draftId");
            if (r.Minutes is < 1 or > 1440) throw EditorialException.Invalid("Minutes must be between 1 and 1440.");
            if (!await VisibleDrafts(w, e, scope).AnyAsync(x => x.Id == r.DraftId, ct))
                throw EditorialException.Missing();
            var entry = new ActiveTime
            {
                Id = Guid.NewGuid(),
                WorkspaceId = w,
                ExecutiveId = e,
                DraftId = r.DraftId,
                ActorId = actor.AccountId,
                Minutes = r.Minutes,
                CreatedAt = time.GetUtcNow()
            };
            db.ActiveTimes.Add(entry);
            IntelligenceData.Audit(db, actor, w, e, "operations.activeTime.recorded", "activeTime", entry.Id);
            return true;
        }, ct);

    public Task<PilotMetricDto[]> ScorecardAsync(EditorialActor actor, Guid w, Guid e, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Review, async _ =>
        {
            var rows = await db.PilotMetrics.Where(x => x.WorkspaceId == w && x.ExecutiveId == e).ToArrayAsync(ct);
            return Definitions.Select(d => Dto(d.Key, rows.SingleOrDefault(x => x.Key == d.Key))).ToArray();
        }, ct);

    public Task<PilotMetricDto> UpdateScorecardAsync(
        EditorialActor actor, Guid w, Guid e, string key, UpdatePilotMetricRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Review, async _ =>
        {
            if (!Definitions.Any(d => string.Equals(d.Key, key, StringComparison.Ordinal))) throw EditorialException.Missing();
            var row = await db.PilotMetrics.SingleOrDefaultAsync(x => x.WorkspaceId == w && x.ExecutiveId == e && x.Key == key, ct);
            Validation.Version(r.ExpectedVersion, row?.Version ?? 1);
            Validation.Text(r.Note, "note", 2000, false);
            ValidateValue(key, r.Target); ValidateValue(key, r.Observed);
            if (row is null)
            {
                row = new PilotMetric { WorkspaceId = w, ExecutiveId = e, Key = key };
                db.PilotMetrics.Add(row);
            }
            row.Target = r.Target; row.Observed = r.Observed; row.Note = r.Note;
            row.ActorId = actor.AccountId; row.UpdatedAt = time.GetUtcNow(); row.Version++;
            IntelligenceData.Audit(db, actor, w, e, "operations.scorecard.updated", "executive", e);
            return Dto(key, row);
        }, ct);

    private IQueryable<Draft> VisibleDrafts(Guid w, Guid e, AuthorizedScope scope) =>
        db.Drafts.Where(x => x.WorkspaceId == w && x.ExecutiveId == e &&
            (x.Format != ContentFormat.InternalMemo || scope.Private));

    private async Task<decimal[]> ElapsedHoursAsync(Guid w, Guid e, Approval[] approvals, CancellationToken ct)
    {
        if (approvals.Length == 0) return [];
        var first = approvals.GroupBy(x => x.DraftId).Select(g => g.OrderBy(a => a.ApprovedAt).First()).ToArray();
        var versionIds = first.Select(x => x.VersionId).ToArray();
        var lineage = await db.DraftEvidence.Where(x => x.WorkspaceId == w && x.ExecutiveId == e &&
            versionIds.Contains(x.VersionId) && x.Kind == "excerpt").ToArrayAsync(ct);
        var excerptIds = lineage.Select(x => x.SourceId).Distinct().ToArray();
        var excerpts = await db.Excerpts.Where(x => x.WorkspaceId == w && x.ExecutiveId == e && excerptIds.Contains(x.Id))
            .Select(x => new { x.Id, x.InsightId }).ToArrayAsync(ct);
        var insightIds = excerpts.Select(x => x.InsightId).Distinct().ToArray();
        var captures = await db.Insights.Where(x => x.WorkspaceId == w && x.ExecutiveId == e && insightIds.Contains(x.Id))
            .Select(x => new { x.Id, x.CreatedAt }).ToDictionaryAsync(x => x.Id, x => x.CreatedAt, ct);
        // The accepted/manual insight's CreatedAt is the capture event for this
        // metric. Neither historical SourceDate nor draft/interview start is a
        // substitute. Signal-only approvals have no capture timestamp.
        var elapsed = new List<decimal>();
        foreach (var approval in first)
        {
            var sources = lineage.Where(x => x.VersionId == approval.VersionId).Select(x => x.SourceId).ToHashSet();
            var times = excerpts.Where(x => sources.Contains(x.Id) && captures.ContainsKey(x.InsightId))
                .Select(x => captures[x.InsightId]).ToArray();
            if (times.Length > 0 && approval.ApprovedAt >= times.Min())
                elapsed.Add((decimal)(approval.ApprovedAt - times.Min()).TotalHours);
        }
        return elapsed.ToArray();
    }

    private async Task<(int Covered, int Total)> CoverageAsync(
        Guid w, Guid e, Draft[] drafts, DraftVersion[] versions, CancellationToken ct)
    {
        var current = drafts.Select(x => x.CurrentVersionId).ToArray();
        var lineage = await db.DraftEvidence.Where(x => x.WorkspaceId == w && x.ExecutiveId == e && current.Contains(x.VersionId)).ToArrayAsync(ct);
        var excerpts = await IntelligenceData.EligibleExcerpts(db, w, e).ToArrayAsync(ct);
        var signals = await db.Signals.Where(x => x.WorkspaceId == w && x.ExecutiveId == e).ToArrayAsync(ct);
        var covered = 0;
        var total = 0;
        foreach (var draft in drafts)
        {
            var version = versions.Single(x => x.Id == draft.CurrentVersionId && x.DraftId == draft.Id);
            var claims = JsonSerializer.Deserialize<ClaimDto[]>(version.ClaimsJson, SourceService.Json)
                ?? throw new InvalidOperationException("Invalid stored claim snapshot.");
            var evidence = JsonSerializer.Deserialize<EvidenceDto[]>(version.EvidenceJson, SourceService.Json)
                ?? throw new InvalidOperationException("Invalid stored evidence snapshot.");
            var eligible = lineage.Where(x => x.VersionId == version.Id && (x.Kind switch
            {
                "excerpt" => excerpts.Any(ex => ex.Id == x.SourceId && ex.Version == x.SourceVersion && ex.Revision == x.Revision &&
                    evidence.Any(ev => ev.Id == ex.Id && ev.Text == ex.Text && ev.Revision == ex.Revision)),
                "signal" => signals.Any(s => s.Id == x.SourceId && s.Version == x.SourceVersion && s.Version == x.Revision &&
                    evidence.Any(ev => ev.Id == s.Id && ev.Text == s.SupportingPassage && ev.Revision == s.Version)),
                _ => false
            })).Select(x => x.SourceId).ToHashSet();
            foreach (var claim in claims.Where(x => x.Required))
            {
                total++;
                if (draft.State != DraftState.Invalidated && claim.Check == EvidenceCheck.Supported &&
                    claim.EvidenceIds.Count > 0 && claim.EvidenceIds.All(eligible.Contains) &&
                    !string.IsNullOrWhiteSpace(claim.Rationale)) covered++;
            }
        }
        return (covered, total);
    }

    private PilotMetricDto Dto(string key, PilotMetric? row)
    {
        var definition = Definitions.Single(d => d.Key == key);
        return new(key, definition.Label, definition.Unit, row?.Target, row?.Observed,
            row?.Observed is null ? "notObserved" : runtime.Synthetic ? "manualSyntheticLocal" : "manual",
            row?.Note ?? "", row?.Version ?? 1);
    }

    private static void ValidateValue(string key, decimal? value)
    {
        if (value is null) return;
        var maximum = key is "acceptance" or "evidenceCoverage" or "renewal" ? 100m : 1_000_000_000m;
        if (value < 0 || value > maximum || decimal.Round(value.Value, 2) != value)
            throw EditorialException.Invalid("Metric values must be nonnegative with at most two decimal places; percentages cannot exceed 100.");
    }

    private static decimal? Median(decimal[] values)
    {
        if (values.Length == 0) return null;
        Array.Sort(values);
        var middle = values.Length / 2;
        return decimal.Round(values.Length % 2 == 0 ? (values[middle - 1] + values[middle]) / 2 : values[middle], 2);
    }
}

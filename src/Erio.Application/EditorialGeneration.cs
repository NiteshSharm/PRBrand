using Erio.Application.Generation;
using Erio.Application.Persistence;
using Erio.Contracts;
using Erio.Ports;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

public sealed partial class EditorialService
{
    internal async Task<PreparedGeneration> PrepareGenerationUnderGuardAsync(
        EditorialActor actor, Guid w, Guid e, GenerationPayload payload, bool requireVersions, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Generation preparation requires the authorized workspace guard.");
        var request = payload.Request;
        Validation.Text(request.Title, "title", 300);
        Validation.Text(request.Audience, "audience", 1000, false);
        Validation.Text(request.Tone, "tone", 300, false);
        Validation.Text(request.Angle, "angle", 2000, false);
        if (!Enum.IsDefined(request.Format)) throw EditorialException.Invalid("Unsupported output format.");
        ValidateIds(request.ExcerptIds, "excerptIds");
        ValidateIds(request.SignalIds, "signalIds");
        ValidateIds(payload.InsightIds, "insightIds");
        var internalMemo = request.Format == ContentFormat.InternalMemo;
        if (!internalMemo && payload.InsightIds.Length != 0)
            throw EditorialException.Denied();
        if (internalMemo && !await db.ExecutiveGrants.AnyAsync(g =>
            g.WorkspaceId == w && g.ExecutiveId == e && g.AccountId == actor.AccountId &&
            (g.Executive || g.InternalReference), ct))
            throw EditorialException.Denied();
        var excerpts = await EligibleExcerpts(w, e).Where(x => request.ExcerptIds.Contains(x.Id)).ToArrayAsync(ct);
        var signals = await db.Signals.Where(x => x.WorkspaceId == w && x.ExecutiveId == e &&
            request.SignalIds.Contains(x.Id)).ToArrayAsync(ct);
        var insights = internalMemo ? await db.Insights.Where(x => x.WorkspaceId == w &&
            x.ExecutiveId == e && payload.InsightIds.Contains(x.Id) && x.Status == "private").ToArrayAsync(ct) : [];
        if (excerpts.Length != request.ExcerptIds.Count || signals.Length != request.SignalIds.Count ||
            insights.Length != payload.InsightIds.Length)
            throw EditorialException.Conflict("ineligibleEvidence", "Selected material is not currently eligible in this executive scope.");
        var evidence = excerpts.Select(x => new EvidenceDto(x.Id, "excerpt", x.Revision, x.Text,
                x.Speaker + " · " + x.Source, null, x.SourceDate, true))
            .Concat(signals.Select(x => new EvidenceDto(x.Id, "signal", x.Version, x.SupportingPassage,
                x.Publisher, x.SourceUrl, x.PublishedAt, true)))
            .Concat(insights.Select(x => new EvidenceDto(x.Id, "insight", x.Version, InternalSnippet(x.Text),
                x.Speaker + " · " + x.Source, null, x.SourceDate, true))).ToArray();
        if (evidence.Length is < 1 or > 16 || evidence.Sum(x => x.Text.Length) > 40000)
            throw EditorialException.Invalid("Select 1–16 eligible evidence items totaling at most 40000 characters.");
        var versions = excerpts.ToDictionary(x => x.Id, x => x.Version);
        foreach (var signal in signals) versions[signal.Id] = signal.Version;
        foreach (var insight in insights) versions[insight.Id] = insight.Version;
        if (requireVersions && (payload.Dependencies.Count != versions.Count ||
            versions.Any(x => !payload.Dependencies.TryGetValue(x.Key, out var saved) || saved != x.Value)))
            throw EditorialException.Conflict("evidenceChanged", "Evidence changed while generation was queued or processing.");
        IReadOnlyList<GeneratedSegment> baseSegments = [];
        var baseText = "";
        if (payload.BaseVersionId is { } versionId)
        {
            var draft = await FindDraftAsync(actor, w, e, payload.DraftId, ct);
            if (draft.Version != payload.BaseRevision || draft.CurrentVersionId != versionId)
                throw EditorialException.Stale();
            var snapshot = await CurrentSnapshotAsync(draft, ct);
            await RequireEvidenceAsync(draft, snapshot, ct);
            baseText = snapshot.Text;
            baseSegments = ReadClaims(snapshot).Select(c => new GeneratedSegment(c.Text, c.Kind, c.EvidenceIds)).ToArray();
        }
        else if (await db.Drafts.AnyAsync(x => x.Id == payload.DraftId, ct))
            throw EditorialException.Conflict("generationAlreadyCommitted", "This generation resource already has a committed result.");
        return new(payload with { Dependencies = versions }, evidence, versions, baseSegments, baseText);
    }

    internal async Task<GenerationPayload> PrepareRevisionUnderGuardAsync(
        EditorialActor actor, Guid w, Guid e, Guid id, ReviseDraftRequest request, CancellationToken ct)
    {
        var draft = await FindDraftAsync(actor, w, e, id, ct);
        CheckVersion(draft, request.ExpectedVersion, request.VersionId);
        var snapshot = await CurrentSnapshotAsync(draft, ct);
        await RequireEvidenceAsync(draft, snapshot, ct);
        await RequireNoPendingGenerationAsync(draft, ct);
        var evidence = ReadEvidence(snapshot);
        var lineage = await LineageAsync(snapshot, ct);
        var shape = new CreateDraftRequest(draft.Title, draft.Format, draft.Audience, draft.Tone, draft.Angle,
            evidence.Where(x => x.Kind == "excerpt").Select(x => x.Id).ToArray(),
            evidence.Where(x => x.Kind == "signal").Select(x => x.Id).ToArray());
        InvalidateSignoff(actor, draft);
        draft.State = DraftState.Draft; draft.Version++; draft.UpdatedAt = time.GetUtcNow();
        Audit(actor, w, e, "draft.revisionRequested.approvalInvalidated", "draft", id);
        return new(id, shape, evidence.Where(x => x.Kind == "insight").Select(x => x.Id).ToArray(),
            lineage.ToDictionary(x => x.SourceId, x => x.SourceVersion), draft.Version,
            draft.CurrentVersionId, request.Instruction);
    }

    internal async Task<Guid> CommitGenerationUnderGuardAsync(
        EditorialActor actor, Guid w, Guid e, PreparedGeneration prepared, GeneratedDraft generated, CancellationToken ct)
    {
        var current = await PrepareGenerationUnderGuardAsync(actor, w, e, prepared.Payload, true, ct);
        var text = generated.Text;
        ValidateFormatText(current.Payload.Request.Format, text);
        Validation.Text(generated.Provider, "provider", 80);
        Validation.Text(generated.PromptVersion, "promptVersion", 80);
        if (generated.Segments.Count is < 1 or > 30 || generated.InputTokens < 0 || generated.OutputTokens < 0)
            throw new ProviderOutputException("invalidGenerationOutput");
        var claims = new List<ClaimDto>();
        var position = 0;
        foreach (var segment in generated.Segments)
        {
            if (string.IsNullOrWhiteSpace(segment.Text) || !Validation.ValidUtf16(segment.Text) ||
                !Enum.IsDefined(segment.Kind) || segment.EvidenceIds.Count == 0 ||
                segment.EvidenceIds.Distinct().Count() != segment.EvidenceIds.Count ||
                segment.EvidenceIds.Any(id => !current.Evidence.Any(ev => ev.Id == id)))
                throw new ProviderOutputException("invalidGenerationEvidence");
            claims.Add(new(Guid.NewGuid(), segment.Text, position, segment.Text.Length, segment.Kind,
                segment.EvidenceIds.ToArray(), EvidenceCheck.Unreviewed, "", true));
            position += segment.Text.Length + 2;
        }
        Draft draft;
        if (current.Payload.BaseVersionId is not null)
        {
            draft = await FindDraftAsync(actor, w, e, current.Payload.DraftId, ct);
            draft.Version++;
        }
        else
        {
            var request = current.Payload.Request;
            draft = new Draft
            {
                Id = current.Payload.DraftId,
                WorkspaceId = w,
                ExecutiveId = e,
                Title = request.Title,
                Format = request.Format,
                Audience = request.Audience,
                Tone = request.Tone,
                Angle = request.Angle,
                CreatedAt = time.GetUtcNow()
            };
            db.Drafts.Add(draft);
        }
        draft.State = DraftState.Draft; draft.CurrentApprovalId = null; draft.UpdatedAt = time.GetUtcNow();
        AppendSnapshot(draft, text, claims, current.Evidence, current.Versions, current.Payload.Instruction,
            generated.Provider, generated.PromptVersion);
        Audit(actor, w, e, "draft.generated.reviewRequired", "draft", draft.Id);
        return draft.CurrentVersionId;
    }

    private async Task RequireNoPendingGenerationAsync(Draft draft, CancellationToken ct)
    {
        if (await db.BackgroundJobs.AnyAsync(job => job.WorkspaceId == draft.WorkspaceId && job.ExecutiveId == draft.ExecutiveId &&
            job.ResourceId == draft.Id && job.Kind == GenerationJobHandler.JobKind &&
            job.PurgedAt == null && (job.Status == "queued" || job.Status == "processing" ||
                (job.Status == "failed" && job.Recoverable && job.NextAttemptAt != null)), ct))
            throw EditorialException.Conflict("generationPending", "Wait for the current generation or revision job before sign-off or handoff.");
    }

    private static void ValidateFormatText(ContentFormat format, string text)
    {
        var limit = format switch { ContentFormat.X => 280, ContentFormat.LinkedIn => 3000, _ => 20000 };
        Validation.Text(text, "draft text", limit);
    }

    private static string InternalSnippet(string text)
    {
        var length = Math.Min(text.Length, 8000);
        if (length < text.Length && char.IsHighSurrogate(text[length - 1])) length--;
        return text[..length];
    }
}

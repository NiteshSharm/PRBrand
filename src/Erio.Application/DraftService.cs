using System.Text.Json;
using Erio.Application.Persistence;
using Erio.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

public sealed partial class EditorialService
{
    private static readonly JsonSerializerOptions SnapshotJson = new(JsonSerializerDefaults.Web);

    public Task<DraftDto[]> DraftsAsync(EditorialActor actor, Guid w, Guid e, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Review, async scope =>
        {
            var drafts = await db.Drafts.Where(x => x.WorkspaceId == w && x.ExecutiveId == e &&
                    (x.Format != ContentFormat.InternalMemo || scope.Private))
                .OrderByDescending(x => x.UpdatedAt).ThenBy(x => x.Id).Take(100).ToArrayAsync(ct);
            var result = new List<DraftDto>();
            foreach (var draft in drafts) result.Add(await ToDraftDtoAsync(draft, ct));
            return result.ToArray();
        }, ct);

    public Task<DraftDto> DraftAsync(EditorialActor actor, Guid w, Guid e, Guid id, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Review,
            async _ => await ToDraftDtoAsync(await FindDraftAsync(actor, w, e, id, ct), ct), ct);

    public Task<DraftDto> CreateDraftAsync(EditorialActor actor, Guid w, Guid e, CreateDraftRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Draft, async scope =>
        {
            Validation.Text(r.Title, "title", 300); Validation.Text(r.Audience, "audience", 1000, false);
            Validation.Text(r.Tone, "tone", 300, false); Validation.Text(r.Angle, "angle", 2000, false);
            if (!Enum.IsDefined(r.Format)) throw EditorialException.Invalid("Unsupported content format.");
            if (r.Format == ContentFormat.InternalMemo && !scope.Private) throw EditorialException.Denied();
            ValidateIds(r.ExcerptIds, "excerptIds"); ValidateIds(r.SignalIds, "signalIds");
            if (r.ExcerptIds.Count + r.SignalIds.Count == 0) throw EditorialException.Invalid("Select at least one cleared excerpt or signal passage.");
            var excerpts = await EligibleExcerpts(w, e).Where(x => r.ExcerptIds.Contains(x.Id)).ToArrayAsync(ct);
            var signals = await db.Signals.Where(x => x.WorkspaceId == w && x.ExecutiveId == e && r.SignalIds.Contains(x.Id)).ToArrayAsync(ct);
            if (excerpts.Length != r.ExcerptIds.Count || signals.Length != r.SignalIds.Count)
                throw EditorialException.Conflict("ineligibleEvidence", "Every selected evidence item must be current, eligible, and in this executive scope.");
            var evidence = r.ExcerptIds.Select(id => excerpts.Single(x => x.Id == id))
                .Select(x => new EvidenceDto(x.Id, "excerpt", x.Revision, x.Text, $"{x.Speaker} · {x.Source}", null, x.SourceDate, true))
                .Concat(r.SignalIds.Select(id => signals.Single(x => x.Id == id))
                    .Select(x => new EvidenceDto(x.Id, "signal", x.Version, x.SupportingPassage, x.Publisher, x.SourceUrl, x.PublishedAt, true)))
                .ToArray();
            if (evidence.Sum(x => x.Text.Length) > 40000) throw EditorialException.Invalid("Selected evidence exceeds 40000 characters.");
            var generated = generator.Generate(new(evidence));
            ValidateGenerated(generated, evidence);
            ValidateFormatText(r.Format, generated.Text);
            var now = DateTimeOffset.UtcNow;
            var draft = new Draft
            {
                Id = Guid.NewGuid(),
                WorkspaceId = w,
                ExecutiveId = e,
                Title = r.Title,
                Format = r.Format,
                Audience = r.Audience,
                Tone = r.Tone,
                Angle = r.Angle,
                State = DraftState.Draft,
                CreatedAt = now,
                UpdatedAt = now
            };
            db.Drafts.Add(draft);
            var versions = excerpts.ToDictionary(x => x.Id, x => x.Version);
            foreach (var signal in signals) versions[signal.Id] = signal.Version;
            AppendSnapshot(draft, generated.Text, generated.Claims, evidence, versions, "", generated.Provider, generated.PromptVersion);
            Audit(actor, w, e, "draft.created", "draft", draft.Id);
            return await ToDraftDtoAsync(draft, ct);
        }, ct);

    public Task<DraftDto> EditDraftAsync(EditorialActor actor, Guid w, Guid e, Guid id, EditDraftRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Draft, async _ =>
        {
            var draft = await FindDraftAsync(actor, w, e, id, ct);
            CheckVersion(draft, r.ExpectedVersion, r.VersionId);
            var current = await CurrentSnapshotAsync(draft, ct);
            await RequireEvidenceAsync(draft, current, ct);
            Validation.Text(r.Text, "text", 50000); Validation.Text(r.RevisionInstruction, "revisionInstruction", 1000, false);
            ValidateFormatText(draft.Format, r.Text);
            var evidence = ReadEvidence(current);
            // Typed edits cannot relabel external facts as opinions or retain old checks.
            var claims = ClaimsForEditedText(r.Text, evidence);
            await CopySnapshotAsync(draft, current, r.Text, claims, r.RevisionInstruction, ct);
            InvalidateSignoff(actor, draft);
            draft.State = DraftState.Draft; draft.Version++; draft.UpdatedAt = DateTimeOffset.UtcNow;
            Audit(actor, w, e, "draft.edited", "draft", id);
            return await ToDraftDtoAsync(draft, ct);
        }, ct);

    public Task<DraftVersionSummaryDto[]> VersionsAsync(EditorialActor actor, Guid w, Guid e, Guid id, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Review, async _ =>
        {
            var draft = await FindDraftAsync(actor, w, e, id, ct);
            var available = await IsEligibleAsync(draft, await CurrentSnapshotAsync(draft, ct), ct);
            var versions = await db.DraftVersions.Where(x => x.WorkspaceId == w && x.DraftId == id)
                .OrderByDescending(x => x.Number).Take(100).ToArrayAsync(ct);
            return versions.Select(x => new DraftVersionSummaryDto(x.Id, x.Number, x.ContentHash, x.CreatedAt,
                available ? x.RevisionInstruction : "", x.Id == draft.CurrentVersionId)).ToArray();
        }, ct);

    public Task<DraftDto> ResolveClaimAsync(EditorialActor actor, Guid w, Guid e, Guid id, ResolveClaimRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Review, async _ =>
        {
            var draft = await FindDraftAsync(actor, w, e, id, ct);
            CheckVersion(draft, r.ExpectedVersion, r.VersionId);
            var current = await CurrentSnapshotAsync(draft, ct);
            await RequireEvidenceAsync(draft, current, ct);
            if (!Enum.IsDefined(r.Check)) throw EditorialException.Invalid("Unsupported evidence check.");
            Validation.Text(r.Rationale, "rationale", 2000);
            if (r.Rationale.Trim().Length < 8) throw EditorialException.Invalid("Record a meaningful review rationale of at least eight characters.");
            ValidateIds(r.EvidenceIds, "evidenceIds", 16);
            var claims = ReadClaims(current);
            var index = Array.FindIndex(claims, c => c.Id == r.ClaimId);
            if (index < 0) throw EditorialException.Missing();
            var evidence = ReadEvidence(current);
            if (r.EvidenceIds.Any(x => !evidence.Any(evidenceItem => evidenceItem.Id == x)))
                throw EditorialException.Invalid("Support must reference evidence selected for this exact draft, not arbitrary resource IDs.");
            var supports = new List<ClaimSupportDto>();
            if (r.Supports is { Count: > 16 }) throw EditorialException.Invalid("At most sixteen support passages are allowed.");
            if (r.Check == EvidenceCheck.Supported && r.Supports is { Count: > 0 })
            {
                foreach (var support in r.Supports)
                {
                    if (support is null || support.SupportingPassage is null)
                        throw EditorialException.Invalid("Supporting passages cannot be null.");
                    var source = evidence.SingleOrDefault(x => x.Id == support.EvidenceId);
                    if (source is null || !r.EvidenceIds.Contains(support.EvidenceId) ||
                        support.EvidenceRevision != source.Revision || support.Start < 0 ||
                        support.Length < 1 || support.Start > source.Text.Length - support.Length ||
                        source.Text.Substring(support.Start, support.Length) != support.SupportingPassage ||
                        !Validation.ValidUtf16(support.SupportingPassage))
                        throw EditorialException.Conflict("invalidSupportPassage", "Supporting passages must match exact selected evidence revisions and UTF-16 ranges.");
                    supports.Add(support);
                }
                if (r.EvidenceIds.Count == 0 || r.EvidenceIds.Any(id => !supports.Any(s => s.EvidenceId == id)))
                    throw EditorialException.Conflict("unsupportedClaim", "Each selected source needs an exact supporting passage and a meaningful review rationale.");
            }
            else if (r.Check == EvidenceCheck.Supported)
            {
                if (r.EvidenceIds.Count == 0 || !r.EvidenceIds.All(eid =>
                        Validation.Normalize(evidence.Single(x => x.Id == eid).Text).Contains(Validation.Normalize(claims[index].Text), StringComparison.Ordinal)))
                    throw EditorialException.Conflict("unsupportedClaim", "This deterministic slice can verify support only for claims contained in the selected supporting passages.");
                foreach (var eid in r.EvidenceIds)
                {
                    var source = evidence.Single(x => x.Id == eid);
                    supports.Add(new(source.Id, source.Revision, 0, source.Text.Length, source.Text));
                }
            }
            claims[index] = claims[index] with
            {
                Check = r.Check,
                EvidenceIds = r.EvidenceIds.ToArray(),
                Rationale = r.Rationale,
                Supports = supports,
                ReviewedBy = actor.AccountId,
                ReviewedAt = time.GetUtcNow()
            };
            await CopySnapshotAsync(draft, current, current.Text, claims, "", ct);
            InvalidateSignoff(actor, draft);
            if (draft.State == DraftState.Approved) draft.State = DraftState.Draft;
            draft.Version++; draft.UpdatedAt = DateTimeOffset.UtcNow;
            Audit(actor, w, e, "claim.checked." + r.Check.ToString().ToLowerInvariant(), "claim", r.ClaimId);
            return await ToDraftDtoAsync(draft, ct);
        }, ct);

    private async Task<Draft> FindDraftAsync(EditorialActor actor, Guid w, Guid e, Guid id, CancellationToken ct) =>
        await db.Drafts.SingleOrDefaultAsync(x => x.WorkspaceId == w && x.ExecutiveId == e && x.Id == id &&
            (x.Format != ContentFormat.InternalMemo || db.ExecutiveGrants.Any(g =>
                g.WorkspaceId == w && g.ExecutiveId == e && g.AccountId == actor.AccountId &&
                (g.Executive || g.InternalReference))), ct) ?? throw EditorialException.Missing();

    private static void CheckVersion(Draft draft, int expected, Guid versionId)
    {
        Validation.Version(expected, draft.Version);
        Validation.Id(versionId, "versionId");
        if (draft.CurrentVersionId != versionId) throw EditorialException.Stale();
    }

    private async Task<DraftVersion> CurrentSnapshotAsync(Draft draft, CancellationToken ct) =>
        db.DraftVersions.Local.SingleOrDefault(x => x.Id == draft.CurrentVersionId && x.WorkspaceId == draft.WorkspaceId && x.DraftId == draft.Id) ??
        await db.DraftVersions.SingleAsync(x => x.Id == draft.CurrentVersionId && x.WorkspaceId == draft.WorkspaceId && x.DraftId == draft.Id, ct);

    private static EvidenceDto[] ReadEvidence(DraftVersion version) =>
        JsonSerializer.Deserialize<EvidenceDto[]>(version.EvidenceJson, SnapshotJson) ?? throw new InvalidOperationException("Invalid evidence snapshot.");
    private static ClaimDto[] ReadClaims(DraftVersion version) =>
        JsonSerializer.Deserialize<ClaimDto[]>(version.ClaimsJson, SnapshotJson) ?? throw new InvalidOperationException("Invalid claim snapshot.");

    private void AppendSnapshot(Draft draft, string text, IReadOnlyList<ClaimDto> claims, IReadOnlyList<EvidenceDto> evidence,
        IReadOnlyDictionary<Guid, int> sourceVersions, string instruction, string provider, string promptVersion)
    {
        var version = new DraftVersion
        {
            Id = Guid.NewGuid(),
            WorkspaceId = draft.WorkspaceId,
            DraftId = draft.Id,
            Number = draft.CurrentVersionNumber + 1,
            Text = text,
            ContentHash = Validation.Hash(text),
            ClaimsJson = JsonSerializer.Serialize(claims, SnapshotJson),
            EvidenceJson = JsonSerializer.Serialize(evidence, SnapshotJson),
            RevisionInstruction = instruction,
            Provider = provider,
            PromptVersion = promptVersion,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.DraftVersions.Add(version);
        foreach (var ev in evidence)
            db.DraftEvidence.Add(new DraftEvidence
            {
                WorkspaceId = draft.WorkspaceId,
                ExecutiveId = draft.ExecutiveId,
                DraftId = draft.Id,
                VersionId = version.Id,
                SourceId = ev.Id,
                Kind = ev.Kind,
                Revision = ev.Revision,
                SourceVersion = sourceVersions[ev.Id]
            });
        draft.CurrentVersionId = version.Id; draft.CurrentVersionNumber = version.Number;
    }

    private async Task CopySnapshotAsync(Draft draft, DraftVersion from, string text, IReadOnlyList<ClaimDto> claims, string instruction, CancellationToken ct)
    {
        var lineage = await LineageAsync(from, ct);
        AppendSnapshot(draft, text, claims, ReadEvidence(from), lineage.ToDictionary(x => x.SourceId, x => x.SourceVersion),
            instruction, from.Provider, from.PromptVersion);
    }

    private async Task<DraftEvidence[]> LineageAsync(DraftVersion version, CancellationToken ct)
    {
        var pending = db.DraftEvidence.Local.Where(x => x.WorkspaceId == version.WorkspaceId && x.VersionId == version.Id).ToArray();
        return pending.Length > 0 ? pending : await db.DraftEvidence.Where(x => x.WorkspaceId == version.WorkspaceId && x.VersionId == version.Id).ToArrayAsync(ct);
    }

    private async Task<bool> IsEligibleAsync(Draft draft, DraftVersion version, CancellationToken ct)
    {
        if (draft.State == DraftState.Invalidated) return false;
        var evidence = ReadEvidence(version);
        var lineage = await LineageAsync(version, ct);
        if (evidence.Length == 0 || lineage.Length != evidence.Length) return false;
        var excerpts = await EligibleExcerpts(draft.WorkspaceId, draft.ExecutiveId).ToArrayAsync(ct);
        var signals = await db.Signals.Where(x => x.WorkspaceId == draft.WorkspaceId && x.ExecutiveId == draft.ExecutiveId).ToArrayAsync(ct);
        var insights = draft.Format == ContentFormat.InternalMemo
            ? await db.Insights.Where(x => x.WorkspaceId == draft.WorkspaceId &&
                x.ExecutiveId == draft.ExecutiveId && x.Status == "private").ToArrayAsync(ct) : [];
        return lineage.All(x => x.ExecutiveId == draft.ExecutiveId && (x.Kind switch
        {
            "excerpt" => excerpts.Any(e => e.Id == x.SourceId && e.Version == x.SourceVersion && e.Revision == x.Revision &&
                evidence.Any(ev => ev.Id == e.Id && ev.Text == e.Text)),
            "signal" => signals.Any(s => s.Id == x.SourceId && s.Version == x.SourceVersion && s.Version == x.Revision &&
                evidence.Any(ev => ev.Id == s.Id && ev.Text == s.SupportingPassage)),
            "insight" when draft.Format == ContentFormat.InternalMemo =>
                insights.Any(i => i.Id == x.SourceId && i.Version == x.SourceVersion && i.Version == x.Revision &&
                    evidence.Any(ev => ev.Id == i.Id && i.Text.StartsWith(ev.Text, StringComparison.Ordinal))),
            _ => false
        }));
    }

    private async Task RequireEvidenceAsync(Draft draft, DraftVersion version, CancellationToken ct)
    {
        if (!await IsEligibleAsync(draft, version, ct))
            throw EditorialException.Conflict("ineligibleEvidence", "Evidence is no longer eligible. Create a new draft using currently cleared material. Earlier external copies may still exist.");
    }

    private async Task<DraftDto> ToDraftDtoAsync(Draft draft, CancellationToken ct)
    {
        var version = await CurrentSnapshotAsync(draft, ct);
        var eligible = await IsEligibleAsync(draft, version, ct);
        ApprovalDto? approval = null;
        if (eligible && draft.State == DraftState.Approved && draft.CurrentApprovalId is { } aid)
        {
            var a = db.Approvals.Local.SingleOrDefault(x => x.Id == aid) ??
                await db.Approvals.SingleOrDefaultAsync(x => x.WorkspaceId == draft.WorkspaceId && x.DraftId == draft.Id &&
                    x.VersionId == version.Id && x.Id == aid, ct);
            if (a is not null) approval = new(a.Id, a.VersionId, a.ApproverId, a.ApproverName, a.ContentHash, a.ApprovedAt);
        }
        return new(draft.Id, draft.WorkspaceId, draft.ExecutiveId, eligible ? draft.Title : "Unavailable draft", draft.Format,
            eligible ? draft.Audience : "", eligible ? draft.Tone : "", eligible ? draft.Angle : "",
            eligible ? draft.State : DraftState.Invalidated, draft.Version, version.Id, version.Number, eligible ? version.Text : null,
            eligible ? null : "Evidence is no longer eligible; content is hidden. Earlier external copies may still exist.",
            eligible ? ReadClaims(version) : [], eligible ? ReadEvidence(version) : [], approval,
            version.Provider, version.PromptVersion, draft.CreatedAt, draft.UpdatedAt, draft.HadExternalTransfer);
    }

    private void InvalidateSignoff(EditorialActor actor, Draft draft)
    {
        if (draft.CurrentApprovalId is { } approval)
            Audit(actor, draft.WorkspaceId, draft.ExecutiveId, "approval.invalidated", "approval", approval);
        draft.CurrentApprovalId = null;
    }

    private static void ValidateIds(IReadOnlyList<Guid>? ids, string name, int maximum = 8)
    {
        if (ids is null || ids.Count > maximum || ids.Contains(Guid.Empty) || ids.Distinct().Count() != ids.Count)
            throw EditorialException.Invalid($"{name} must contain at most {maximum} distinct, nonempty UUIDs.");
    }

    private static void ValidateGenerated(DraftGenerationResult result, EvidenceDto[] evidence)
    {
        Validation.Text(result.Text, "generated text", 50000);
        if (result.Claims.Count == 0 || result.Claims.Count > 64 || result.Claims.Select(x => x.Id).Distinct().Count() != result.Claims.Count ||
            result.Claims.Any(c => c.Id == Guid.Empty || c.Start < 0 || c.Length <= 0 || c.Start > result.Text.Length - c.Length ||
                result.Text.Substring(c.Start, c.Length) != c.Text || !c.Required || c.Check != EvidenceCheck.Unreviewed ||
                c.EvidenceIds.Count == 0 || c.EvidenceIds.Any(id => !evidence.Any(e => e.Id == id && e.Text == c.Text))))
            throw new InvalidOperationException("Generation returned an invalid evidence-linked snapshot.");
        // The local provider must not introduce instructions or additional material.
        if (result.Text != string.Join("\n\n", evidence.Select(x => x.Text)))
            throw new InvalidOperationException("Generation introduced material outside the selected passages.");
    }

    private static ClaimDto[] ClaimsForEditedText(string text, EvidenceDto[] evidence)
    {
        var claims = new List<ClaimDto>();
        var position = 0;
        foreach (var line in text.Split('\n'))
        {
            var claimText = line.Trim();
            if (claimText.Length > 0)
            {
                var start = position + line.IndexOf(claimText, StringComparison.Ordinal);
                var evidenceIds = evidence.Where(e => Validation.Normalize(e.Text).Contains(Validation.Normalize(claimText), StringComparison.Ordinal))
                    .Select(e => e.Id).ToArray();
                claims.Add(new(Guid.NewGuid(), claimText, start, claimText.Length, ClaimKind.Unclassified, evidenceIds, EvidenceCheck.Unreviewed, "", true));
            }
            position += line.Length + 1;
        }
        if (claims.Count > 64) throw EditorialException.Invalid("A draft may contain at most 64 nonempty claim lines.");
        return claims.ToArray();
    }
}

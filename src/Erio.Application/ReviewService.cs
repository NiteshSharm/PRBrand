using Erio.Application.Persistence;
using Erio.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

public sealed partial class EditorialService
{
    public Task<DraftDto> SubmitAsync(EditorialActor actor, Guid w, Guid e, Guid id, DraftCommandRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Draft, async _ =>
        {
            var draft = await FindDraftAsync(actor, w, e, id, ct);
            await RequireNoPendingGenerationAsync(draft, ct);
            CheckVersion(draft, r.ExpectedVersion, r.VersionId);
            Validation.Text(r.Note, "note", 1000, false);
            await RequireEvidenceAsync(draft, await CurrentSnapshotAsync(draft, ct), ct);
            if (draft.State is not (DraftState.Draft or DraftState.ChangesRequested))
                throw EditorialException.Conflict("invalidTransition", "Only a draft or changes-requested version can be submitted.");
            draft.State = DraftState.InReview; draft.Version++; draft.UpdatedAt = DateTimeOffset.UtcNow;
            Audit(actor, w, e, "draft.submitted", "draft", id);
            return await ToDraftDtoAsync(draft, ct);
        }, ct);

    public Task<DraftDto> RequestChangesAsync(EditorialActor actor, Guid w, Guid e, Guid id, DraftCommandRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Approve, async _ =>
        {
            var draft = await FindDraftAsync(actor, w, e, id, ct);
            CheckVersion(draft, r.ExpectedVersion, r.VersionId);
            Validation.Text(r.Note, "note", 1000);
            await RequireEvidenceAsync(draft, await CurrentSnapshotAsync(draft, ct), ct);
            if (draft.State is not (DraftState.InReview or DraftState.Approved))
                throw EditorialException.Conflict("invalidTransition", "Only an in-review or approved draft can have changes requested.");
            InvalidateSignoff(actor, draft);
            draft.State = DraftState.ChangesRequested; draft.Version++; draft.UpdatedAt = DateTimeOffset.UtcNow;
            Audit(actor, w, e, "draft.changesRequested", "draft", id);
            return await ToDraftDtoAsync(draft, ct);
        }, ct);

    public Task<DraftDto> ApproveAsync(EditorialActor actor, Guid w, Guid e, Guid id, DraftCommandRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Approve, async _ =>
        {
            var draft = await FindDraftAsync(actor, w, e, id, ct);
            await RequireNoPendingGenerationAsync(draft, ct);
            CheckVersion(draft, r.ExpectedVersion, r.VersionId);
            Validation.Text(r.Note, "note", 1000, false);
            var version = await CurrentSnapshotAsync(draft, ct);
            await RequireEvidenceAsync(draft, version, ct);
            if (draft.State != DraftState.InReview)
                throw EditorialException.Conflict("invalidTransition", "Submit this exact version for review before approval.");
            var claims = ReadClaims(version);
            if (claims.Length == 0 || claims.Any(x => x.Required &&
                    (x.Check != EvidenceCheck.Supported || x.EvidenceIds.Count == 0 || string.IsNullOrWhiteSpace(x.Rationale))))
                throw EditorialException.Conflict("unresolvedEvidence", "Required claims must have current, explicit human support checks before approval.");
            var approver = await db.Accounts.SingleAsync(x => x.Id == actor.AccountId && x.Active, ct);
            var approval = new Approval
            {
                Id = Guid.NewGuid(),
                WorkspaceId = w,
                DraftId = id,
                VersionId = version.Id,
                ApproverId = actor.AccountId,
                ApproverName = approver.Name,
                ContentHash = version.ContentHash,
                ApprovedAt = DateTimeOffset.UtcNow
            };
            db.Approvals.Add(approval);
            draft.CurrentApprovalId = approval.Id; draft.State = DraftState.Approved; draft.Version++; draft.UpdatedAt = DateTimeOffset.UtcNow;
            Audit(actor, w, e, "draft.approved.exactVersion", "approval", approval.Id);
            return await ToDraftDtoAsync(draft, ct);
        }, ct);

    public Task<ExportDto> ExportAsync(EditorialActor actor, Guid w, Guid e, Guid id, Guid idempotencyKey, ExportRequest r, CancellationToken ct) =>
        ExportCoreAsync(actor, w, e, id, idempotencyKey, r, false, ct);

    public Task<ExportDto> ExportInternalDraftAsync(EditorialActor actor, Guid w, Guid e, Guid id, Guid idempotencyKey, ExportRequest r, CancellationToken ct) =>
        ExportCoreAsync(actor, w, e, id, idempotencyKey, r, true, ct);

    private Task<ExportDto> ExportCoreAsync(EditorialActor actor, Guid w, Guid e, Guid id, Guid idempotencyKey, ExportRequest r, bool internalPurpose, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Draft, async _ =>
        {
            Validation.Id(idempotencyKey, "Idempotency-Key");
            var draft = await FindDraftAsync(actor, w, e, id, ct);
            await RequireNoPendingGenerationAsync(draft, ct);
            CheckVersion(draft, r.ExpectedVersion, r.VersionId);
            if ((draft.Format == ContentFormat.InternalMemo) != internalPurpose)
                throw EditorialException.Conflict("internalExportBlocked", "Internal memos require the separately authorized internal export path and cannot use public handoff.");
            var version = await CurrentSnapshotAsync(draft, ct);
            await RequireEvidenceAsync(draft, version, ct);
            if (draft.State != DraftState.Approved || draft.CurrentApprovalId != r.ApprovalId)
                throw EditorialException.Conflict("approvalRequired", "Export requires the current exact-version approval.");
            var approval = await db.Approvals.SingleOrDefaultAsync(x => x.WorkspaceId == w && x.DraftId == id &&
                x.Id == r.ApprovalId && x.VersionId == version.Id, ct);
            if (approval is null || approval.ContentHash != version.ContentHash || Validation.Hash(version.Text) != approval.ContentHash)
                throw EditorialException.Conflict("staleApproval", "The current stored text does not match the approval.");
            if (!await db.Memberships.AnyAsync(m => m.WorkspaceId == w && m.AccountId == approval.ApproverId && m.Active, ct) ||
                !await db.Accounts.AnyAsync(a => a.Id == approval.ApproverId && a.Active, ct) ||
                !await db.ExecutiveGrants.AnyAsync(g => g.WorkspaceId == w && g.ExecutiveId == e &&
                    g.AccountId == approval.ApproverId && g.Approver, ct))
                throw EditorialException.Conflict("staleApproval", "The signing approver no longer has current approval authority.");
            var fingerprint = Validation.Hash($"{actor.AccountId:D}|{w:D}|{e:D}|{id:D}|{r.ExpectedVersion}|{r.VersionId:D}|{r.ApprovalId:D}");
            var receipt = await db.ExportReceipts.SingleOrDefaultAsync(x => x.WorkspaceId == w && x.IdempotencyKey == idempotencyKey, ct);
            if (receipt is not null)
            {
                if (receipt.RequestFingerprint != fingerprint || receipt.BodyHash != version.ContentHash)
                    throw EditorialException.Conflict("idempotencyConflict", "This key was already used for a different request.");
                Audit(actor, w, e, "export.replayed.reauthorized", "export", receipt.Id);
            }
            else
            {
                receipt = new ExportReceipt
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = w,
                    ExecutiveId = e,
                    DraftId = id,
                    VersionId = version.Id,
                    ApprovalId = approval.Id,
                    ActorId = actor.AccountId,
                    IdempotencyKey = idempotencyKey,
                    RequestFingerprint = fingerprint,
                    BodyHash = version.ContentHash,
                    ExportedAt = DateTimeOffset.UtcNow
                };
                db.ExportReceipts.Add(receipt);
                draft.HadExternalTransfer = true;
                Audit(actor, w, e, "export.completed.externalCopy", "export", receipt.Id);
            }
            return new ExportDto(receipt.Id, id, version.Id, approval.Id, version.Text, version.ContentHash,
                $"{(internalPurpose ? "internal-" : "")}erio-{draft.Id:N}-v{version.Number}.txt", receipt.ExportedAt);
        }, ct);
}

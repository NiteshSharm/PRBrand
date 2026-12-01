using Erio.Application.Persistence;
using Erio.Application.Capture;
using Erio.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

public sealed record EditorialActor(Guid AccountId, string CorrelationId);

public sealed partial class EditorialService(
    EditorialDbContext db, WorkspaceGate gate, IDraftGenerator generator, TimeProvider time, CaptureErasure captureErasure)
{
    public async Task<WorkspaceDto[]> WorkspacesAsync(EditorialActor actor, CancellationToken ct)
    {
        var ids = await db.Memberships.AsNoTracking().Where(m =>
                m.AccountId == actor.AccountId && m.Active &&
                db.Accounts.Any(a => a.Id == actor.AccountId && a.Active))
            .OrderBy(x => x.WorkspaceId).Select(x => x.WorkspaceId).Take(100).ToArrayAsync(ct);
        var result = new List<WorkspaceDto>();
        foreach (var id in ids)
            result.Add(await gate.RunAsync(actor.AccountId, id, null, Capability.Scope, async scope =>
            {
                var org = await db.Organizations.SingleAsync(x => x.Id == scope.Workspace.OrganizationId, ct);
                var grants = await db.ExecutiveGrants.Where(x => x.WorkspaceId == id && x.AccountId == actor.AccountId).ToArrayAsync(ct);
                var roles = new List<WorkspaceRole>();
                if (scope.Membership.Admin) roles.Add(WorkspaceRole.Admin);
                if (grants.Any(x => x.Executive)) roles.Add(WorkspaceRole.Executive);
                if (grants.Any(x => x.Editor)) roles.Add(WorkspaceRole.Editor);
                if (grants.Any(x => x.Approver)) roles.Add(WorkspaceRole.Approver);
                return new WorkspaceDto(id, org.Id, org.Name, scope.Workspace.Name, roles,
                    grants.Where(g => g.Executive || g.Editor || g.Approver || g.InternalReference)
                        .Select(g => g.ExecutiveId).Order().ToArray(), scope.Workspace.Version);
            }, ct));
        return result.ToArray();
    }

    public Task<ExecutiveDto[]> ExecutivesAsync(EditorialActor actor, Guid w, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, null, Capability.Scope, async scope =>
        {
            var grants = await db.ExecutiveGrants.Where(x => x.WorkspaceId == w && x.AccountId == actor.AccountId &&
                (x.Executive || x.Editor || x.Approver || x.InternalReference)).ToArrayAsync(ct);
            var ids = grants.Select(g => g.ExecutiveId).ToArray();
            var executives = await db.Executives.Where(x => x.WorkspaceId == w && (scope.Membership.Admin || ids.Contains(x.Id)))
                .OrderBy(x => x.Name).Take(100).ToArrayAsync(ct);
            // Admins may assign roles using identity metadata, never private intake
            // or synthetic capabilities. The executive-scoped gate is unchanged.
            return executives.Select(e => ExecutiveDto(e, grants.SingleOrDefault(g => g.ExecutiveId == e.Id))).ToArray();
        }, ct);

    public Task<ExecutiveDto> CreateExecutiveAsync(EditorialActor actor, Guid w, CreateExecutiveRequest request, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, null, Capability.Admin, async _ =>
        {
            ValidateProfile(request.Name, request.Title, request.Audience, request.Positioning, request.SensitiveTopics, request.Examples);
            Validation.Id(request.OwnerAccountId, "ownerAccountId");
            var ownerMembership = await db.Memberships.SingleOrDefaultAsync(m =>
                m.WorkspaceId == w && m.AccountId == request.OwnerAccountId && m.Active, ct);
            if (ownerMembership is null ||
                !await db.Accounts.AnyAsync(a => a.Id == request.OwnerAccountId && a.Active, ct))
                throw EditorialException.Invalid("The owner must be an active member of this workspace.");
            var e = new Executive
            {
                Id = Guid.NewGuid(),
                WorkspaceId = w,
                OwnerAccountId = request.OwnerAccountId,
                Name = request.Name,
                Title = request.Title,
                Audience = request.Audience,
                Positioning = request.Positioning,
                SensitiveTopics = request.SensitiveTopics,
                Examples = request.Examples
            };
            db.Executives.Add(e);
            var grant = new ExecutiveGrant { WorkspaceId = w, ExecutiveId = e.Id, AccountId = e.OwnerAccountId, Executive = true };
            db.ExecutiveGrants.Add(grant);
            ownerMembership.Version++;
            Audit(actor, w, e.Id, "executive.created", "executive", e.Id);
            Audit(actor, w, e.Id, "permission.granted.executive", "account", e.OwnerAccountId);
            // Admin creation does not grant the caller private retrieval.
            return ExecutiveDto(e, actor.AccountId == e.OwnerAccountId ? grant : null);
        }, ct);

    public Task<ExecutiveDto> UpdateExecutiveAsync(EditorialActor actor, Guid w, Guid e, UpdateExecutiveRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, async scope =>
        {
            var entity = await db.Executives.SingleAsync(x => x.WorkspaceId == w && x.Id == e, ct);
            Validation.Version(r.ExpectedVersion, entity.Version);
            ValidateProfile(r.Name, r.Title, r.Audience, r.Positioning, r.SensitiveTopics, r.Examples);
            entity.Name = r.Name; entity.Title = r.Title; entity.Audience = r.Audience;
            entity.Positioning = r.Positioning; entity.SensitiveTopics = r.SensitiveTopics; entity.Examples = r.Examples;
            entity.Version++;
            Audit(actor, w, e, "executive.updated", "executive", e);
            return ExecutiveDto(entity, scope.Grant);
        }, ct);

    public Task<AuditEventDto[]> AuditAsync(EditorialActor actor, Guid w, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, null, Capability.Admin, async _ =>
            await db.AuditEvents.Where(x => x.WorkspaceId == w).OrderByDescending(x => x.At).ThenBy(x => x.Id).Take(200)
                .Select(x => new AuditEventDto(x.Id, x.WorkspaceId, x.ExecutiveId, x.ActorId, x.Action,
                    x.ResourceType, x.ResourceId, x.At, x.CorrelationId)).ToArrayAsync(ct), ct);

    private static void ValidateProfile(string name, string title, string audience, string positioning, string sensitiveTopics, string examples)
    {
        Validation.Text(name, "name", 200); Validation.Text(title, "title", 300, false);
        Validation.Text(audience, "audience", 2000, false); Validation.Text(positioning, "positioning", 4000, false);
        Validation.Text(sensitiveTopics, "sensitiveTopics", 4000, false); Validation.Text(examples, "examples", 8000, false);
    }

    private static ExecutiveDto ExecutiveDto(Executive e, ExecutiveGrant? g)
    {
        var owner = g is { Executive: true } && g.AccountId == e.OwnerAccountId;
        var readPrivate = owner || g is { InternalReference: true };
        return new(e.Id, e.WorkspaceId, e.OwnerAccountId, e.Name, e.Title,
            readPrivate ? e.Audience : "", readPrivate ? e.Positioning : "",
            readPrivate ? e.SensitiveTopics : "", readPrivate ? e.Examples : "", e.Version,
            new(readPrivate, owner, owner,
                g is { Editor: true }, g is { Approver: true }, g is { InternalReference: true }));
    }

    private void Audit(EditorialActor actor, Guid w, Guid? e, string action, string type, Guid id) =>
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            WorkspaceId = w,
            ExecutiveId = e,
            ActorId = actor.AccountId,
            Action = action,
            ResourceType = type,
            ResourceId = id,
            At = DateTimeOffset.UtcNow,
            CorrelationId = actor.CorrelationId.Length <= 100 ? actor.CorrelationId : actor.CorrelationId[..100]
        });

    private async Task InvalidateAsync(EditorialActor actor, Guid w, Guid e, Guid[] sources, CancellationToken ct)
    {
        if (sources.Length == 0) return;
        var ids = await db.DraftEvidence.Where(x => x.WorkspaceId == w && x.ExecutiveId == e && sources.Contains(x.SourceId))
            .Select(x => x.DraftId).Distinct().ToArrayAsync(ct);
        var drafts = await db.Drafts.Where(x => x.WorkspaceId == w && x.ExecutiveId == e && ids.Contains(x.Id)).ToArrayAsync(ct);
        foreach (var draft in drafts.Where(d => d.State != DraftState.Invalidated))
        {
            draft.State = DraftState.Invalidated;
            draft.CurrentApprovalId = null;
            draft.Version++;
            draft.UpdatedAt = DateTimeOffset.UtcNow;
            Audit(actor, w, e, "draft.invalidated.evidence", "draft", draft.Id);
        }
    }
}

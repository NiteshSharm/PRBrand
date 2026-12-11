using Erio.Application.Persistence;
using Erio.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

public sealed partial class EditorialService
{
    public async Task<OrganizationDto[]> OrganizationsAsync(EditorialActor actor, CancellationToken ct)
    {
        await RequireAccountAsync(actor.AccountId, ct);
        return await db.Organizations.AsNoTracking().Where(o => o.OwnerAccountId == actor.AccountId ||
                db.Workspaces.Any(w => w.OrganizationId == o.Id && db.Memberships.Any(m =>
                    m.WorkspaceId == w.Id && m.AccountId == actor.AccountId && m.Active)))
            .OrderBy(o => o.Name).ThenBy(o => o.Id).Take(100)
            .Select(o => new OrganizationDto(o.Id, o.Name, o.Version)).ToArrayAsync(ct);
    }

    public async Task<OrganizationDto> CreateOrganizationAsync(EditorialActor actor, CreateOrganizationRequest r, CancellationToken ct)
    {
        Validation.Text(r.Name, "name", 200);
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await RequireAccountAsync(actor.AccountId, ct);
        var org = new Organization { Id = Guid.NewGuid(), Name = r.Name.Trim(), OwnerAccountId = actor.AccountId };
        db.Organizations.Add(org);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(org.Id, org.Name, org.Version);
    }

    public async Task<WorkspaceDto> CreateWorkspaceAsync(EditorialActor actor, CreateWorkspaceRequest r, CancellationToken ct)
    {
        Validation.Id(r.OrganizationId, "organizationId");
        Validation.Text(r.Name, "name", 200);
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var org = await db.Organizations.FromSqlInterpolated(
            $"SELECT * FROM [Organizations] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {r.OrganizationId}")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
        await RequireAccountAsync(actor.AccountId, ct);
        if (org.OwnerAccountId != actor.AccountId) throw EditorialException.Missing();
        var workspace = new Workspace { Id = Guid.NewGuid(), OrganizationId = org.Id, Name = r.Name.Trim() };
        var member = new Membership { WorkspaceId = workspace.Id, AccountId = actor.AccountId, Admin = true };
        db.Workspaces.Add(workspace);
        db.Memberships.Add(member);
        Audit(actor, workspace.Id, null, "workspace.created", "workspace", workspace.Id);
        Audit(actor, workspace.Id, null, "membership.created.adminOnly", "account", actor.AccountId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(workspace.Id, org.Id, org.Name, workspace.Name, [WorkspaceRole.Admin], [], workspace.Version);
    }

    public Task<MemberDto[]> MembersAsync(EditorialActor actor, Guid w, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, null, Capability.Admin, async _ =>
        {
            // Inactive memberships remain visible as empty roles/scopes, so an
            // administrator can use their current revision for reactivation.
            var members = await db.Memberships.Where(x => x.WorkspaceId == w)
                .OrderBy(x => x.AccountId).Take(200).ToArrayAsync(ct);
            var result = new List<MemberDto>();
            foreach (var member in members) result.Add(await MemberDtoAsync(member, ct));
            return result.ToArray();
        }, ct);

    public Task<MemberDto> UpdateMemberAsync(EditorialActor actor, Guid w, Guid accountId, UpdateMemberRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, null, Capability.Admin, async scope =>
        {
            Validation.Id(accountId, "accountId");
            var member = await db.Memberships.SingleOrDefaultAsync(x => x.WorkspaceId == w && x.AccountId == accountId, ct)
                ?? throw EditorialException.Missing();
            Validation.Version(r.ExpectedVersion, member.Version);
            await RequireAccountAsync(accountId, ct);
            var grants = (await db.ExecutiveGrants.Where(g => g.WorkspaceId == w && g.AccountId == accountId).ToArrayAsync(ct)).ToList();
            if (r.ScopedGrants is null) RequireSafeLegacyAssignment(grants);
            var assignments = AssignmentScopes(r.Roles, r.ExecutiveIds, r.ScopedGrants, allowEmpty: true);
            await ValidateScopesAsync(w, accountId, assignments, ct);
            var disabled = !(r.Active ?? member.Active);
            var admin = !disabled && r.Roles.Contains(WorkspaceRole.Admin);
            if (member.Active && member.Admin && !admin &&
                !await db.Memberships.AnyAsync(m => m.WorkspaceId == w && m.AccountId != accountId &&
                    m.Active && m.Admin && db.Accounts.Any(a => a.Id == m.AccountId && a.Active), ct))
                throw EditorialException.Conflict("lastAdmin", "Keep at least one active workspace administrator.");
            var changed = member.Active == disabled || member.Admin != admin;
            var removedAuthority = new List<Guid>();
            foreach (var eid in grants.Select(g => g.ExecutiveId).Union(assignments.Select(s => s.ExecutiveId)).ToArray())
            {
                var grant = grants.SingleOrDefault(g => g.ExecutiveId == eid);
                var assignment = assignments.SingleOrDefault(s => s.ExecutiveId == eid);
                // Ownership is not delegated editorial authority. Ordinary role
                // writes cannot erase or transfer it, including while inactive.
                var executive = grant is { Executive: true } || (!disabled && assignment?.Roles.Contains(WorkspaceRole.Executive) == true);
                var editor = !disabled && assignment?.Roles.Contains(WorkspaceRole.Editor) == true;
                var approver = !disabled && assignment?.Roles.Contains(WorkspaceRole.Approver) == true;
                if (grant is null)
                {
                    if (!(executive || editor || approver)) continue;
                    grant = new ExecutiveGrant { WorkspaceId = w, ExecutiveId = eid, AccountId = accountId };
                    db.ExecutiveGrants.Add(grant);
                    grants.Add(grant);
                }
                else
                {
                    if ((grant.Editor && !editor) ||
                        (grant.Approver && !approver) || (disabled && grant.InternalReference))
                        removedAuthority.Add(eid);
                    if (grant.Executive == executive && grant.Editor == editor && grant.Approver == approver &&
                        (!disabled || !grant.InternalReference)) continue;
                    grant.Version++;
                }
                grant.Executive = executive;
                grant.Editor = editor;
                grant.Approver = approver;
                // Admin updates cannot grant or silently erase owner-granted
                // private reference; explicit membership removal erases it.
                if (disabled) grant.InternalReference = false;
                changed = true;
                Audit(actor, w, eid, "permission.roles.updated", "account", accountId);
            }
            if (disabled)
            {
                await ChiefResearchService.InvalidateAccountRunsAsync(db, w, accountId, null, ct);
                var projectGrants = await db.ChiefProjectGrants.Where(g => g.WorkspaceId == w &&
                    g.AccountId == accountId && !g.Revoked).ToArrayAsync(ct);
                foreach (var projectGrant in projectGrants)
                {
                    projectGrant.Revoked = true;
                    projectGrant.Version++;
                    changed = true;
                    Audit(actor, w, null, "chief.permission.revoked", "chiefProject", projectGrant.ProjectId);
                }
            }
            if (changed)
            {
                if (disabled || (member.Admin && !admin) || removedAuthority.Count > 0)
                {
                    scope.Workspace.Version++;
                    member.InvitationFloor = scope.Workspace.Version;
                    await RevokePendingInvitationsForAccountAsync(actor, w, accountId, ct);
                }
                member.Active = !disabled;
                member.Admin = admin;
                member.Version++;
                await InvalidatePermissionApprovalsAsync(actor, w, accountId, removedAuthority, disabled, ct);
                Audit(actor, w, null, disabled ? "membership.removed" : "membership.roles.updated", "account", accountId);
            }
            return await MemberDtoAsync(member, ct);
        }, ct);

    public Task<PrivateAccessDto[]> PrivateAccessAsync(EditorialActor actor, Guid w, Guid e, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, async _ =>
        {
            await RequireExecutiveOwnerAsync(actor.AccountId, w, e, ct);
            var members = await db.Memberships.Where(m => m.WorkspaceId == w && m.Active &&
                db.Accounts.Any(a => a.Id == m.AccountId && a.Active))
                .OrderBy(m => m.AccountId).Take(200).Select(m => m.AccountId).ToArrayAsync(ct);
            var grants = await db.ExecutiveGrants.Where(g => g.WorkspaceId == w && g.ExecutiveId == e).ToArrayAsync(ct);
            return members.Select(id =>
            {
                var g = grants.SingleOrDefault(g => g.AccountId == id);
                return new PrivateAccessDto(id, g?.InternalReference ?? false, g?.Version ?? 0);
            }).ToArray();
        }, ct);

    public Task<PrivateAccessDto> SetPrivateAccessAsync(EditorialActor actor, Guid w, Guid e, SetPrivateAccessRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, async _ =>
        {
            await RequireExecutiveOwnerAsync(actor.AccountId, w, e, ct);
            Validation.Id(r.AccountId, "accountId");
            var member = await db.Memberships.SingleOrDefaultAsync(m =>
                m.WorkspaceId == w && m.AccountId == r.AccountId && m.Active, ct) ?? throw EditorialException.Missing();
            await RequireAccountAsync(r.AccountId, ct);
            var grant = await db.ExecutiveGrants.SingleOrDefaultAsync(g =>
                g.WorkspaceId == w && g.ExecutiveId == e && g.AccountId == r.AccountId, ct);
            // Zero is the absent grant revision returned by GET private-access.
            if (r.ExpectedVersion < 0) throw EditorialException.Invalid("expectedVersion cannot be negative.");
            if (r.ExpectedVersion != (grant?.Version ?? 0)) throw EditorialException.Stale();
            if ((grant?.InternalReference ?? false) == r.Granted)
                return new PrivateAccessDto(r.AccountId, r.Granted, grant?.Version ?? 0);
            if (grant is null)
            {
                grant = new ExecutiveGrant { WorkspaceId = w, ExecutiveId = e, AccountId = r.AccountId };
                db.ExecutiveGrants.Add(grant);
            }
            else grant.Version++;
            grant.InternalReference = r.Granted;
            member.Version++;
            if (!r.Granted)
                await InvalidatePermissionApprovalsAsync(actor, w, r.AccountId, [e], false, ct);
            Audit(actor, w, e, r.Granted ? "permission.privateReference.granted" : "permission.privateReference.revoked", "account", r.AccountId);
            return new PrivateAccessDto(r.AccountId, r.Granted, grant.Version);
        }, ct);

    public Task<AccountDto[]> PrivateAccessCandidatesAsync(EditorialActor actor, Guid w, Guid e, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, async _ =>
        {
            await RequireExecutiveOwnerAsync(actor.AccountId, w, e, ct);
            return await db.Accounts.Where(a => a.Active && db.Memberships.Any(m =>
                    m.WorkspaceId == w && m.AccountId == a.Id && m.Active))
                .OrderBy(a => a.Name).ThenBy(a => a.Id).Take(200)
                .Select(a => new AccountDto(a.Id, a.Name, a.Email)).ToArrayAsync(ct);
        }, ct);

    private async Task<Account> RequireAccountAsync(Guid id, CancellationToken ct) =>
        await db.Accounts.SingleOrDefaultAsync(a => a.Id == id && a.Active, ct) ?? throw EditorialException.Missing();

    private async Task RequireExecutiveOwnerAsync(Guid account, Guid w, Guid e, CancellationToken ct)
    {
        if (!await db.Executives.AnyAsync(x => x.WorkspaceId == w && x.Id == e && x.OwnerAccountId == account, ct))
            throw EditorialException.Denied();
    }

    private static void ValidateAssignment(IReadOnlyList<WorkspaceRole>? roles, IReadOnlyList<Guid>? ids, bool allowEmpty)
    {
        if (roles is null || roles.Count > 4 || roles.Distinct().Count() != roles.Count || roles.Any(r => !Enum.IsDefined(r)))
            throw EditorialException.Invalid("roles must contain distinct supported workspace roles.");
        ValidateIds(ids, "executiveIds", 100);
        if (roles.Count == 0)
        {
            if (!allowEmpty || ids!.Count != 0) throw EditorialException.Invalid("Select roles and their executive scopes, or clear both to remove delegated roles. Membership deactivation requires active:false.");
            return;
        }
        var editorial = roles.Any(r => r != WorkspaceRole.Admin);
        if (editorial != (ids!.Count > 0))
            throw EditorialException.Invalid("Executive, editor, and approver roles require selected executive IDs; admin alone has no executive scope.");
    }

    private static WorkspaceRole[] Roles(bool admin, IEnumerable<ExecutiveGrant> grants)
    {
        var values = grants.ToArray();
        var result = new List<WorkspaceRole>();
        if (admin) result.Add(WorkspaceRole.Admin);
        if (values.Any(g => g.Executive)) result.Add(WorkspaceRole.Executive);
        if (values.Any(g => g.Editor)) result.Add(WorkspaceRole.Editor);
        if (values.Any(g => g.Approver)) result.Add(WorkspaceRole.Approver);
        return result.ToArray();
    }

    private async Task<MemberDto> MemberDtoAsync(Membership member, CancellationToken ct)
    {
        var account = await db.Accounts.SingleAsync(a => a.Id == member.AccountId, ct);
        // Include pending additions while still returning all persisted scopes.
        await db.ExecutiveGrants.Where(g => g.WorkspaceId == member.WorkspaceId && g.AccountId == member.AccountId).LoadAsync(ct);
        var grants = db.ExecutiveGrants.Local.Where(g => g.WorkspaceId == member.WorkspaceId && g.AccountId == member.AccountId).ToArray();
        return new(new(account.Id, account.Name, account.Email),
            member.Active ? Roles(member.Admin, grants) : [],
            member.Active ? grants.Where(g => g.Executive || g.Editor || g.Approver || g.InternalReference)
                .Select(g => g.ExecutiveId).Order().ToArray() : [], member.Version)
        {
            Active = member.Active,
            ScopedGrants = ScopedGrants(grants)
        };
    }

    private async Task<WorkspaceDto> WorkspaceDtoAsync(Workspace workspace, Membership member, CancellationToken ct)
    {
        var org = await db.Organizations.SingleAsync(o => o.Id == workspace.OrganizationId, ct);
        await db.ExecutiveGrants.Where(g => g.WorkspaceId == workspace.Id && g.AccountId == member.AccountId).LoadAsync(ct);
        var grants = db.ExecutiveGrants.Local.Where(g => g.WorkspaceId == workspace.Id && g.AccountId == member.AccountId).ToArray();
        return new(workspace.Id, org.Id, org.Name, workspace.Name, Roles(member.Admin, grants),
            grants.Where(g => g.Executive || g.Editor || g.Approver || g.InternalReference).Select(g => g.ExecutiveId).Order().ToArray(), workspace.Version);
    }

    private async Task InvalidatePermissionApprovalsAsync(EditorialActor actor, Guid w, Guid account, IReadOnlyCollection<Guid> executives, bool all, CancellationToken ct)
    {
        if (!all && executives.Count == 0) return;
        var drafts = await db.Drafts.Where(d => d.WorkspaceId == w && d.CurrentApprovalId != null &&
                (all || executives.Contains(d.ExecutiveId)) && db.Approvals.Any(a =>
                    a.WorkspaceId == w && a.DraftId == d.Id && a.Id == d.CurrentApprovalId && a.ApproverId == account))
            .ToArrayAsync(ct);
        foreach (var draft in drafts)
        {
            var eligible = await IsEligibleAsync(draft, await CurrentSnapshotAsync(draft, ct), ct);
            InvalidateSignoff(actor, draft);
            draft.State = eligible ? DraftState.InReview : DraftState.Invalidated;
            draft.Version++;
            draft.UpdatedAt = DateTimeOffset.UtcNow;
            Audit(actor, w, draft.ExecutiveId, "draft.signoffInvalidated.permission", "draft", draft.Id);
        }
    }
}

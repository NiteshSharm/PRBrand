using System.Security.Cryptography;
using Erio.Application.Persistence;
using Erio.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

public sealed partial class EditorialService
{
    private async Task RevokePendingInvitationsForAccountAsync(
        EditorialActor actor, Guid workspaceId, Guid accountId, CancellationToken ct)
    {
        var account = await db.Accounts.SingleAsync(a => a.Id == accountId, ct);
        if (string.IsNullOrWhiteSpace(account.Email)) return;
        var email = AccessValidation.NormalizeEmail(account.Email);
        var pending = await db.Invitations.Where(i =>
            i.WorkspaceId == workspaceId && i.NormalizedEmail == email && i.Status == "pending").ToArrayAsync(ct);
        foreach (var invitation in pending)
        {
            invitation.Status = "revoked";
            invitation.Version++;
            Audit(actor, workspaceId, null, "invitation.revoked.permissionWithdrawal", "invitation", invitation.Id);
        }
    }

    public Task<InvitationDto[]> InvitationsAsync(EditorialActor actor, Guid w, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, null, Capability.Admin, async _ =>
        {
            var invitations = await db.Invitations.Where(i => i.WorkspaceId == w)
                .OrderByDescending(i => i.CreatedAt).ThenBy(i => i.Id).Take(100).ToArrayAsync(ct);
            var result = new List<InvitationDto>();
            foreach (var invitation in invitations) result.Add(await InvitationDtoAsync(invitation, ct));
            return result.ToArray();
        }, ct);

    public Task<CreatedInvitationDto> CreateInvitationAsync(EditorialActor actor, Guid w, CreateInvitationRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, null, Capability.Admin, async scope =>
        {
            var email = AccessValidation.Email(r.Email);
            var normalized = AccessValidation.NormalizeEmail(email);
            var assignments = AssignmentScopes(r.Roles, r.ExecutiveIds, r.ScopedGrants, allowEmpty: false);
            var now = time.GetUtcNow();
            if (r.ExpiresAt < now.AddHours(1) || r.ExpiresAt > now.AddDays(7))
                throw EditorialException.Invalid("Invitation expiry must be between one hour and seven days from now.");
            var ids = assignments.Select(s => s.ExecutiveId).ToArray();
            var executives = await db.Executives.Where(e => e.WorkspaceId == w && ids.Contains(e.Id)).ToArrayAsync(ct);
            if (executives.Length != ids.Length) throw EditorialException.Missing();
            var executiveIds = assignments.Where(s => s.Roles.Contains(WorkspaceRole.Executive)).Select(s => s.ExecutiveId).ToArray();
            if (executiveIds.Length > 0)
            {
                var owners = executives.Where(e => executiveIds.Contains(e.Id)).Select(e => e.OwnerAccountId).Distinct().ToArray();
                var owner = owners.Length == 1 ? await db.Accounts.SingleOrDefaultAsync(a => a.Id == owners[0] && a.Active, ct) : null;
                if (owner is not { EmailVerified: true } || AccessValidation.NormalizeEmail(owner.Email) != normalized)
                    throw EditorialException.Invalid("An executive invitation must name the verified email of the selected executives' actual owner.");
            }
            // Reissue replaces every earlier outstanding token for this recipient,
            // including expired pending rows. Flush updates before the filtered
            // unique pending-recipient insert, inside the SAME workspace transaction.
            var prior = await db.Invitations.Where(i => i.WorkspaceId == w &&
                i.NormalizedEmail == normalized && i.Status == "pending").ToArrayAsync(ct);
            foreach (var invitation in prior)
            {
                invitation.Status = "revoked";
                invitation.Version++;
                Audit(actor, w, null, "invitation.revoked.reissued", "invitation", invitation.Id);
            }
            await db.SaveChangesAsync(ct);
            var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            scope.Workspace.Version++;
            var entity = new Invitation
            {
                Id = Guid.NewGuid(),
                WorkspaceId = w,
                Email = email,
                NormalizedEmail = normalized,
                TokenHash = Validation.Hash(token),
                Admin = r.Roles.Contains(WorkspaceRole.Admin),
                Executive = assignments.Any(s => s.Roles.Contains(WorkspaceRole.Executive)),
                Editor = assignments.Any(s => s.Roles.Contains(WorkspaceRole.Editor)),
                Approver = assignments.Any(s => s.Roles.Contains(WorkspaceRole.Approver)),
                CreatedAt = now,
                ExpiresAt = r.ExpiresAt.ToUniversalTime(),
                IssuedWorkspaceVersion = scope.Workspace.Version
            };
            db.Invitations.Add(entity);
            foreach (var assignment in assignments)
                db.InvitationExecutives.Add(new()
                {
                    WorkspaceId = w,
                    InvitationId = entity.Id,
                    ExecutiveId = assignment.ExecutiveId,
                    Executive = assignment.Roles.Contains(WorkspaceRole.Executive),
                    Editor = assignment.Roles.Contains(WorkspaceRole.Editor),
                    Approver = assignment.Roles.Contains(WorkspaceRole.Approver)
                });
            Audit(actor, w, null, "invitation.created", "invitation", entity.Id);
            return new CreatedInvitationDto(ToInvitationDto(entity, assignments), token);
        }, ct);

    public Task<InvitationDto> RevokeInvitationAsync(EditorialActor actor, Guid w, Guid id, VersionRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, null, Capability.Admin, async _ =>
        {
            var invitation = await db.Invitations.SingleOrDefaultAsync(i => i.WorkspaceId == w && i.Id == id, ct)
                ?? throw EditorialException.Missing();
            Validation.Version(r.ExpectedVersion, invitation.Version);
            if (invitation.Status == "accepted")
                throw EditorialException.Conflict("invitationUnavailable", "An accepted invitation cannot be revoked. Update the membership instead.");
            if (invitation.Status != "revoked")
            {
                invitation.Status = "revoked";
                invitation.Version++;
                Audit(actor, w, null, "invitation.revoked", "invitation", invitation.Id);
            }
            return await InvitationDtoAsync(invitation, ct);
        }, ct);

    public async Task<WorkspaceDto> AcceptInvitationAsync(EditorialActor actor, AcceptInvitationRequest r, CancellationToken ct)
    {
        if (r.Token is null || r.Token.Length != 43 || r.Token.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_'))
            throw EditorialException.Missing();
        var hash = Validation.Hash(r.Token);
        // Only opaque identifiers are located before the guard; no recipient,
        // role, or workspace data is returned or authorized by a client ID.
        var locator = await db.Invitations.AsNoTracking().Where(i => i.TokenHash == hash)
            .Select(i => new { i.Id, i.WorkspaceId }).SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
        return await gate.RunInvitationAsync(actor.AccountId, locator.WorkspaceId, async (workspace, account) =>
        {
            var invitation = await db.Invitations.SingleOrDefaultAsync(i =>
                i.WorkspaceId == workspace.Id && i.Id == locator.Id && i.TokenHash == hash, ct) ?? throw EditorialException.Missing();
            if (invitation.Status != "pending" || invitation.ExpiresAt <= time.GetUtcNow())
                throw EditorialException.Conflict("invitationUnavailable", "This invitation is expired, revoked, or already used.");
            if (!account.EmailVerified || AccessValidation.NormalizeEmail(account.Email) != invitation.NormalizedEmail)
                throw EditorialException.Denied();
            var assignments = await InvitationScopesAsync(invitation, ct);
            _ = AssignmentScopes(invitation.Admin ? [WorkspaceRole.Admin] : [], [], assignments, allowEmpty: false);
            await ValidateScopesAsync(workspace.Id, account.Id, assignments, ct);
            var member = await db.Memberships.SingleOrDefaultAsync(m =>
                m.WorkspaceId == workspace.Id && m.AccountId == account.Id, ct);
            if (invitation.IssuedWorkspaceVersion <= (member?.InvitationFloor ?? 0))
                throw EditorialException.Conflict("invitationUnavailable",
                    "This invitation predates the latest withdrawal of authority. Ask for a newly issued invitation.");
            var created = member is null;
            if (member is null)
            {
                member = new Membership { WorkspaceId = workspace.Id, AccountId = account.Id };
                db.Memberships.Add(member);
            }
            var changed = !member.Active || (invitation.Admin && !member.Admin);
            member.Active = true;
            member.Admin |= invitation.Admin;
            // Acceptance only adds the invitation's server-stored authority. It
            // never removes an existing role or owner-granted private reference.
            foreach (var assignment in assignments)
            {
                var eid = assignment.ExecutiveId;
                var executive = assignment.Roles.Contains(WorkspaceRole.Executive);
                var editor = assignment.Roles.Contains(WorkspaceRole.Editor);
                var approver = assignment.Roles.Contains(WorkspaceRole.Approver);
                var grant = await db.ExecutiveGrants.SingleOrDefaultAsync(g =>
                    g.WorkspaceId == workspace.Id && g.ExecutiveId == eid && g.AccountId == account.Id, ct);
                if (grant is not null &&
                    (!executive || grant.Executive) && (!editor || grant.Editor) && (!approver || grant.Approver))
                    continue;
                if (grant is null)
                {
                    grant = new ExecutiveGrant { WorkspaceId = workspace.Id, ExecutiveId = eid, AccountId = account.Id };
                    db.ExecutiveGrants.Add(grant);
                }
                else grant.Version++;
                grant.Executive |= executive;
                grant.Editor |= editor;
                grant.Approver |= approver;
                changed = true;
                Audit(actor, workspace.Id, eid, "permission.roles.acceptedInvitation", "account", account.Id);
            }
            if (!created && changed) member.Version++;
            invitation.Status = "accepted";
            invitation.AcceptedByAccountId = account.Id;
            invitation.AcceptedAt = time.GetUtcNow();
            invitation.Version++;
            Audit(actor, workspace.Id, null, "invitation.accepted", "invitation", invitation.Id);
            if (created || changed)
                Audit(actor, workspace.Id, null, "membership.acceptedInvitation", "account", account.Id);
            return await WorkspaceDtoAsync(workspace, member, ct);
        }, ct);
    }

    private async Task<InvitationDto> InvitationDtoAsync(Invitation invitation, CancellationToken ct) =>
        ToInvitationDto(invitation, await InvitationScopesAsync(invitation, ct));

    private async Task<ScopedRoleGrantRequest[]> InvitationScopesAsync(Invitation invitation, CancellationToken ct)
    {
        var stored = await db.InvitationExecutives.Where(i =>
                i.WorkspaceId == invitation.WorkspaceId && i.InvitationId == invitation.Id)
            .OrderBy(i => i.ExecutiveId).ToArrayAsync(ct);
        return stored.Select(s => new ScopedRoleGrantRequest(s.ExecutiveId, ScopedRoles(s.Executive, s.Editor, s.Approver))).ToArray();
    }

    private InvitationDto ToInvitationDto(Invitation i, IReadOnlyList<ScopedRoleGrantRequest> scopes) =>
        new(i.Id, i.Email, (i.Admin ? new[] { WorkspaceRole.Admin } : []).Concat(scopes.SelectMany(s => s.Roles)).Distinct().Order().ToArray(),
            scopes.Select(s => s.ExecutiveId).Order().ToArray(), i.ExpiresAt,
            i.Status == "pending" && i.ExpiresAt <= time.GetUtcNow() ? "expired" : i.Status, i.Version)
        {
            ScopedGrants = scopes
        };
}

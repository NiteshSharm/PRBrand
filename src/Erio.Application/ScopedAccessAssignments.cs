using Erio.Application.Persistence;
using Erio.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

public sealed partial class EditorialService
{
    private static ScopedRoleGrantRequest[] AssignmentScopes(
        IReadOnlyList<WorkspaceRole>? roles, IReadOnlyList<Guid>? ids,
        IReadOnlyList<ScopedRoleGrantRequest>? scoped, bool allowEmpty)
    {
        if (scoped is null)
        {
            ValidateAssignment(roles, ids, allowEmpty);
            return ids!.Select(id => new ScopedRoleGrantRequest(id, roles!.Where(r => r != WorkspaceRole.Admin).ToArray())).ToArray();
        }
        if (roles is null || roles.Count > 1 || roles.Any(r => r != WorkspaceRole.Admin) || ids is null || ids.Count != 0)
            throw EditorialException.Invalid("scopedGrants requires admin-only top-level roles (or none) and empty executiveIds; do not mix assignment formats.");
        if (scoped.Count > 100 || scoped.Any(s => s is null || s.ExecutiveId == Guid.Empty) ||
            scoped.Select(s => s.ExecutiveId).Distinct().Count() != scoped.Count)
            throw EditorialException.Invalid("scopedGrants must contain at most 100 distinct, nonempty executive IDs.");
        foreach (var scope in scoped)
            if (scope.Roles is null || scope.Roles.Count is < 1 or > 3 ||
                scope.Roles.Distinct().Count() != scope.Roles.Count ||
                scope.Roles.Any(r => !Enum.IsDefined(r) || r == WorkspaceRole.Admin))
                throw EditorialException.Invalid("Each scoped grant needs distinct executive, editor, or approver roles; omit a scope to clear its delegated roles.");
        if (!allowEmpty && roles.Count == 0 && scoped.Count == 0)
            throw EditorialException.Invalid("An invitation must grant an admin role or at least one scoped role.");
        return scoped.Select(s => new ScopedRoleGrantRequest(s.ExecutiveId, s.Roles.Order().ToArray())).OrderBy(s => s.ExecutiveId).ToArray();
    }

    private async Task ValidateScopesAsync(Guid w, Guid account, IReadOnlyList<ScopedRoleGrantRequest> scopes, CancellationToken ct)
    {
        var ids = scopes.Select(s => s.ExecutiveId).ToArray();
        var executives = await db.Executives.Where(e => e.WorkspaceId == w && ids.Contains(e.Id)).ToArrayAsync(ct);
        if (executives.Length != ids.Length) throw EditorialException.Missing();
        if (scopes.Any(s => s.Roles.Contains(WorkspaceRole.Executive) &&
                executives.Single(e => e.Id == s.ExecutiveId).OwnerAccountId != account))
            throw EditorialException.Invalid("The executive role can be assigned only to executives owned by this account.");
    }

    private static void RequireSafeLegacyAssignment(IEnumerable<ExecutiveGrant> grants)
    {
        // Include private-only scopes: a legacy union would otherwise add public
        // roles to the owner's independently granted private-reference scope.
        var signatures = grants.Where(g => g.Executive || g.Editor || g.Approver || g.InternalReference)
            .Select(g => (g.Executive, g.Editor, g.Approver)).Distinct().Take(2).Count();
        if (signatures > 1)
            throw EditorialException.Conflict("scopedGrantsRequired", "This member has different roles per executive. Refresh and use explicit scopedGrants; legacy role summaries are not writable assignments.");
    }

    private static WorkspaceRole[] ScopedRoles(bool executive, bool editor, bool approver)
    {
        var roles = new List<WorkspaceRole>();
        if (executive) roles.Add(WorkspaceRole.Executive);
        if (editor) roles.Add(WorkspaceRole.Editor);
        if (approver) roles.Add(WorkspaceRole.Approver);
        return roles.ToArray();
    }

    private static ScopedRoleGrantDto[] ScopedGrants(IEnumerable<ExecutiveGrant> grants) =>
        grants.Where(g => g.Executive || g.Editor || g.Approver || g.InternalReference).OrderBy(g => g.ExecutiveId)
            .Select(g => new ScopedRoleGrantDto(g.ExecutiveId, ScopedRoles(g.Executive, g.Editor, g.Approver), g.InternalReference)).ToArray();
}

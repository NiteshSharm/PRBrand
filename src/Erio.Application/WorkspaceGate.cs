using System.Data;
using Erio.Application.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

public enum Capability { Scope, Admin, Private, Knowledge, Clear, Draft, Approve, Review }

public sealed record AuthorizedScope(Guid ActorId, Workspace Workspace, Membership Membership, ExecutiveGrant? Grant)
{
    public bool Private => Grant is { Executive: true } or { InternalReference: true };
}

// All resource reads and writes take the same gate. A revocation that commits first
// cannot race a later text response, approval, export, or idempotent replay.
public sealed class WorkspaceGate(EditorialDbContext db)
{
    public async Task<T> RunAsync<T>(
        Guid actor, Guid workspaceId, Guid? executiveId, Capability capability,
        Func<AuthorizedScope, Task<T>> action, CancellationToken ct = default)
        => await RunInvitationAsync(actor, workspaceId, async (workspace, _) =>
        {
            var member = await db.Memberships.SingleOrDefaultAsync(
                x => x.WorkspaceId == workspaceId && x.AccountId == actor && x.Active, ct);
            if (member is null) throw EditorialException.Missing();
            ExecutiveGrant? grant = null;
            if (executiveId is { } eid)
            {
                var executive = await db.Executives.SingleOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.Id == eid, ct);
                grant = await db.ExecutiveGrants.SingleOrDefaultAsync(
                    x => x.WorkspaceId == workspaceId && x.ExecutiveId == eid && x.AccountId == actor, ct);
                if (executive is null || grant is null ||
                    !(grant.Executive || grant.Editor || grant.Approver || grant.InternalReference) ||
                    (grant.Executive && executive.OwnerAccountId != actor))
                    throw EditorialException.Missing();
            }
            var allowed = capability switch
            {
                Capability.Scope => true,
                Capability.Admin => member.Admin,
                Capability.Private => grant is { Executive: true } or { InternalReference: true },
                Capability.Knowledge or Capability.Clear => grant is { Executive: true },
                Capability.Draft => grant is { Editor: true },
                Capability.Approve => grant is { Approver: true },
                Capability.Review => grant is { Editor: true } or { Approver: true },
                _ => false
            };
            if (!allowed) throw EditorialException.Denied();
            return await action(new(actor, workspace, member, grant));
        }, ct);

    // The only non-member workspace operation is token acceptance. It still
    // locks the workspace FIRST and rereads the active account inside that guard.
    // The caller must validate the stored invitation and verified recipient.
    internal async Task<T> RunInvitationAsync<T>(
        Guid actor, Guid workspaceId, Func<Workspace, Account, Task<T>> action, CancellationToken ct = default)
    {
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var workspace = await db.Workspaces
            .FromSqlInterpolated($"SELECT * FROM [Workspaces] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {workspaceId}")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
        var account = await db.Accounts.SingleOrDefaultAsync(x => x.Id == actor && x.Active, ct)
            ?? throw EditorialException.Missing();
        var result = await action(workspace, account);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }
}

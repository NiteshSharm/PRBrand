using System.Data;
using Erio.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application.Persistence;

// Called only by an explicitly local CLI or the real-SQL test fixture, never at API startup.
public static class DemoSeeder
{
    public static async Task SeedAsync(EditorialDbContext db, CancellationToken ct = default)
    {
        await using (var bootstrap = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct))
        {
            // A stable bootstrap lock makes repeated concurrent CLI invocations safe.
            await db.Database.ExecuteSqlRawAsync(
                "EXEC sp_getapplock @Resource = N'Erio.SyntheticBootstrap', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;", ct);
            if (!await db.Organizations.AnyAsync(x => x.Id == DemoIds.Organization, ct))
                db.Organizations.Add(new() { Id = DemoIds.Organization, Name = "Meridian Communications (synthetic)" });
            var accounts = new[]
            {
                new Account { Id = DemoIds.Owner, Name = "Avery Morgan", Email = "avery@example.invalid" },
                new Account { Id = DemoIds.Editor, Name = "Sam Rivera", Email = "sam@example.invalid" },
                new Account { Id = DemoIds.Approver, Name = "Quinn Taylor", Email = "quinn@example.invalid" },
                new Account { Id = DemoIds.Admin, Name = "Alex Brooks", Email = "alex@example.invalid" },
                new Account { Id = DemoIds.Outsider, Name = "Casey Chen", Email = "casey@example.invalid" }
            };
            foreach (var account in accounts)
                if (!await db.Accounts.AnyAsync(x => x.Id == account.Id, ct)) db.Accounts.Add(account);
            foreach (var pair in new[] { (DemoIds.Workspace, "Northstar Systems (synthetic)"), (DemoIds.OtherWorkspace, "Harbor Analytics (synthetic)") })
                if (!await db.Workspaces.AnyAsync(x => x.Id == pair.Item1, ct))
                    db.Workspaces.Add(new() { Id = pair.Item1, OrganizationId = DemoIds.Organization, Name = pair.Item2 });
            await db.SaveChangesAsync(ct);
            await bootstrap.CommitAsync(ct);
        }

        foreach (var w in new[] { DemoIds.Workspace, DemoIds.OtherWorkspace }.Order())
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            _ = await db.Workspaces.FromSqlInterpolated(
                $"SELECT * FROM [Workspaces] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {w}").SingleAsync(ct);
            var members = w == DemoIds.Workspace
                ? new[] { DemoIds.Owner, DemoIds.Editor, DemoIds.Approver, DemoIds.Admin }
                : new[] { DemoIds.Outsider };
            foreach (var account in members)
            {
                if (await db.Memberships.AnyAsync(x => x.WorkspaceId == w && x.AccountId == account, ct)) continue;
                db.Memberships.Add(new() { WorkspaceId = w, AccountId = account, Admin = account == DemoIds.Admin });
                AddAudit(db, w, account, "membership.created.synthetic", account);
            }
            var executives = w == DemoIds.Workspace
                ? new[]
                {
                    new Executive { Id = DemoIds.Executive, WorkspaceId = w, OwnerAccountId = DemoIds.Owner, Name = "Avery Morgan", Title = "CEO", Audience = "Technology leaders", Positioning = "Practical technology leadership", SensitiveTopics = "Private planning", Examples = "Private voice samples" },
                    new Executive { Id = DemoIds.OtherExecutive, WorkspaceId = w, OwnerAccountId = DemoIds.Owner, Name = "Jordan Ellis", Title = "CTO" }
                }
                : new[] { new Executive { Id = DemoIds.ForeignExecutive, WorkspaceId = w, OwnerAccountId = DemoIds.Outsider, Name = "Casey Chen", Title = "CEO" } };
            foreach (var executive in executives)
                if (!await db.Executives.AnyAsync(x => x.Id == executive.Id, ct)) db.Executives.Add(executive);
            var grants = w == DemoIds.Workspace
                ? new[]
                {
                    new ExecutiveGrant { WorkspaceId = w, ExecutiveId = DemoIds.Executive, AccountId = DemoIds.Owner, Executive = true, Editor = true, Approver = true },
                    new ExecutiveGrant { WorkspaceId = w, ExecutiveId = DemoIds.Executive, AccountId = DemoIds.Editor, Editor = true },
                    new ExecutiveGrant { WorkspaceId = w, ExecutiveId = DemoIds.Executive, AccountId = DemoIds.Approver, Approver = true }
                }
                : new[] { new ExecutiveGrant { WorkspaceId = w, ExecutiveId = DemoIds.ForeignExecutive, AccountId = DemoIds.Outsider, Executive = true, Editor = true, Approver = true } };
            foreach (var grant in grants)
            {
                if (await db.ExecutiveGrants.AnyAsync(x => x.WorkspaceId == w && x.ExecutiveId == grant.ExecutiveId && x.AccountId == grant.AccountId, ct)) continue;
                db.ExecutiveGrants.Add(grant);
                AddAudit(db, w, grant.AccountId, "permission.granted.synthetic", grant.ExecutiveId);
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
    }

    private static void AddAudit(EditorialDbContext db, Guid w, Guid actor, string action, Guid resource) =>
        db.AuditEvents.Add(new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = w,
            ActorId = actor,
            Action = action,
            ResourceType = "syntheticFixture",
            ResourceId = resource,
            At = DateTimeOffset.UtcNow,
            CorrelationId = "explicit-local-seed"
        });
}

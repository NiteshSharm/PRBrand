using Microsoft.EntityFrameworkCore;

namespace Erio.Application.Persistence;

public sealed partial class EditorialDbContext(DbContextOptions<EditorialDbContext> options) : DbContext(options)
{
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<Workspace> Workspaces => Set<Workspace>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<Executive> Executives => Set<Executive>();
    public DbSet<ExecutiveGrant> ExecutiveGrants => Set<ExecutiveGrant>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<InvitationExecutive> InvitationExecutives => Set<InvitationExecutive>();
    public DbSet<Insight> Insights => Set<Insight>();
    public DbSet<Excerpt> Excerpts => Set<Excerpt>();
    public DbSet<ClearanceEvent> ClearanceEvents => Set<ClearanceEvent>();
    public DbSet<Signal> Signals => Set<Signal>();
    public DbSet<Draft> Drafts => Set<Draft>();
    public DbSet<DraftVersion> DraftVersions => Set<DraftVersion>();
    public DbSet<DraftEvidence> DraftEvidence => Set<DraftEvidence>();
    public DbSet<Approval> Approvals => Set<Approval>();
    public DbSet<ExportReceipt> ExportReceipts => Set<ExportReceipt>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Account>().HasKey(x => x.Id);
        b.Entity<Account>().Property(x => x.Name).HasMaxLength(200);
        b.Entity<Account>().Property(x => x.Email).HasMaxLength(320);
        b.Entity<Account>().Property(x => x.OidcIssuer).HasMaxLength(400);
        b.Entity<Account>().Property(x => x.OidcSubject).HasMaxLength(200);
        // SQL string equality (even BIN2) pads trailing spaces. Identity lookup
        // instead uses an exact length-prefixed UTF-16 tuple hash, persisted for
        // existing rows as well as future inserts. No email-based identity key.
        b.Entity<Account>().Property(x => x.OidcIdentityKey).HasColumnType("binary(32)").HasComputedColumnSql(
            "CASE WHEN [OidcIssuer] IS NOT NULL AND [OidcSubject] IS NOT NULL THEN " +
            "CONVERT(binary(32), HASHBYTES('SHA2_256', CONVERT(binary(4), DATALENGTH([OidcIssuer])) + " +
            "CONVERT(varbinary(max), [OidcIssuer]) + CONVERT(binary(4), DATALENGTH([OidcSubject])) + " +
            "CONVERT(varbinary(max), [OidcSubject]))) END", stored: true);
        b.Entity<Account>().HasIndex(x => x.OidcIdentityKey).IsUnique()
            .HasFilter("[OidcIssuer] IS NOT NULL AND [OidcSubject] IS NOT NULL");
        b.Entity<Account>().ToTable(t =>
        {
            t.HasCheckConstraint("CK_Account_OidcPair",
                "([OidcIssuer] IS NULL AND [OidcSubject] IS NULL) OR ([OidcIssuer] IS NOT NULL AND [OidcSubject] IS NOT NULL)");
            t.HasCheckConstraint("CK_Account_VerifiedEmail", "[EmailVerified] = 0 OR LEN([Email]) > 0");
        });
        b.Entity<Organization>().Property(x => x.Name).HasMaxLength(200);
        b.Entity<Organization>().HasOne<Account>().WithMany().HasForeignKey(x => x.OwnerAccountId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<Workspace>().HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<Workspace>().Property(x => x.Name).HasMaxLength(200);
        b.Entity<Membership>().HasKey(x => new { x.WorkspaceId, x.AccountId });
        b.Entity<Membership>().Property(x => x.InvitationFloor).HasDefaultValue(0);
        b.Entity<Membership>().ToTable(t => t.HasCheckConstraint("CK_Membership_InvitationFloor", "[InvitationFloor] >= 0"));
        b.Entity<Membership>().HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<Membership>().HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<Executive>().HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        b.Entity<Executive>().HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<Executive>().HasOne<Account>().WithMany().HasForeignKey(x => x.OwnerAccountId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<Executive>().HasOne<Membership>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.OwnerAccountId }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<Executive>().Property(x => x.Name).HasMaxLength(200);
        b.Entity<Executive>().Property(x => x.Title).HasMaxLength(300);
        b.Entity<ExecutiveGrant>().HasKey(x => new { x.WorkspaceId, x.ExecutiveId, x.AccountId });
        b.Entity<ExecutiveGrant>().HasOne<Membership>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.AccountId }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ExecutiveGrant>().HasOne<Executive>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.ExecutiveId }).HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<Invitation>().HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        b.Entity<Invitation>().HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<Invitation>().HasOne<Account>().WithMany().HasForeignKey(x => x.AcceptedByAccountId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<Invitation>().Property(x => x.Email).HasMaxLength(320);
        b.Entity<Invitation>().Property(x => x.NormalizedEmail).HasMaxLength(320).UseCollation("Latin1_General_100_BIN2");
        b.Entity<Invitation>().Property(x => x.TokenHash).HasMaxLength(64).IsFixedLength();
        b.Entity<Invitation>().Property(x => x.Status).HasMaxLength(20);
        b.Entity<Invitation>().Property(x => x.IssuedWorkspaceVersion).HasDefaultValue(0);
        b.Entity<Invitation>().HasIndex(x => x.TokenHash).IsUnique();
        b.Entity<Invitation>().HasIndex(x => new { x.WorkspaceId, x.NormalizedEmail }).IsUnique().HasFilter("[Status] = N'pending'");
        b.Entity<Invitation>().ToTable(t =>
        {
            t.HasCheckConstraint("CK_Invitation_Status", "[Status] IN (N'pending', N'accepted', N'revoked')");
            t.HasCheckConstraint("CK_Invitation_IssuedWorkspaceVersion", "[IssuedWorkspaceVersion] >= 0");
            t.HasCheckConstraint("CK_Invitation_Acceptance",
                "([Status] = N'accepted' AND [AcceptedByAccountId] IS NOT NULL AND [AcceptedAt] IS NOT NULL) OR " +
                "([Status] <> N'accepted' AND [AcceptedByAccountId] IS NULL AND [AcceptedAt] IS NULL)");
            t.HasCheckConstraint("CK_Invitation_Expiry",
                "[ExpiresAt] >= DATEADD(hour, 1, [CreatedAt]) AND [ExpiresAt] <= DATEADD(day, 7, [CreatedAt])");
            t.HasCheckConstraint("CK_Invitation_Roles", "[Admin] = 1 OR [Executive] = 1 OR [Editor] = 1 OR [Approver] = 1");
        });
        b.Entity<InvitationExecutive>().HasKey(x => new { x.WorkspaceId, x.InvitationId, x.ExecutiveId });
        b.Entity<InvitationExecutive>().ToTable(t => t.HasCheckConstraint(
            "CK_InvitationExecutive_Roles", "[Executive] = 1 OR [Editor] = 1 OR [Approver] = 1"));
        b.Entity<InvitationExecutive>().HasOne<Invitation>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.InvitationId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<InvitationExecutive>().HasOne<Executive>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.ExecutiveId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        Scoped<Insight>(b);
        Scoped<Excerpt>(b);
        Scoped<Signal>(b);
        Scoped<Draft>(b);
        b.Entity<Insight>().HasAlternateKey(x => new { x.WorkspaceId, x.ExecutiveId, x.Id });
        b.Entity<Insight>().Property(x => x.Status).HasMaxLength(30);
        b.Entity<Excerpt>().HasOne<Insight>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.ExecutiveId, x.InsightId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.ExecutiveId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<Excerpt>().HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        b.Entity<ClearanceEvent>().HasOne<Excerpt>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.ExcerptId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ClearanceEvent>().Property(x => x.Action).HasMaxLength(40);
        b.Entity<ClearanceEvent>().Property(x => x.Reason).HasMaxLength(1000);
        b.Entity<Draft>().HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        b.Entity<Draft>().Property(x => x.Title).HasMaxLength(300);
        b.Entity<DraftVersion>().HasAlternateKey(x => new { x.WorkspaceId, x.DraftId, x.Id });
        b.Entity<DraftVersion>().HasOne<Draft>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.DraftId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<DraftVersion>().HasIndex(x => new { x.DraftId, x.Number }).IsUnique();
        b.Entity<DraftVersion>().Property(x => x.ContentHash).HasMaxLength(64).IsFixedLength();
        b.Entity<DraftVersion>().Property(x => x.Provider).HasMaxLength(80);
        b.Entity<DraftVersion>().Property(x => x.PromptVersion).HasMaxLength(80);
        b.Entity<DraftVersion>().Property(x => x.RevisionInstruction).HasMaxLength(1000);
        b.Entity<DraftEvidence>().HasKey(x => new { x.VersionId, x.SourceId });
        b.Entity<DraftEvidence>().HasOne<DraftVersion>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.DraftId, x.VersionId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.DraftId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<DraftEvidence>().HasIndex(x => new { x.WorkspaceId, x.ExecutiveId, x.SourceId });
        b.Entity<DraftEvidence>().Property(x => x.Kind).HasMaxLength(20);
        b.Entity<Approval>().HasOne<DraftVersion>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.DraftId, x.VersionId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.DraftId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<Approval>().HasIndex(x => new { x.DraftId, x.VersionId });
        b.Entity<Approval>().HasAlternateKey(x => new { x.WorkspaceId, x.DraftId, x.VersionId, x.Id });
        b.Entity<Approval>().HasOne<Account>().WithMany().HasForeignKey(x => x.ApproverId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<Approval>().Property(x => x.ContentHash).HasMaxLength(64).IsFixedLength();
        b.Entity<Approval>().Property(x => x.ApproverName).HasMaxLength(200);
        b.Entity<ExportReceipt>().HasOne<Approval>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.DraftId, x.VersionId, x.ApprovalId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.DraftId, x.VersionId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ExportReceipt>().HasIndex(x => new { x.WorkspaceId, x.IdempotencyKey }).IsUnique();
        b.Entity<ExportReceipt>().Property(x => x.RequestFingerprint).HasMaxLength(64).IsFixedLength();
        b.Entity<ExportReceipt>().Property(x => x.BodyHash).HasMaxLength(64).IsFixedLength();
        b.Entity<AuditEvent>().HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<AuditEvent>().HasIndex(x => new { x.WorkspaceId, x.At });
        b.Entity<AuditEvent>().Property(x => x.SubjectAccountId);
        b.Entity<AuditEvent>().Property(x => x.Action).HasMaxLength(100);
        b.Entity<AuditEvent>().Property(x => x.ResourceType).HasMaxLength(60);
        b.Entity<AuditEvent>().Property(x => x.CorrelationId).HasMaxLength(100);

        foreach (var type in new[] { typeof(Organization), typeof(Workspace), typeof(Membership), typeof(Executive), typeof(ExecutiveGrant), typeof(Invitation), typeof(Insight), typeof(Excerpt), typeof(Signal), typeof(Draft) })
        {
            b.Entity(type).Property<int>("Version").IsConcurrencyToken();
            b.Entity(type).ToTable(t => t.HasCheckConstraint($"CK_{type.Name}_Version", "[Version] > 0"));
        }
        b.Entity<DraftVersion>().ToTable(t => t.HasCheckConstraint("CK_DraftVersion_Number", "[Number] > 0"));
        ConfigureCaptureAndJobs(b);
        ConfigureIntelligenceAndOperations(b);
        ConfigureChief(b);
        ConfigureChiefPlanning(b);
        ConfigureChiefGoogle(b);
    }

    private static void Scoped<T>(ModelBuilder b) where T : class
    {
        b.Entity<T>().HasOne<Executive>().WithMany().HasForeignKey("WorkspaceId", "ExecutiveId")
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<T>().HasIndex("WorkspaceId", "ExecutiveId");
    }

    private void ValidateImmutability()
    {
        if (ChangeTracker.Entries().Any(e =>
                e.State is EntityState.Modified or EntityState.Deleted &&
                e.Entity is DraftVersion or Approval or ExportReceipt or ClearanceEvent or AuditEvent))
            throw new InvalidOperationException("Immutable records cannot be modified.");
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ValidateImmutability();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ValidateImmutability();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }
}

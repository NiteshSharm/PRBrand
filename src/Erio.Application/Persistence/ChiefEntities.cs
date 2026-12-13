using Microsoft.EntityFrameworkCore;

namespace Erio.Application.Persistence;

public sealed class ChiefConversation
{
    public Guid Id { get; set; }
    public Guid OwnerAccountId { get; set; }
    public int Version { get; set; } = 1;
    public string Status { get; set; } = "open";
    public bool AiProcessingConsent { get; set; }
    public string? Question { get; set; }
    public int CurrentProposalRevision { get; set; }
    public string Planner { get; set; } = "";
    public string PromptVersion { get; set; } = "chief-v1";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class ChiefTurn
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public int Number { get; set; }
    public string Role { get; set; } = "user";
    public string Text { get; set; } = "";
    public Guid? IdempotencyKey { get; set; }
    public string? RequestHash { get; set; }
    public DateTimeOffset At { get; set; }
}

public sealed class ChiefProposal
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public int Revision { get; set; }
    public string Json { get; set; } = "";
    public DateTimeOffset At { get; set; }
}

public sealed class ChiefGoal
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ProjectId { get; set; }
    public string Text { get; set; } = "";
}

public sealed class ChiefProject
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid SourceConversationId { get; set; }
    public Guid CreatedByAccountId { get; set; }
    public string Title { get; set; } = "";
    public string Outcome { get; set; } = "";
    public DateTimeOffset? DueAtUtc { get; set; }
    public string DueBasis { get; set; } = "unset";
    public string PriorityReason { get; set; } = "";
    public string Status { get; set; } = "active";
    public int Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class ChiefPlanVersion
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ProjectId { get; set; }
    public int Number { get; set; }
    public string FirstDayPlan { get; set; } = "";
    public string ContextJson { get; set; } = "[]";
    public DateTimeOffset At { get; set; }
}

public sealed class ChiefAssignment
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid? OwnerAccountId { get; set; }
    public string Title { get; set; } = "";
    public string ExpectedOutcome { get; set; } = "";
    public int TimeLimitMinutes { get; set; }
    public string Status { get; set; } = "planned";
    public string? Result { get; set; }
    public int Version { get; set; } = 1;
    public Guid? ClaimKey { get; set; }
    public string? ClaimRequestHash { get; set; }
    public Guid? CreatedByAccountId { get; set; }
    public Guid? CreationKey { get; set; }
    public string? CreationRequestHash { get; set; }
    public string? ReviewNote { get; set; }
    public Guid? ReviewedByAccountId { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
}

public sealed class ChiefProjectGrant
{
    public Guid WorkspaceId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid AccountId { get; set; }
    public bool CanRead { get; set; }
    public bool CanManage { get; set; }
    public bool CanExecute { get; set; }
    public bool Revoked { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class ChiefDecision
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ProjectId { get; set; }
    public string Question { get; set; } = "";
    public string OptionsJson { get; set; } = "[]";
    public string Status { get; set; } = "open";
    public int Version { get; set; } = 1;
    public string? ResolvedOptionId { get; set; }
    public Guid? ResolvedByAccountId { get; set; }
    public Guid? ResolutionKey { get; set; }
    public string? ResolutionHash { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
}

public sealed class ChiefCommitReceipt
{
    public Guid ConversationId { get; set; }
    public Guid ActorId { get; set; }
    public Guid IdempotencyKey { get; set; }
    public string RequestHash { get; set; } = "";
    public string ResultJson { get; set; } = "";
    public DateTimeOffset At { get; set; }
}

public sealed class ChiefAccountAudit
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid? ConversationId { get; set; }
    public string Action { get; set; } = "";
    public DateTimeOffset At { get; set; }
}

public sealed class ChiefSource
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public Guid OwnerAccountId { get; set; }
    public Guid IdempotencyKey { get; set; }
    public string RequestHash { get; set; } = "";
    public string FileName { get; set; } = "";
    public string MediaType { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public string Origin { get; set; } = "upload";
    public string? ProviderResourceId { get; set; }
    public string ExtractedText { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class ChiefProjectSourcePassage
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid ConversationId { get; set; }
    public Guid SourceId { get; set; }
    public Guid CreatedByAccountId { get; set; }
    public Guid IdempotencyKey { get; set; }
    public string RequestHash { get; set; } = "";
    public string Text { get; set; } = "";
    public int StartOffset { get; set; }
    public int Length { get; set; }
    public string SourceSha256 { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class ChiefProjectWebsite
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid CreatedByAccountId { get; set; }
    public Guid IdempotencyKey { get; set; }
    public string RequestHash { get; set; } = "";
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Publisher { get; set; } = "";
    public string WarningsJson { get; set; } = "[]";
    public string Status { get; set; } = "fetching";
    public string? ErrorCode { get; set; }
    public int Version { get; set; } = 1;
    public Guid? ReviewKey { get; set; }
    public bool? ReviewAccepted { get; set; }
    public DateTimeOffset RequestedAt { get; set; }
    public DateTimeOffset? FetchedAt { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
}

public sealed class ChiefResearchRun
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid RequestedByAccountId { get; set; }
    public Guid IdempotencyKey { get; set; }
    public string RequestHash { get; set; } = "";
    public string Question { get; set; } = "";
    public int TimeLimitMinutes { get; set; } = 10;
    public DateTimeOffset DeadlineAt { get; set; }
    public string Status { get; set; } = "queued";
    public int Version { get; set; } = 1;
    public int Attempts { get; set; }
    public int? GrantedMembershipVersion { get; set; }
    public int? GrantedExecutionVersion { get; set; }
    public Guid? RetryKey { get; set; }
    public int? RetryExpectedVersion { get; set; }
    public bool RetryAllowed { get; set; }
    public Guid? CancelKey { get; set; }
    public int? CancelExpectedVersion { get; set; }
    public Guid? CancelledByAccountId { get; set; }
    public string? ArtifactJson { get; set; }
    public string ReviewStatus { get; set; } = "pending";
    public Guid? ReviewKey { get; set; }
    public int? ReviewExpectedVersion { get; set; }
    public bool? ReviewAccepted { get; set; }
    public Guid? ReviewedByAccountId { get; set; }
    public DateTimeOffset RequestedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public string? ErrorCode { get; set; }
}

public sealed class ChiefResearchRunSource
{
    public Guid RunId { get; set; }
    public Guid WebsiteId { get; set; }
    public int WebsiteVersion { get; set; }
    public string? SnapshotUrl { get; set; }
    public string? SnapshotTitle { get; set; }
    public string? SnapshotPublisher { get; set; }
    public string? SnapshotSummary { get; set; }
    public string? SnapshotHash { get; set; }
    public string Status { get; set; } = "pending";
    public string Claim { get; set; } = "";
    public string SupportingText { get; set; } = "";
    public string? ErrorCode { get; set; }
}

public sealed class ChiefDiscoveryRun
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid RequestedByAccountId { get; set; }
    public Guid IdempotencyKey { get; set; }
    public string RequestHash { get; set; } = "";
    public string Query { get; set; } = "";
    public int MaxCandidates { get; set; }
    public string Status { get; set; } = "queued";
    public int Version { get; set; } = 1;
    public int Attempts { get; set; }
    public int MembershipVersion { get; set; }
    public int GrantVersion { get; set; }
    public string CandidatesJson { get; set; } = "[]";
    public Guid? FundingSourceRunId { get; set; }
    public int? FundingSourceVersion { get; set; }
    public string? FundingInputJson { get; set; }
    public string? FundingFindingsJson { get; set; }
    public string? ErrorCode { get; set; }
    public DateTimeOffset RequestedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
}

public sealed class ChiefScoutRun
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid RequestedByAccountId { get; set; }
    public Guid IdempotencyKey { get; set; }
    public string RequestHash { get; set; } = "";
    public string TargetName { get; set; } = "";
    public string SeedUrl { get; set; } = "";
    public string Host { get; set; } = "";
    public int MaxPages { get; set; }
    public string Status { get; set; } = "queued";
    public int Version { get; set; } = 1;
    public int Attempts { get; set; }
    public int MembershipVersion { get; set; }
    public int GrantVersion { get; set; }
    public string? ErrorCode { get; set; }
    public DateTimeOffset RequestedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
}

public sealed class ChiefScoutPage
{
    public Guid Id { get; set; }
    public Guid RunId { get; set; }
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public string ContactLinksJson { get; set; } = "[]";
    public string Status { get; set; } = "pendingReview";
    public int Version { get; set; } = 1;
    public string? ErrorCode { get; set; }
    public DateTimeOffset? FetchedAt { get; set; }
    public Guid? ReviewedByAccountId { get; set; }
    public Guid? ReviewKey { get; set; }
    public bool? ReviewAccepted { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
}

public sealed class ChiefWebsiteWatch
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid WebsiteId { get; set; }
    public int WebsiteVersion { get; set; }
    public Guid CreatedByAccountId { get; set; }
    public Guid IdempotencyKey { get; set; }
    public string RequestHash { get; set; } = "";
    public int FrequencyMinutes { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public string Status { get; set; } = "active";
    public int Version { get; set; } = 1;
    public DateTimeOffset? NextCheckAt { get; set; }
    public DateTimeOffset? LastCheckAt { get; set; }
    public string? LastErrorCode { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class ChiefWebsiteWatchCheck
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid WatchId { get; set; }
    public int WebsiteVersion { get; set; }
    public DateTimeOffset SlotAt { get; set; }
    public string Status { get; set; } = "fetching";
    public int Version { get; set; } = 1;
    public int Attempts { get; set; } = 1;
    public Guid FetchToken { get; set; }
    public DateTimeOffset LeaseUntil { get; set; }
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Publisher { get; set; } = "";
    public string WarningsJson { get; set; } = "[]";
    public string ContentDigest { get; set; } = "";
    public string? ErrorCode { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public Guid? ReviewKey { get; set; }
    public int? ReviewExpectedVersion { get; set; }
    public int? ReviewExpectedWebsiteVersion { get; set; }
    public bool? ReviewAccepted { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
}

public sealed class ChiefConversationWebsite
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public Guid OwnerAccountId { get; set; }
    public Guid IdempotencyKey { get; set; }
    public string RequestHash { get; set; } = "";
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string WarningsJson { get; set; } = "[]";
    public string Status { get; set; } = "fetching";
    public string? ErrorCode { get; set; }
    public Guid? SourceId { get; set; }
    public Guid? ReviewKey { get; set; }
    public bool? ReviewAccepted { get; set; }
    public int Version { get; set; } = 1;
    public DateTimeOffset RequestedAt { get; set; }
}

public sealed partial class EditorialDbContext
{
    public DbSet<ChiefConversation> ChiefConversations => Set<ChiefConversation>();
    public DbSet<ChiefTurn> ChiefTurns => Set<ChiefTurn>();
    public DbSet<ChiefProposal> ChiefProposals => Set<ChiefProposal>();
    public DbSet<ChiefGoal> ChiefGoals => Set<ChiefGoal>();
    public DbSet<ChiefProject> ChiefProjects => Set<ChiefProject>();
    public DbSet<ChiefPlanVersion> ChiefPlanVersions => Set<ChiefPlanVersion>();
    public DbSet<ChiefAssignment> ChiefAssignments => Set<ChiefAssignment>();
    public DbSet<ChiefProjectGrant> ChiefProjectGrants => Set<ChiefProjectGrant>();
    public DbSet<ChiefDecision> ChiefDecisions => Set<ChiefDecision>();
    public DbSet<ChiefCommitReceipt> ChiefCommitReceipts => Set<ChiefCommitReceipt>();
    public DbSet<ChiefAccountAudit> ChiefAccountAudits => Set<ChiefAccountAudit>();
    public DbSet<ChiefSource> ChiefSources => Set<ChiefSource>();
    public DbSet<ChiefProjectSourcePassage> ChiefProjectSourcePassages => Set<ChiefProjectSourcePassage>();
    public DbSet<ChiefProjectWebsite> ChiefProjectWebsites => Set<ChiefProjectWebsite>();
    public DbSet<ChiefResearchRun> ChiefResearchRuns => Set<ChiefResearchRun>();
    public DbSet<ChiefResearchRunSource> ChiefResearchRunSources => Set<ChiefResearchRunSource>();
    public DbSet<ChiefDiscoveryRun> ChiefDiscoveryRuns => Set<ChiefDiscoveryRun>();
    public DbSet<ChiefScoutRun> ChiefScoutRuns => Set<ChiefScoutRun>();
    public DbSet<ChiefScoutPage> ChiefScoutPages => Set<ChiefScoutPage>();
    public DbSet<ChiefWebsiteWatch> ChiefWebsiteWatches => Set<ChiefWebsiteWatch>();
    public DbSet<ChiefWebsiteWatchCheck> ChiefWebsiteWatchChecks => Set<ChiefWebsiteWatchCheck>();
    public DbSet<ChiefConversationWebsite> ChiefConversationWebsites => Set<ChiefConversationWebsite>();

    private static void ConfigureChief(ModelBuilder b)
    {
        b.Entity<ChiefConversation>().HasKey(x => x.Id);
        b.Entity<ChiefConversation>().HasOne<Account>().WithMany().HasForeignKey(x => x.OwnerAccountId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefConversation>().Property(x => x.Status).HasMaxLength(24);
        b.Entity<ChiefConversation>().Property(x => x.Question).HasMaxLength(1000);
        b.Entity<ChiefConversation>().Property(x => x.Planner).HasMaxLength(80);
        b.Entity<ChiefConversation>().Property(x => x.PromptVersion).HasMaxLength(80);
        b.Entity<ChiefConversation>().Property(x => x.Version).IsConcurrencyToken();
        b.Entity<ChiefConversation>().HasIndex(x => new { x.OwnerAccountId, x.UpdatedAt });
        b.Entity<ChiefTurn>().HasOne<ChiefConversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefTurn>().HasIndex(x => new { x.ConversationId, x.Number }).IsUnique();
        b.Entity<ChiefTurn>().HasIndex(x => new { x.ConversationId, x.IdempotencyKey }).IsUnique()
            .HasFilter("[IdempotencyKey] IS NOT NULL");
        b.Entity<ChiefTurn>().Property(x => x.RequestHash).HasMaxLength(64).IsFixedLength();
        b.Entity<ChiefTurn>().Property(x => x.Role).HasMaxLength(16);
        b.Entity<ChiefProposal>().HasOne<ChiefConversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefProposal>().HasIndex(x => new { x.ConversationId, x.Revision }).IsUnique();
        b.Entity<ChiefProject>().HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        b.Entity<ChiefProject>().HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefProject>().HasOne<ChiefConversation>().WithMany().HasForeignKey(x => x.SourceConversationId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefProject>().HasOne<Account>().WithMany().HasForeignKey(x => x.CreatedByAccountId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefProject>().Property(x => x.Title).HasMaxLength(200);
        b.Entity<ChiefProject>().Property(x => x.Outcome).HasMaxLength(1000);
        b.Entity<ChiefProject>().Property(x => x.DueBasis).HasMaxLength(20).HasDefaultValue("unset");
        b.Entity<ChiefProject>().Property(x => x.PriorityReason).HasMaxLength(300).HasDefaultValue("");
        b.Entity<ChiefProject>().Property(x => x.Status).HasMaxLength(24);
        b.Entity<ChiefProject>().Property(x => x.Version).IsConcurrencyToken();
        b.Entity<ChiefGoal>().HasOne<ChiefProject>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.ProjectId }).HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefGoal>().HasIndex(x => new { x.WorkspaceId, x.ProjectId }).IsUnique();
        b.Entity<ChiefGoal>().Property(x => x.Text).HasMaxLength(1000);
        b.Entity<ChiefPlanVersion>().HasOne<ChiefProject>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.ProjectId }).HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefPlanVersion>().HasIndex(x => new { x.WorkspaceId, x.ProjectId, x.Number }).IsUnique();
        b.Entity<ChiefPlanVersion>().Property(x => x.FirstDayPlan).HasMaxLength(3000);
        b.Entity<ChiefAssignment>().HasOne<ChiefProject>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.ProjectId }).HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefAssignment>().HasOne<Membership>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.OwnerAccountId }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefAssignment>().Property(x => x.Title).HasMaxLength(200);
        b.Entity<ChiefAssignment>().Property(x => x.ExpectedOutcome).HasMaxLength(1000);
        b.Entity<ChiefAssignment>().Property(x => x.Result).HasMaxLength(4000);
        b.Entity<ChiefAssignment>().Property(x => x.Status).HasMaxLength(24);
        b.Entity<ChiefAssignment>().Property(x => x.Version).IsConcurrencyToken();
        b.Entity<ChiefAssignment>().Property(x => x.ClaimRequestHash).HasMaxLength(64).IsFixedLength();
        b.Entity<ChiefAssignment>().HasIndex(x => new { x.CreatedByAccountId, x.CreationKey }).IsUnique()
            .HasFilter("[CreationKey] IS NOT NULL");
        b.Entity<ChiefAssignment>().Property(x => x.CreationRequestHash).HasMaxLength(64).IsFixedLength();
        b.Entity<ChiefAssignment>().Property(x => x.ReviewNote).HasMaxLength(1000);
        b.Entity<ChiefProjectGrant>().HasKey(x => new { x.WorkspaceId, x.ProjectId, x.AccountId });
        b.Entity<ChiefProjectGrant>().HasOne<ChiefProject>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.ProjectId }).HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefProjectGrant>().HasOne<Membership>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.AccountId }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefProjectGrant>().Property(x => x.Version).IsConcurrencyToken();
        b.Entity<ChiefDecision>().HasKey(x => x.Id);
        b.Entity<ChiefDecision>().HasOne<ChiefProject>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.ProjectId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefDecision>().HasOne<Account>().WithMany()
            .HasForeignKey(x => x.ResolvedByAccountId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefDecision>().HasIndex(x => new { x.WorkspaceId, x.ProjectId }).IsUnique();
        b.Entity<ChiefDecision>().Property(x => x.Question).HasMaxLength(300);
        b.Entity<ChiefDecision>().Property(x => x.Status).HasMaxLength(16);
        b.Entity<ChiefDecision>().Property(x => x.ResolvedOptionId).HasMaxLength(40);
        b.Entity<ChiefDecision>().Property(x => x.ResolutionHash).HasMaxLength(64).IsFixedLength();
        b.Entity<ChiefDecision>().Property(x => x.Version).IsConcurrencyToken();
        b.Entity<ChiefCommitReceipt>().HasKey(x => x.ConversationId);
        b.Entity<ChiefCommitReceipt>().HasOne<ChiefConversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefCommitReceipt>().HasOne<Account>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefCommitReceipt>().HasIndex(x => new { x.ActorId, x.IdempotencyKey }).IsUnique();
        b.Entity<ChiefCommitReceipt>().Property(x => x.RequestHash).HasMaxLength(64).IsFixedLength();
        b.Entity<ChiefAccountAudit>().HasKey(x => x.Id);
        b.Entity<ChiefAccountAudit>().HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefAccountAudit>().HasOne<ChiefConversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefAccountAudit>().Property(x => x.Action).HasMaxLength(80);
        b.Entity<ChiefAccountAudit>().HasIndex(x => new { x.AccountId, x.At });
        b.Entity<ChiefSource>().HasKey(x => x.Id);
        b.Entity<ChiefSource>().HasOne<ChiefConversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefSource>().HasOne<Account>().WithMany().HasForeignKey(x => x.OwnerAccountId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefSource>().HasIndex(x => new { x.OwnerAccountId, x.IdempotencyKey }).IsUnique();
        b.Entity<ChiefSource>().HasIndex(x => new { x.ConversationId, x.CreatedAt });
        b.Entity<ChiefSource>().Property(x => x.RequestHash).HasMaxLength(64).IsFixedLength();
        b.Entity<ChiefSource>().Property(x => x.Sha256).HasMaxLength(64).IsFixedLength();
        b.Entity<ChiefSource>().Property(x => x.FileName).HasMaxLength(200);
        b.Entity<ChiefSource>().Property(x => x.MediaType).HasMaxLength(120);
        b.Entity<ChiefSource>().Property(x => x.Origin).HasMaxLength(32);
        b.Entity<ChiefSource>().Property(x => x.ProviderResourceId).HasMaxLength(2000);
        b.Entity<ChiefSource>().Property(x => x.ExtractedText).HasMaxLength(20000);
        b.Entity<ChiefProjectSourcePassage>().HasKey(x => x.Id);
        b.Entity<ChiefProjectSourcePassage>().HasOne<ChiefProject>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.ProjectId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefProjectSourcePassage>().HasOne<ChiefSource>().WithMany()
            .HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefProjectSourcePassage>().HasOne<ChiefConversation>().WithMany()
            .HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefProjectSourcePassage>().HasOne<Account>().WithMany()
            .HasForeignKey(x => x.CreatedByAccountId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefProjectSourcePassage>().HasIndex(x => new { x.CreatedByAccountId, x.IdempotencyKey }).IsUnique();
        b.Entity<ChiefProjectSourcePassage>().HasIndex(x => new { x.WorkspaceId, x.ProjectId, x.DeletedAt });
        b.Entity<ChiefProjectSourcePassage>().HasIndex(x => new { x.SourceId, x.DeletedAt });
        b.Entity<ChiefProjectSourcePassage>().Property(x => x.Text).HasMaxLength(4000);
        b.Entity<ChiefProjectSourcePassage>().Property(x => x.RequestHash).HasMaxLength(64).IsFixedLength();
        b.Entity<ChiefProjectSourcePassage>().Property(x => x.SourceSha256).HasMaxLength(64).IsFixedLength();
        b.Entity<ChiefProjectWebsite>().HasKey(x => x.Id);
        b.Entity<ChiefProjectWebsite>().HasOne<ChiefProject>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.ProjectId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefProjectWebsite>().HasOne<Account>().WithMany()
            .HasForeignKey(x => x.CreatedByAccountId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefProjectWebsite>().HasIndex(x => new { x.CreatedByAccountId, x.IdempotencyKey }).IsUnique();
        b.Entity<ChiefProjectWebsite>().HasIndex(x => new { x.WorkspaceId, x.ProjectId, x.RequestedAt });
        b.Entity<ChiefProjectWebsite>().Property(x => x.RequestHash).HasMaxLength(64).IsFixedLength();
        b.Entity<ChiefProjectWebsite>().Property(x => x.Url).HasMaxLength(2000);
        b.Entity<ChiefProjectWebsite>().Property(x => x.Title).HasMaxLength(300);
        b.Entity<ChiefProjectWebsite>().Property(x => x.Summary).HasMaxLength(4000);
        b.Entity<ChiefProjectWebsite>().Property(x => x.Publisher).HasMaxLength(300);
        b.Entity<ChiefProjectWebsite>().Property(x => x.WarningsJson).HasMaxLength(1000);
        b.Entity<ChiefProjectWebsite>().Property(x => x.Status).HasMaxLength(24);
        b.Entity<ChiefProjectWebsite>().Property(x => x.ErrorCode).HasMaxLength(80);
        b.Entity<ChiefProjectWebsite>().Property(x => x.Version).IsConcurrencyToken();
        b.Entity<ChiefResearchRun>().HasKey(x => x.Id);
        b.Entity<ChiefResearchRun>().HasOne<ChiefProject>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.ProjectId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefResearchRun>().HasOne<Account>().WithMany()
            .HasForeignKey(x => x.RequestedByAccountId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefResearchRun>().HasIndex(x => new { x.RequestedByAccountId, x.IdempotencyKey }).IsUnique();
        b.Entity<ChiefResearchRun>().HasIndex(x => new { x.Status, x.RequestedAt });
        b.Entity<ChiefResearchRun>().Property(x => x.RequestHash).HasMaxLength(64).IsFixedLength();
        b.Entity<ChiefResearchRun>().Property(x => x.Question).HasMaxLength(500);
        b.Entity<ChiefResearchRun>().Property(x => x.Status).HasMaxLength(24);
        b.Entity<ChiefResearchRun>().Property(x => x.ReviewStatus).HasMaxLength(24);
        b.Entity<ChiefResearchRun>().Property(x => x.ErrorCode).HasMaxLength(80);
        b.Entity<ChiefResearchRun>().Property(x => x.Version).IsConcurrencyToken();
        b.Entity<ChiefResearchRunSource>().HasKey(x => new { x.RunId, x.WebsiteId });
        b.Entity<ChiefResearchRunSource>().HasOne<ChiefResearchRun>().WithMany()
            .HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefResearchRunSource>().HasOne<ChiefProjectWebsite>().WithMany()
            .HasForeignKey(x => x.WebsiteId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefResearchRunSource>().Property(x => x.Status).HasMaxLength(24);
        b.Entity<ChiefResearchRunSource>().Property(x => x.Claim).HasMaxLength(500);
        b.Entity<ChiefResearchRunSource>().Property(x => x.SupportingText).HasMaxLength(1000);
        b.Entity<ChiefResearchRunSource>().Property(x => x.ErrorCode).HasMaxLength(80);
        b.Entity<ChiefResearchRunSource>().Property(x => x.SnapshotUrl).HasMaxLength(2000);
        b.Entity<ChiefResearchRunSource>().Property(x => x.SnapshotTitle).HasMaxLength(300);
        b.Entity<ChiefResearchRunSource>().Property(x => x.SnapshotPublisher).HasMaxLength(300);
        b.Entity<ChiefResearchRunSource>().Property(x => x.SnapshotSummary).HasMaxLength(4000);
        b.Entity<ChiefResearchRunSource>().Property(x => x.SnapshotHash).HasMaxLength(64).IsFixedLength();
        b.Entity<ChiefDiscoveryRun>().HasKey(x => x.Id);
        b.Entity<ChiefDiscoveryRun>().HasOne<ChiefProject>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.ProjectId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefDiscoveryRun>().HasOne<Account>().WithMany()
            .HasForeignKey(x => x.RequestedByAccountId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefDiscoveryRun>().HasIndex(x => new { x.RequestedByAccountId, x.IdempotencyKey }).IsUnique();
        b.Entity<ChiefDiscoveryRun>().HasIndex(x => new { x.WorkspaceId, x.ProjectId, x.RequestedAt });
        b.Entity<ChiefDiscoveryRun>().HasIndex(x => new { x.Status, x.RequestedAt });
        b.Entity<ChiefDiscoveryRun>().HasIndex(x => x.FundingSourceRunId);
        b.Entity<ChiefDiscoveryRun>().Property(x => x.RequestHash).HasMaxLength(64).IsFixedLength();
        b.Entity<ChiefDiscoveryRun>().Property(x => x.Query).HasMaxLength(300);
        b.Entity<ChiefDiscoveryRun>().Property(x => x.Status).HasMaxLength(24);
        b.Entity<ChiefDiscoveryRun>().Property(x => x.ErrorCode).HasMaxLength(80);
        b.Entity<ChiefDiscoveryRun>().Property(x => x.Version).IsConcurrencyToken();
        b.Entity<ChiefScoutRun>().HasKey(x => x.Id);
        b.Entity<ChiefScoutRun>().HasOne<ChiefProject>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.ProjectId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefScoutRun>().HasOne<Account>().WithMany()
            .HasForeignKey(x => x.RequestedByAccountId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefScoutRun>().HasIndex(x => new { x.RequestedByAccountId, x.IdempotencyKey }).IsUnique();
        b.Entity<ChiefScoutRun>().HasIndex(x => new { x.WorkspaceId, x.ProjectId, x.RequestedAt });
        b.Entity<ChiefScoutRun>().HasIndex(x => new { x.Status, x.RequestedAt });
        b.Entity<ChiefScoutRun>().Property(x => x.RequestHash).HasMaxLength(64).IsFixedLength();
        b.Entity<ChiefScoutRun>().Property(x => x.TargetName).HasMaxLength(200);
        b.Entity<ChiefScoutRun>().Property(x => x.SeedUrl).HasMaxLength(2000);
        b.Entity<ChiefScoutRun>().Property(x => x.Host).HasMaxLength(253);
        b.Entity<ChiefScoutRun>().Property(x => x.Status).HasMaxLength(24);
        b.Entity<ChiefScoutRun>().Property(x => x.ErrorCode).HasMaxLength(80);
        b.Entity<ChiefScoutRun>().Property(x => x.Version).IsConcurrencyToken();
        b.Entity<ChiefScoutPage>().HasKey(x => x.Id);
        b.Entity<ChiefScoutPage>().HasOne<ChiefScoutRun>().WithMany()
            .HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefScoutPage>().HasIndex(x => new { x.RunId, x.Url }).IsUnique();
        b.Entity<ChiefScoutPage>().Property(x => x.Url).HasMaxLength(2000);
        b.Entity<ChiefScoutPage>().Property(x => x.Title).HasMaxLength(300);
        b.Entity<ChiefScoutPage>().Property(x => x.Text).HasMaxLength(12000);
        b.Entity<ChiefScoutPage>().Property(x => x.Sha256).HasMaxLength(64).IsFixedLength();
        b.Entity<ChiefScoutPage>().Property(x => x.ContactLinksJson).HasMaxLength(4000);
        b.Entity<ChiefScoutPage>().Property(x => x.Status).HasMaxLength(24);
        b.Entity<ChiefScoutPage>().Property(x => x.ErrorCode).HasMaxLength(80);
        b.Entity<ChiefScoutPage>().Property(x => x.Version).IsConcurrencyToken();
        b.Entity<ChiefWebsiteWatch>().HasKey(x => x.Id);
        b.Entity<ChiefWebsiteWatch>().HasOne<ChiefProject>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.ProjectId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefWebsiteWatch>().HasOne<ChiefProjectWebsite>().WithMany()
            .HasForeignKey(x => x.WebsiteId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefWebsiteWatch>().HasOne<Account>().WithMany()
            .HasForeignKey(x => x.CreatedByAccountId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefWebsiteWatch>().HasIndex(x => new { x.CreatedByAccountId, x.IdempotencyKey }).IsUnique();
        b.Entity<ChiefWebsiteWatch>().HasIndex(x => new { x.WorkspaceId, x.ProjectId, x.WebsiteId }).IsUnique()
            .HasFilter("[Status] <> 'stopped' AND [Status] <> 'expired'");
        b.Entity<ChiefWebsiteWatch>().HasIndex(x => new { x.Status, x.NextCheckAt });
        b.Entity<ChiefWebsiteWatch>().Property(x => x.RequestHash).HasMaxLength(64).IsFixedLength();
        b.Entity<ChiefWebsiteWatch>().Property(x => x.Status).HasMaxLength(24);
        b.Entity<ChiefWebsiteWatch>().Property(x => x.LastErrorCode).HasMaxLength(80);
        b.Entity<ChiefWebsiteWatch>().Property(x => x.Version).IsConcurrencyToken();
        b.Entity<ChiefWebsiteWatchCheck>().HasKey(x => x.Id);
        b.Entity<ChiefWebsiteWatchCheck>().HasOne<ChiefWebsiteWatch>().WithMany()
            .HasForeignKey(x => x.WatchId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefWebsiteWatchCheck>().HasIndex(x => new { x.WatchId, x.SlotAt }).IsUnique();
        b.Entity<ChiefWebsiteWatchCheck>().HasIndex(x => new { x.Status, x.LeaseUntil });
        b.Entity<ChiefWebsiteWatchCheck>().Property(x => x.Status).HasMaxLength(24);
        b.Entity<ChiefWebsiteWatchCheck>().Property(x => x.Url).HasMaxLength(2000);
        b.Entity<ChiefWebsiteWatchCheck>().Property(x => x.Title).HasMaxLength(300);
        b.Entity<ChiefWebsiteWatchCheck>().Property(x => x.Summary).HasMaxLength(4000);
        b.Entity<ChiefWebsiteWatchCheck>().Property(x => x.Publisher).HasMaxLength(300);
        b.Entity<ChiefWebsiteWatchCheck>().Property(x => x.WarningsJson).HasMaxLength(1000);
        b.Entity<ChiefWebsiteWatchCheck>().Property(x => x.ContentDigest).HasMaxLength(64).IsFixedLength();
        b.Entity<ChiefWebsiteWatchCheck>().Property(x => x.ErrorCode).HasMaxLength(80);
        b.Entity<ChiefWebsiteWatchCheck>().Property(x => x.Version).IsConcurrencyToken();
        b.Entity<ChiefConversationWebsite>().HasKey(x => x.Id);
        b.Entity<ChiefConversationWebsite>().HasOne<ChiefConversation>().WithMany()
            .HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefConversationWebsite>().HasOne<Account>().WithMany()
            .HasForeignKey(x => x.OwnerAccountId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefConversationWebsite>().HasOne<ChiefSource>().WithMany()
            .HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefConversationWebsite>().HasIndex(x => new { x.OwnerAccountId, x.IdempotencyKey }).IsUnique();
        b.Entity<ChiefConversationWebsite>().HasIndex(x => new { x.ConversationId, x.RequestedAt });
        b.Entity<ChiefConversationWebsite>().Property(x => x.RequestHash).HasMaxLength(64).IsFixedLength();
        b.Entity<ChiefConversationWebsite>().Property(x => x.Url).HasMaxLength(2000);
        b.Entity<ChiefConversationWebsite>().Property(x => x.Title).HasMaxLength(300);
        b.Entity<ChiefConversationWebsite>().Property(x => x.Text).HasMaxLength(4000);
        b.Entity<ChiefConversationWebsite>().Property(x => x.WarningsJson).HasMaxLength(1000);
        b.Entity<ChiefConversationWebsite>().Property(x => x.Status).HasMaxLength(24);
        b.Entity<ChiefConversationWebsite>().Property(x => x.ErrorCode).HasMaxLength(80);
        b.Entity<ChiefConversationWebsite>().Property(x => x.Version).IsConcurrencyToken();
    }
}

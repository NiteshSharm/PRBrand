using Microsoft.EntityFrameworkCore;

namespace Erio.Application.Persistence;

public sealed partial class EditorialDbContext
{
    public DbSet<Interview> Interviews => Set<Interview>();
    public DbSet<Recording> Recordings => Set<Recording>();
    public DbSet<BackgroundJob> BackgroundJobs => Set<BackgroundJob>();
    public DbSet<JobCommandReceipt> JobCommandReceipts => Set<JobCommandReceipt>();

    private static void ConfigureCaptureAndJobs(ModelBuilder b)
    {
        Scoped<Interview>(b);
        Scoped<Recording>(b);
        Scoped<BackgroundJob>(b);
        foreach (var type in new[] { typeof(Interview), typeof(Recording), typeof(BackgroundJob) })
        {
            b.Entity(type).HasKey("Id");
            b.Entity(type).HasAlternateKey("WorkspaceId", "ExecutiveId", "Id");
            b.Entity(type).Property<int>("Version").IsConcurrencyToken();
            b.Entity(type).Property<string>("Status").HasMaxLength(40);
            b.Entity(type).Property<string>("Provider").HasMaxLength(100);
            b.Entity(type).HasOne(typeof(Account)).WithMany().HasForeignKey("ActorId").OnDelete(DeleteBehavior.NoAction);
            b.Entity(type).ToTable(t => t.HasCheckConstraint($"CK_{type.Name}_Version", "[Version] > 0"));
        }
        b.Entity<Interview>().HasOne<Insight>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.ExecutiveId, x.AcceptedInsightId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.ExecutiveId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<Interview>().HasIndex(x => x.AcceptedInsightId).IsUnique().HasFilter("[AcceptedInsightId] IS NOT NULL");
        b.Entity<Interview>().Property(x => x.Model).HasMaxLength(200);
        b.Entity<Interview>().Property(x => x.PromptVersion).HasMaxLength(100);
        b.Entity<Interview>().ToTable(t =>
        {
            t.HasCheckConstraint("CK_Interview_Status", "[Status] IN (N'active', N'paused', N'completed', N'accepted', N'deleted')");
            t.HasCheckConstraint("CK_Interview_Question", "[CurrentQuestionIndex] BETWEEN 0 AND 12");
            t.HasCheckConstraint("CK_Interview_Acceptance",
                "([Status] = N'accepted' AND [AcceptedInsightId] IS NOT NULL) OR [Status] <> N'accepted'");
        });
        b.Entity<Recording>().HasOne<Insight>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.ExecutiveId, x.AcceptedInsightId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.ExecutiveId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<Recording>().HasIndex(x => x.AcceptedInsightId).IsUnique().HasFilter("[AcceptedInsightId] IS NOT NULL");
        b.Entity<Recording>().Property(x => x.FileName).HasMaxLength(200);
        b.Entity<Recording>().Property(x => x.ContentType).HasMaxLength(80);
        b.Entity<Recording>().Property(x => x.ErrorCode).HasMaxLength(100);
        b.Entity<Recording>().ToTable(t =>
        {
            t.HasCheckConstraint("CK_Recording_Size", "[Size] BETWEEN 0 AND 20971520");
            t.HasCheckConstraint("CK_Recording_Status",
                "[Status] IN (N'uploading', N'uploaded', N'queued', N'processing', N'manualTranscriptRequired', N'readyForCorrection', N'corrected', N'accepted', N'failed', N'deleted')");
            t.HasCheckConstraint("CK_Recording_Tombstone",
                "[Status] <> N'deleted' OR ([Transcript] IS NULL AND [FileName] = N'')");
        });
        var job = b.Entity<BackgroundJob>();
        job.Property(x => x.Kind).HasMaxLength(80);
        job.Property(x => x.ErrorCode).HasMaxLength(100);
        job.Property(x => x.Model).HasMaxLength(200);
        job.Property(x => x.PromptVersion).HasMaxLength(100);
        job.Property(x => x.CorrelationId).HasMaxLength(100);
        job.Property(x => x.NotificationErrorCode).HasMaxLength(100);
        job.HasIndex(x => new { x.Status, x.NextAttemptAt, x.CreatedAt });
        job.HasIndex(x => new { x.WorkspaceId, x.ExecutiveId, x.ResourceId });
        job.ToTable(t =>
        {
            t.HasCheckConstraint("CK_BackgroundJob_Attempts", "[Attempts] BETWEEN 0 AND [MaxAttempts] AND [MaxAttempts] BETWEEN 1 AND 3");
            t.HasCheckConstraint("CK_BackgroundJob_LeaseEpoch", "[LeaseEpoch] >= 0");
            t.HasCheckConstraint("CK_BackgroundJob_Status",
                "[Status] IN (N'queued', N'processing', N'succeeded', N'failed', N'needsReconciliation', N'invalidated', N'cancelled')");
            t.HasCheckConstraint("CK_BackgroundJob_Lease",
                "([Status] = N'processing' AND [LeaseToken] IS NOT NULL AND [LeaseExpiresAt] IS NOT NULL) OR " +
                "([Status] <> N'processing' AND [LeaseToken] IS NULL AND [LeaseExpiresAt] IS NULL)");
            t.HasCheckConstraint("CK_BackgroundJob_Purge", "[PurgedAt] IS NULL OR [InputPayload] IS NULL");
        });
        var receipt = b.Entity<JobCommandReceipt>();
        receipt.HasKey(x => x.Id);
        receipt.HasOne<BackgroundJob>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.ExecutiveId, x.JobId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.ExecutiveId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        receipt.HasIndex(x => new { x.WorkspaceId, x.IdempotencyKey }).IsUnique();
        receipt.Property(x => x.Fingerprint).HasMaxLength(64).IsFixedLength();
        receipt.Property(x => x.Operation).HasMaxLength(20);
    }
}

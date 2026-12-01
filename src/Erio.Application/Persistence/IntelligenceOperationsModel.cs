using Microsoft.EntityFrameworkCore;

namespace Erio.Application.Persistence;

public sealed partial class EditorialDbContext
{
    public DbSet<Source> Sources => Set<Source>();
    public DbSet<Opportunity> Opportunities => Set<Opportunity>();
    public DbSet<ActiveTime> ActiveTimes => Set<ActiveTime>();
    public DbSet<PilotMetric> PilotMetrics => Set<PilotMetric>();

    private static void ConfigureIntelligenceAndOperations(ModelBuilder b)
    {
        b.Entity<Signal>().HasAlternateKey(x => new { x.WorkspaceId, x.ExecutiveId, x.Id });
        b.Entity<Excerpt>().HasAlternateKey(x => new { x.WorkspaceId, x.ExecutiveId, x.Id });
        b.Entity<Draft>().HasAlternateKey(x => new { x.WorkspaceId, x.ExecutiveId, x.Id });
        b.Entity<Signal>().Property(x => x.CanonicalUrlHash).HasMaxLength(64).IsFixedLength();
        // Legacy duplicate IDs/lineage are retained; all new writes claim a key.
        b.Entity<Signal>().HasIndex(x => new { x.WorkspaceId, x.ExecutiveId, x.CanonicalUrlHash })
            .IsUnique().HasFilter("[CanonicalUrlHash] IS NOT NULL");
        b.Entity<Signal>().HasOne<Source>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.ExecutiveId, x.SourceId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.ExecutiveId, x.Id }).OnDelete(DeleteBehavior.NoAction);

        Scoped<Source>(b);
        Scoped<Opportunity>(b);
        Scoped<ActiveTime>(b);
        Scoped<PilotMetric>(b);
        foreach (var type in new[] { typeof(Source), typeof(Opportunity), typeof(ActiveTime), typeof(PilotMetric) })
        {
            b.Entity(type).Property<int>("Version").IsConcurrencyToken();
            b.Entity(type).ToTable(t => t.HasCheckConstraint($"CK_{type.Name}_Version", "[Version] > 0"));
        }
        foreach (var type in new[] { typeof(Source), typeof(ActiveTime), typeof(PilotMetric) })
            b.Entity(type).HasOne(typeof(Membership)).WithMany()
                .HasForeignKey("WorkspaceId", "ActorId").OnDelete(DeleteBehavior.NoAction);

        var source = b.Entity<Source>();
        source.HasAlternateKey(x => new { x.WorkspaceId, x.ExecutiveId, x.Id });
        source.Property(x => x.Name).HasMaxLength(200);
        source.Property(x => x.Url).HasMaxLength(2048);
        source.Property(x => x.UrlHash).HasMaxLength(64).IsFixedLength();
        source.Property(x => x.TopicsJson).HasMaxLength(2048);
        source.Property(x => x.LastErrorCode).HasMaxLength(100);
        source.HasIndex(x => new { x.WorkspaceId, x.ExecutiveId, x.UrlHash }).IsUnique();
        source.HasIndex(x => new { x.Enabled, x.NextRunAt });
        source.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Source_Quality", "[Quality] BETWEEN 1 AND 5");
            t.HasCheckConstraint("CK_Source_Frequency", "[FrequencyMinutes] BETWEEN 15 AND 10080");
            t.HasCheckConstraint("CK_Source_Topics", "ISJSON([TopicsJson]) = 1");
            t.HasCheckConstraint("CK_Source_Schedule", "[Enabled] = 0 OR [NextRunAt] IS NOT NULL");
        });

        var opportunity = b.Entity<Opportunity>();
        opportunity.HasOne<Signal>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.ExecutiveId, x.SignalId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.ExecutiveId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        opportunity.HasOne<Excerpt>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.ExecutiveId, x.ExcerptId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.ExecutiveId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        opportunity.HasIndex(x => new { x.WorkspaceId, x.ExecutiveId, x.SignalId, x.ExcerptId }).IsUnique();
        opportunity.Property(x => x.Title).HasMaxLength(300);
        opportunity.Property(x => x.Connection).HasMaxLength(2000);
        opportunity.Property(x => x.Stakeholder).HasMaxLength(500);
        opportunity.Property(x => x.QuestionsJson).HasMaxLength(8000);
        opportunity.Property(x => x.Status).HasMaxLength(20);
        opportunity.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Opportunity_Status", "[Status] IN (N'new',N'accepted',N'dismissed',N'deferred')");
            t.HasCheckConstraint("CK_Opportunity_Defer",
                "([Status] = N'deferred' AND [DeferredUntil] IS NOT NULL) OR ([Status] <> N'deferred' AND [DeferredUntil] IS NULL)");
            t.HasCheckConstraint("CK_Opportunity_References", "[SignalVersion] > 0 AND [ExcerptVersion] > 0 AND ISJSON([QuestionsJson]) = 1");
        });

        b.Entity<ActiveTime>().HasOne<Draft>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.ExecutiveId, x.DraftId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.ExecutiveId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ActiveTime>().ToTable(t => t.HasCheckConstraint("CK_ActiveTime_Minutes", "[Minutes] BETWEEN 1 AND 1440"));
        b.Entity<PilotMetric>().HasKey(x => new { x.WorkspaceId, x.ExecutiveId, x.Key });
        b.Entity<PilotMetric>().Property(x => x.Key).HasMaxLength(30);
        b.Entity<PilotMetric>().Property(x => x.Note).HasMaxLength(2000);
        b.Entity<PilotMetric>().Property(x => x.Target).HasPrecision(18, 2);
        b.Entity<PilotMetric>().Property(x => x.Observed).HasPrecision(18, 2);
        b.Entity<PilotMetric>().ToTable(t =>
        {
            t.HasCheckConstraint("CK_PilotMetric_Key", "[Key] IN (N'effort',N'participation',N'acceptance',N'evidenceCoverage',N'renewal')");
            t.HasCheckConstraint("CK_PilotMetric_Values",
                "([Target] IS NULL OR [Target] >= 0) AND ([Observed] IS NULL OR [Observed] >= 0)");
        });
    }
}

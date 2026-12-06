using Microsoft.EntityFrameworkCore;

namespace Erio.Application.Persistence;

public sealed class ChiefPlanningPassage
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public Guid OwnerAccountId { get; set; }
    public Guid SourceId { get; set; }
    public Guid IdempotencyKey { get; set; }
    public string RequestHash { get; set; } = "";
    public int StartOffset { get; set; }
    public int Length { get; set; }
    public string SourceSha256 { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTimeOffset SelectedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public Guid? RevocationKey { get; set; }
    public int? RevocationExpectedVersion { get; set; }
}

public sealed class ChiefCalendarCheck
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public Guid OwnerAccountId { get; set; }
    public DateTimeOffset StartUtc { get; set; }
    public DateTimeOffset EndUtc { get; set; }
    public string BusyJson { get; set; } = "[]";
    public DateTimeOffset CheckedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset GrantConnectedAt { get; set; }
}

public sealed class ChiefAvailabilitySelection
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public Guid OwnerAccountId { get; set; }
    public Guid IdempotencyKey { get; set; }
    public string RequestHash { get; set; } = "";
    public string Kind { get; set; } = "manual";
    public DateTimeOffset StartUtc { get; set; }
    public DateTimeOffset EndUtc { get; set; }
    public Guid? CalendarCheckId { get; set; }
    public DateTimeOffset? CheckedAt { get; set; }
    public DateTimeOffset SelectedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public Guid? RevocationKey { get; set; }
    public int? RevocationExpectedVersion { get; set; }
}

public sealed class ChiefProjectPlanningLineage
{
    public Guid WorkspaceId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid PlanningPassageId { get; set; }
    public Guid SourceId { get; set; }
}

public sealed class ChiefProjectAvailabilityLineage
{
    public Guid WorkspaceId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid AvailabilitySelectionId { get; set; }
}

public sealed partial class EditorialDbContext
{
    public DbSet<ChiefPlanningPassage> ChiefPlanningPassages => Set<ChiefPlanningPassage>();
    public DbSet<ChiefCalendarCheck> ChiefCalendarChecks => Set<ChiefCalendarCheck>();
    public DbSet<ChiefAvailabilitySelection> ChiefAvailabilitySelections => Set<ChiefAvailabilitySelection>();
    public DbSet<ChiefProjectPlanningLineage> ChiefProjectPlanningLineages => Set<ChiefProjectPlanningLineage>();
    public DbSet<ChiefProjectAvailabilityLineage> ChiefProjectAvailabilityLineages => Set<ChiefProjectAvailabilityLineage>();

    private static void ConfigureChiefPlanning(ModelBuilder b)
    {
        b.Entity<ChiefPlanningPassage>().HasKey(x => x.Id);
        b.Entity<ChiefPlanningPassage>().HasOne<ChiefConversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefPlanningPassage>().HasOne<ChiefSource>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefPlanningPassage>().HasIndex(x => new { x.OwnerAccountId, x.IdempotencyKey }).IsUnique();
        b.Entity<ChiefPlanningPassage>().HasIndex(x => new { x.ConversationId, x.RevokedAt });
        b.Entity<ChiefPlanningPassage>().HasIndex(x => new { x.SourceId, x.RevokedAt });
        b.Entity<ChiefPlanningPassage>().Property(x => x.Text).HasMaxLength(4000);
        b.Entity<ChiefPlanningPassage>().Property(x => x.SourceSha256).HasMaxLength(64).IsFixedLength();
        b.Entity<ChiefPlanningPassage>().Property(x => x.RequestHash).HasMaxLength(64).IsFixedLength();
        b.Entity<ChiefCalendarCheck>().HasKey(x => x.Id);
        b.Entity<ChiefCalendarCheck>().HasOne<ChiefConversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefCalendarCheck>().HasIndex(x => new { x.OwnerAccountId, x.ConversationId, x.ExpiresAt });
        b.Entity<ChiefCalendarCheck>().Property(x => x.BusyJson).HasMaxLength(8000);
        b.Entity<ChiefAvailabilitySelection>().HasKey(x => x.Id);
        b.Entity<ChiefAvailabilitySelection>().HasOne<ChiefConversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefAvailabilitySelection>().HasOne<ChiefCalendarCheck>().WithMany().HasForeignKey(x => x.CalendarCheckId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefAvailabilitySelection>().HasIndex(x => new { x.OwnerAccountId, x.IdempotencyKey }).IsUnique();
        b.Entity<ChiefAvailabilitySelection>().HasIndex(x => new { x.ConversationId, x.RevokedAt });
        b.Entity<ChiefAvailabilitySelection>().Property(x => x.RequestHash).HasMaxLength(64).IsFixedLength();
        b.Entity<ChiefAvailabilitySelection>().Property(x => x.Kind).HasMaxLength(16);
        b.Entity<ChiefProjectPlanningLineage>().HasKey(x => new { x.WorkspaceId, x.ProjectId, x.PlanningPassageId });
        b.Entity<ChiefProjectPlanningLineage>().HasOne<ChiefProject>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.ProjectId }).HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefProjectPlanningLineage>().HasOne<ChiefPlanningPassage>().WithMany().HasForeignKey(x => x.PlanningPassageId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefProjectPlanningLineage>().HasIndex(x => x.SourceId);
        b.Entity<ChiefProjectAvailabilityLineage>().HasKey(x => new { x.WorkspaceId, x.ProjectId, x.AvailabilitySelectionId });
        b.Entity<ChiefProjectAvailabilityLineage>().HasOne<ChiefProject>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.ProjectId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefProjectAvailabilityLineage>().HasOne<ChiefAvailabilitySelection>().WithMany()
            .HasForeignKey(x => x.AvailabilitySelectionId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefProjectAvailabilityLineage>().HasIndex(x => x.AvailabilitySelectionId);
    }
}

using Microsoft.EntityFrameworkCore;

namespace Erio.Application.Persistence;

public sealed class ChiefGoogleAuthorization
{
    public string StateHash { get; set; } = "";
    public Guid AccountId { get; set; }
    public Guid ConversationId { get; set; }
    public string Capability { get; set; } = "drive";
    public string ProtectedCodeVerifier { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
}

public sealed class ChiefGoogleCapabilityGrant
{
    public Guid AccountId { get; set; }
    public string Capability { get; set; } = "";
    public string ProtectedAccessToken { get; set; } = "";
    public string ProtectedRefreshToken { get; set; } = "";
    public string GrantedScope { get; set; } = "";
    public DateTimeOffset AccessExpiresAt { get; set; }
    public DateTimeOffset ConnectedAt { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class ChiefGoogleConnection
{
    public Guid AccountId { get; set; }
    public string ProtectedAccessToken { get; set; } = "";
    public string ProtectedRefreshToken { get; set; } = "";
    public string GrantedScopes { get; set; } = "";
    public DateTimeOffset AccessExpiresAt { get; set; }
    public DateTimeOffset ConnectedAt { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class ChiefGoogleDriveSelection
{
    public Guid AccountId { get; set; }
    public Guid ConversationId { get; set; }
    public string FileId { get; set; } = "";
    public string Name { get; set; } = "";
    public string MediaType { get; set; } = "";
    public bool CanDownload { get; set; }
    public DateTimeOffset SelectedAt { get; set; }
}

public sealed partial class EditorialDbContext
{
    public DbSet<ChiefGoogleAuthorization> ChiefGoogleAuthorizations => Set<ChiefGoogleAuthorization>();
    public DbSet<ChiefGoogleCapabilityGrant> ChiefGoogleCapabilityGrants => Set<ChiefGoogleCapabilityGrant>();
    public DbSet<ChiefGoogleConnection> ChiefGoogleConnections => Set<ChiefGoogleConnection>();
    public DbSet<ChiefGoogleDriveSelection> ChiefGoogleDriveSelections => Set<ChiefGoogleDriveSelection>();

    private static void ConfigureChiefGoogle(ModelBuilder b)
    {
        b.Entity<ChiefGoogleAuthorization>().HasKey(x => x.StateHash);
        b.Entity<ChiefGoogleAuthorization>().Property(x => x.StateHash).HasMaxLength(64).IsFixedLength();
        b.Entity<ChiefGoogleAuthorization>().Property(x => x.ProtectedCodeVerifier).HasMaxLength(1024);
        b.Entity<ChiefGoogleAuthorization>().Property(x => x.Capability).HasMaxLength(16).HasDefaultValue("drive");
        b.Entity<ChiefGoogleAuthorization>().HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefGoogleAuthorization>().HasOne<ChiefConversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefGoogleAuthorization>().HasIndex(x => new { x.AccountId, x.ExpiresAt });
        b.Entity<ChiefGoogleCapabilityGrant>().HasKey(x => new { x.AccountId, x.Capability });
        b.Entity<ChiefGoogleCapabilityGrant>().HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefGoogleCapabilityGrant>().Property(x => x.Capability).HasMaxLength(16);
        b.Entity<ChiefGoogleCapabilityGrant>().Property(x => x.GrantedScope).HasMaxLength(200);
        b.Entity<ChiefGoogleCapabilityGrant>().Property(x => x.Version).IsConcurrencyToken();
        b.Entity<ChiefGoogleConnection>().HasKey(x => x.AccountId);
        b.Entity<ChiefGoogleConnection>().HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefGoogleConnection>().Property(x => x.GrantedScopes).HasMaxLength(1000);
        b.Entity<ChiefGoogleConnection>().Property(x => x.Version).IsConcurrencyToken();
        b.Entity<ChiefGoogleDriveSelection>().HasKey(x => new { x.AccountId, x.ConversationId, x.FileId });
        b.Entity<ChiefGoogleDriveSelection>().HasOne<ChiefConversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefGoogleDriveSelection>().HasOne<ChiefGoogleConnection>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChiefGoogleDriveSelection>().Property(x => x.FileId).HasMaxLength(200);
        b.Entity<ChiefGoogleDriveSelection>().Property(x => x.Name).HasMaxLength(200);
        b.Entity<ChiefGoogleDriveSelection>().Property(x => x.MediaType).HasMaxLength(120);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Erio.Application.Persistence;

public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<EditorialDbContext>
{
    public const string DevelopmentConnection =
        "Server=(localdb)\\ERIOS-Development;Database=Erio_Development;Integrated Security=true;Encrypt=true;TrustServerCertificate=true";

    public EditorialDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<EditorialDbContext>()
            .UseSqlServer(DevelopmentConnection).Options);
}

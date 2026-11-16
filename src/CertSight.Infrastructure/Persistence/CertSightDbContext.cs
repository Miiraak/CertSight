using Microsoft.EntityFrameworkCore;

namespace CertSight.Infrastructure.Persistence;

public sealed class CertSightDbContext(DbContextOptions<CertSightDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CertSightDbContext).Assembly);
    }
}

using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Identity;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CertSight.Infrastructure.Tests.Persistence;

public sealed class CertSightModelTests
{
    [Fact]
    public void MigrationsAreUpToDateWithModel()
    {
        using var context = CreateContext();

        Assert.False(
            context.Database.HasPendingModelChanges(),
            "The model has changes not covered by a migration: run 'dotnet ef migrations add'.");
    }

    [Fact]
    public void DateTimePropertiesAreStoredAsTimestampWithTimeZone()
    {
        using var context = CreateContext();
        var model = context.GetService<IDesignTimeModel>().Model;

        var violations = model.GetEntityTypes()
            .SelectMany(entityType => entityType.GetProperties())
            .Where(property => Nullable.GetUnderlyingType(property.ClrType) is { } type
                ? type == typeof(DateTime) || type == typeof(DateTimeOffset)
                : property.ClrType == typeof(DateTime) || property.ClrType == typeof(DateTimeOffset))
            .Where(property => property.GetColumnType() != "timestamp with time zone")
            .Select(property => $"{property.DeclaringType.DisplayName()}.{property.Name}: {property.GetColumnType()}")
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void ApplicationEntitiesAreTenantOwned()
    {
        using var context = CreateContext();

        // Owned types (certificate chain, endpoints) are stored in a JSON column of their tenant-owned snapshot.
        var violations = context.Model.GetEntityTypes()
            .Where(entityType => !entityType.IsOwned())
            .Select(entityType => entityType.ClrType)
            .Where(type => type.Namespace?.StartsWith("CertSight.", StringComparison.Ordinal) == true)
            .Where(type => type != typeof(MspAccount) && type != typeof(WorkerHeartbeat) && type != typeof(WorkerControl) && type != typeof(ServerSettings) && !typeof(ITenantOwned).IsAssignableFrom(type))
            .Select(type => type.Name)
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void TenantOwnedEntitiesHaveQueryFilter()
    {
        using var context = CreateContext();

        // AppUser: looked up across MSP accounts by Identity (sign-in, unique e-mail), see CertSightDbContext.
        var violations = context.Model.GetEntityTypes()
            .Where(entityType => typeof(ITenantOwned).IsAssignableFrom(entityType.ClrType) && entityType.ClrType != typeof(AppUser))
            .Where(entityType => entityType.GetDeclaredQueryFilters().Count == 0)
            .Select(entityType => entityType.ClrType.Name)
            .ToList();

        Assert.Empty(violations);
    }

    private static CertSightDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<CertSightDbContext>().UseNpgsql().Options, TestTenant.None());
}

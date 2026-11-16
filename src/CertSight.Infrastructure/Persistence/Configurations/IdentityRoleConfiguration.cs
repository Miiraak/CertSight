using CertSight.Core.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CertSight.Infrastructure.Persistence.Configurations;

internal sealed class IdentityRoleConfiguration : IEntityTypeConfiguration<IdentityRole<Guid>>
{
    public void Configure(EntityTypeBuilder<IdentityRole<Guid>> builder) =>
        builder.HasData(
            Role("51cf96d2-0710-4620-b9fb-87b3d8da940e", Roles.MspAdmin),
            Role("90d20775-061f-4796-978f-8a737dcb0939", Roles.MspOperator),
            Role("7fd8e184-874f-4d02-a734-e4f142c8c20a", Roles.ClientUser));

    // Seed values must be constant, otherwise every migration would update the rows.
    private static IdentityRole<Guid> Role(string id, string name) => new(name)
    {
        Id = Guid.Parse(id),
        NormalizedName = name.ToUpperInvariant(),
        ConcurrencyStamp = id,
    };
}

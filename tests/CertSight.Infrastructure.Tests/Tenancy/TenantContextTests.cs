using CertSight.Core.Tenancy;

namespace CertSight.Infrastructure.Tests.Tenancy;

public sealed class TenantContextTests
{
    private const string MspAccountId = "0193a7b0-0000-7000-8000-000000000001";
    private const string UserId = "0193a7b0-0000-7000-8000-000000000002";

    [Theory]
    [InlineData(Roles.MspAdmin, false)]
    [InlineData(Roles.MspOperator, false)]
    [InlineData(Roles.ClientUser, true)]
    [InlineData("Unknown", true)]
    public void SignedInUserDefinesTenant(string role, bool restrictedToMemberships)
    {
        var tenant = TestTenant.For(Guid.Parse(MspAccountId), Guid.Parse(UserId), role);

        Assert.Equal(
            (Guid.Parse(MspAccountId), Guid.Parse(UserId), restrictedToMemberships),
            (tenant.MspAccountId, tenant.UserId, tenant.IsRestrictedToMemberships));
    }

    [Theory]
    [InlineData(MspAccountId, UserId, false)]
    [InlineData(null, UserId, true)]
    [InlineData("not-a-guid", UserId, true)]
    [InlineData("00000000-0000-0000-0000-000000000000", UserId, true)]
    [InlineData(MspAccountId, null, true)]
    public void PrincipalWithoutValidClaimsClearsTenant(string? mspAccountId, string? userId, bool authenticated)
    {
        var tenant = TestTenant.For(Guid.Parse(MspAccountId), Guid.Parse(UserId), Roles.MspAdmin);

        tenant.SetUser(TestTenant.Principal(mspAccountId, userId, Roles.MspAdmin, authenticated));

        Assert.Equal((null, null, true), (tenant.MspAccountId, tenant.UserId, tenant.IsRestrictedToMemberships));
    }
}

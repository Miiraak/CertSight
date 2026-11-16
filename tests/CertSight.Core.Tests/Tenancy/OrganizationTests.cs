using CertSight.Core.Tenancy;

namespace CertSight.Core.Tests.Tenancy;

public sealed class OrganizationTests
{
    [Fact]
    public void ConstructorRejectsEmptyMspAccountId()
    {
        Assert.Throws<ArgumentException>(() => new Organization(Guid.Empty, "Client SA"));
    }

    [Fact]
    public void MembershipRejectsEmptyAppUserId()
    {
        Assert.Throws<ArgumentException>(() => new OrganizationMembership(Guid.NewGuid(), Guid.Empty, Guid.NewGuid()));
    }
}

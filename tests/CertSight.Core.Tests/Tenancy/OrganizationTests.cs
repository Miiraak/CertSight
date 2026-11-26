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

    [Fact]
    public void ProfileIsTrimmedAndInvalidContactInformationIsRejectedWithoutChangingIt()
    {
        var organization = new Organization(Guid.NewGuid(), "Client");
        organization.SetProfile(new OrganizationProfile
        {
            LegalName = "  Client SA  ",
            ContactEmail = " contact@example.com ",
            Website = " https://example.com ",
        });

        Assert.Equal(("Client SA", "contact@example.com", "https://example.com"),
            (organization.LegalName, organization.ContactEmail, organization.Website));
        Assert.Throws<ArgumentException>(() => organization.SetProfile(new OrganizationProfile { ContactEmail = "not an address" }));
        Assert.Throws<ArgumentException>(() => organization.SetProfile(new OrganizationProfile { Website = "https://user:password@example.com" }));
        Assert.Equal("Client SA", organization.LegalName);
    }
}

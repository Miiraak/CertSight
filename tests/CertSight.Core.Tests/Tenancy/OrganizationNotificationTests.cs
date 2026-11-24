using CertSight.Core.Tenancy;

namespace CertSight.Core.Tests.Tenancy;

public sealed class OrganizationNotificationTests
{
    [Fact]
    public void RecipientsAreTrimmedDeduplicatedAndInvalidUpdatesDoNotChangeThem()
    {
        var organization = new Organization(Guid.NewGuid(), "Client");
        Assert.True(organization.TrySetNotificationRecipients([" Support@client.ch ", "", "support@client.ch", "other@client.ch"]));
        Assert.Equal(["other@client.ch", "Support@client.ch"], organization.NotificationRecipients);

        Assert.False(organization.TrySetNotificationRecipients(["valid@client.ch", "not-an-email"]));
        Assert.Equal(["other@client.ch", "Support@client.ch"], organization.NotificationRecipients);
        Assert.False(organization.TrySetNotificationRecipients(["Client <client@example.ch>"]));
        Assert.True(organization.TrySetNotificationRecipients([]));
        Assert.Empty(organization.NotificationRecipients);
    }

    [Fact]
    public void RejectsTooManyRecipients()
    {
        var organization = new Organization(Guid.NewGuid(), "Client");
        Assert.False(organization.TrySetNotificationRecipients(
            Enumerable.Range(0, Organization.MaxNotificationRecipients + 1).Select(i => $"user{i}@client.ch")));
        Assert.Empty(organization.NotificationRecipients);
    }
}

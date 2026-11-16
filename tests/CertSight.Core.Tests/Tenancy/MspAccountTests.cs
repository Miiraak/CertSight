using CertSight.Core.Tenancy;

namespace CertSight.Core.Tests.Tenancy;

public sealed class MspAccountTests
{
    [Fact]
    public void ConstructorStoresCreatedAtInUtcAndTrimsName()
    {
        var createdAt = new DateTimeOffset(2026, 1, 15, 10, 0, 0, TimeSpan.FromHours(1));

        var account = new MspAccount("  Contoso IT  ", createdAt);

        Assert.Equal("Contoso IT", account.Name);
        Assert.Equal(TimeSpan.Zero, account.CreatedAt.Offset);
        Assert.Equal(createdAt, account.CreatedAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ConstructorRejectsBlankName(string name)
    {
        Assert.Throws<ArgumentException>(() => new MspAccount(name, DateTimeOffset.UnixEpoch));
    }

    [Fact]
    public void ConstructorRejectsTooLongName()
    {
        var name = new string('a', MspAccount.NameMaxLength + 1);

        Assert.Throws<ArgumentOutOfRangeException>(() => new MspAccount(name, DateTimeOffset.UnixEpoch));
    }
}

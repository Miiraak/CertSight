using CertSight.Core.Monitoring;

namespace CertSight.Core.Tests.Monitoring;

public sealed class MonitoredDomainTests
{
    [Fact]
    public void NewDomainIsEnabled()
    {
        var domain = Create(MonitoredDomain.DefaultPort);

        Assert.True(domain.IsEnabled);
        Assert.Equal(443, domain.Port);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65536)]
    public void ConstructorRejectsInvalidPort(int port)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(port));
    }

    [Fact]
    public void DisableAndEnableToggleMonitoring()
    {
        var domain = Create(MonitoredDomain.DefaultPort);

        domain.Disable();
        Assert.False(domain.IsEnabled);

        domain.Enable();
        Assert.True(domain.IsEnabled);
    }

    private static MonitoredDomain Create(int port) =>
        new(Guid.NewGuid(), Guid.NewGuid(), "www.client.ch", port, "client.ch");
}

using CertSight.Server;

namespace CertSight.Server.Tests;

public sealed class LocalInstallationTests
{
    [Theory]
    [InlineData("MissingSeparator")]
    [InlineData("=value")]
    [InlineData("Invalid Name=value")]
    [InlineData("A=one\na=two")]
    [InlineData("A=one\0two")]
    public void InvalidEnvironmentCannotBeSaved(string text)
    {
        Assert.Throws<ArgumentException>(() => LocalInstallation.ParseEnvironment(text));
    }

    [Fact]
    public void EnvironmentPreservesConnectionStringSeparatorsAndEmptyValues()
    {
        var values = LocalInstallation.ParseEnvironment("ConnectionStrings__CertSight=Host=localhost;Password=a=b\r\nOptional=\n");

        Assert.Equal(["ConnectionStrings__CertSight=Host=localhost;Password=a=b", "Optional="], values);
    }

    [Theory]
    [InlineData("")]
    [InlineData("file:///C:/test")]
    [InlineData("https://user:password@localhost")]
    [InlineData("https://localhost/path")]
    [InlineData("https://localhost; --other-option")]
    [InlineData("https://localhost;")]
    [InlineData("https://localhost?option=value")]
    public void InvalidListeningUrlsAreRejected(string urls)
    {
        Assert.Throws<ArgumentException>(() => LocalInstallation.ValidateWebUrls(urls));
    }

    [Fact]
    public void MultipleLocalListeningUrlsAreAccepted()
    {
        LocalInstallation.ValidateWebUrls("https://0.0.0.0:443;http://127.0.0.1:5000;https://[::]:5443");
    }

    [Fact]
    public void ConsoleReadsTheServiceConfigurationRatherThanItsOwnEnvironment()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"certsight-console-config-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "appsettings.json"),
                """{"Monitoring":{"MaxParallelChecks":2},"LocalHttps":{"Enabled":false}}""");
            File.WriteAllText(Path.Combine(directory, "appsettings.Production.json"),
                """{"Monitoring":{"MaxParallelChecks":4}}""");
            using var configuration = LocalInstallation.LoadConfiguration(directory,
                ["Monitoring__MaxParallelChecks=6", "ConnectionStrings__CertSight=Host=localhost;Password=a=b"]);

            Assert.Equal("6", configuration["Monitoring:MaxParallelChecks"]);
            Assert.Equal("false", configuration["LocalHttps:Enabled"], ignoreCase: true);
            Assert.Equal("Host=localhost;Password=a=b", configuration["ConnectionStrings:CertSight"]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void NonCertSightServicesCannotBeControlled()
    {
        Assert.Throws<ArgumentException>(() => LocalInstallation.GetStatus("UnrelatedService"));
        Assert.Throws<ArgumentException>(() => LocalInstallation.SetRunning("UnrelatedService", false));
    }
}

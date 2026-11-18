using CertSight.Infrastructure.Monitoring;

namespace CertSight.Infrastructure.Tests.Monitoring;

public sealed class PublicSuffixListTests
{
    private static readonly PublicSuffixList _list = new();

    [Theory]
    [InlineData("www.client.ch", "client.ch")]
    [InlineData("client.ch", "client.ch")]
    [InlineData("www.client.co.uk", "client.co.uk")]
    [InlineData("www.xn--bcher-kva.ch", "xn--bcher-kva.ch")]
    [InlineData("shop.client.xn--p1ai", "client.xn--p1ai")]
    // Wildcard rule "*.kawasaki.jp" and its exception "!city.kawasaki.jp".
    [InlineData("www.client.b.kawasaki.jp", "client.b.kawasaki.jp")]
    [InlineData("www.city.kawasaki.jp", "city.kawasaki.jp")]
    // Private section ignored: github.io is registered with the .io registry.
    [InlineData("client.github.io", "github.io")]
    // Unknown top-level domain: default rule "*".
    [InlineData("intranet.serveur.local", "serveur.local")]
    public void ReturnsRegistrableDomain(string hostname, string registrableDomain)
    {
        Assert.Equal(registrableDomain, _list.GetRegistrableDomain(hostname));
    }

    [Theory]
    [InlineData("ch")]
    [InlineData("co.uk")]
    [InlineData("xn--p1ai")]
    [InlineData("b.kawasaki.jp")]
    public void ReturnsNullForPublicSuffixes(string hostname)
    {
        Assert.Null(_list.GetRegistrableDomain(hostname));
    }
}

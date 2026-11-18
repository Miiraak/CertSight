using CertSight.Core.Monitoring;

namespace CertSight.Core.Tests.Monitoring;

public sealed class HostnameValidatorTests
{
    private static readonly FakePublicSuffixList _publicSuffixList = new("ch", "uk", "co.uk");

    [Theory]
    [InlineData("www.client.ch", "www.client.ch", "client.ch")]
    [InlineData("  WWW.Client.CH.  ", "www.client.ch", "client.ch")]
    [InlineData("Bücher.ch", "xn--bcher-kva.ch", "xn--bcher-kva.ch")]
    [InlineData("www.bücher。ch。", "www.xn--bcher-kva.ch", "xn--bcher-kva.ch")]
    [InlineData("xn--bcher-kva.ch", "xn--bcher-kva.ch", "xn--bcher-kva.ch")]
    [InlineData("mail.client.co.uk", "mail.client.co.uk", "client.co.uk")]
    [InlineData("r3---sn-1.client.ch", "r3---sn-1.client.ch", "client.ch")]
    [InlineData("intranet.serveur.local", "intranet.serveur.local", "serveur.local")]
    public void NormalizesValidHostnames(string input, string hostname, string registrableDomain)
    {
        var result = HostnameValidator.Validate(input, _publicSuffixList);

        Assert.Equal(new HostnameValidationResult(hostname, registrableDomain, null), result);
        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData(null, HostnameError.Required)]
    [InlineData("   ", HostnameError.Required)]
    [InlineData("192.0.2.1", HostnameError.IpAddress)]
    [InlineData("192.0.2.1.", HostnameError.IpAddress)]
    [InlineData("127.1", HostnameError.IpAddress)]
    [InlineData("１９２．０．２．１", HostnameError.IpAddress)]
    [InlineData("2001:db8::1", HostnameError.IpAddress)]
    [InlineData("[2001:db8::1]", HostnameError.IpAddress)]
    [InlineData("localhost", HostnameError.MissingDot)]
    [InlineData("ch", HostnameError.MissingDot)]
    [InlineData("co.uk", HostnameError.PublicSuffix)]
    [InlineData("CO.UK.", HostnameError.PublicSuffix)]
    [InlineData("client..ch", HostnameError.InvalidLabel)]
    [InlineData("client.ch..", HostnameError.InvalidLabel)]
    [InlineData(".client.ch", HostnameError.InvalidLabel)]
    [InlineData("-client.ch", HostnameError.InvalidLabel)]
    [InlineData("client-.ch", HostnameError.InvalidLabel)]
    [InlineData("cli_ent.ch", HostnameError.InvalidLabel)]
    [InlineData("cli ent.ch", HostnameError.InvalidLabel)]
    [InlineData("*.client.ch", HostnameError.InvalidLabel)]
    [InlineData("https://client.ch", HostnameError.InvalidLabel)]
    [InlineData("client.ch/path", HostnameError.InvalidLabel)]
    [InlineData("client.ch:443", HostnameError.InvalidLabel)]
    [InlineData("xn--zz.ch", HostnameError.InvalidLabel)]
    [InlineData("client.123", HostnameError.InvalidLabel)]
    public void RejectsInvalidHostnames(string? input, HostnameError error)
    {
        Assert.Equal(new HostnameValidationResult(null, null, error), HostnameValidator.Validate(input, _publicSuffixList));
    }

    [Fact]
    public void RejectsLabelsLongerThan63Characters()
    {
        Assert.True(HostnameValidator.Validate($"{new string('a', 63)}.ch", _publicSuffixList).IsValid);
        Assert.Equal(HostnameError.InvalidLabel, HostnameValidator.Validate($"{new string('a', 64)}.ch", _publicSuffixList).Error);
    }

    [Fact]
    public void RejectsHostnamesLongerThan253Characters()
    {
        var label = new string('a', 60);
        var longest = $"{label}.{label}.{label}.{label}.{new string('a', 6)}.ch";

        Assert.Equal(253, longest.Length);
        Assert.True(HostnameValidator.Validate(longest, _publicSuffixList).IsValid);
        Assert.Equal(HostnameError.TooLong, HostnameValidator.Validate("a" + longest, _publicSuffixList).Error);
        // Short in Unicode, longer than 253 characters once encoded.
        var unicodeLabel = "ü" + new string('a', 45);
        Assert.Equal(HostnameError.TooLong, HostnameValidator.Validate($"{unicodeLabel}.{unicodeLabel}.{unicodeLabel}.{unicodeLabel}.{unicodeLabel}.ch", _publicSuffixList).Error);
    }

    /// <summary>Longest matching suffix wins; unknown top-level domains follow the default rule "*".</summary>
    private sealed class FakePublicSuffixList(params string[] suffixes) : IPublicSuffixList
    {
        public string? GetRegistrableDomain(string hostname)
        {
            var labels = hostname.Split('.');
            for (var i = 0; i < labels.Length; i++)
            {
                if (suffixes.Contains(string.Join('.', labels[i..])))
                {
                    return i == 0 ? null : string.Join('.', labels[(i - 1)..]);
                }
            }

            return labels.Length < 2 ? null : string.Join('.', labels[^2..]);
        }
    }
}

using CertSight.Core.Monitoring;
using Nager.PublicSuffix;
using Nager.PublicSuffix.Models;
using Nager.PublicSuffix.RuleParsers;
using Nager.PublicSuffix.RuleProviders;

namespace CertSight.Infrastructure.Monitoring;

/// <summary>
/// Public Suffix List embedded in the assembly (<c>public_suffix_list.dat</c>, see docs/development.md).
/// Only the ICANN section is used: the registrable domain is the one registered with a registry, which RDAP queries.
/// </summary>
public sealed class PublicSuffixList : IPublicSuffixList
{
    private const string ResourceName = "CertSight.Infrastructure.Monitoring.public_suffix_list.dat";

    private readonly DomainParser _parser;

    public PublicSuffixList()
    {
        using var stream = typeof(PublicSuffixList).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{ResourceName}' is missing.");
        using var reader = new StreamReader(stream);
        var rules = new TldRuleParser(TldRuleDivisionFilter.ICANNOnly).ParseRules(reader.ReadToEnd());
        _parser = new DomainParser(new StaticRuleProvider(rules));
    }

    public string? GetRegistrableDomain(string hostname)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hostname);
        var info = _parser.Parse(hostname);
        if (info is null)
        {
            // Top-level domain missing from the list (e.g. "local"): the default rule "*" of the list applies.
            var labels = hostname.Split('.');
            return labels.Length < 2 ? null : string.Join('.', labels[^2..]);
        }

        return string.IsNullOrEmpty(info.RegistrableDomain) ? null : info.RegistrableDomain;
    }
}

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace CertSight.Architecture.Tests;

// Rule from docs/security.md §2: IgnoreQueryFilters() only in the Worker's scheduling code.
public sealed class TenantIsolationRulesTests
{
    [Theory]
    [InlineData("CertSight.Core")]
    [InlineData("CertSight.Infrastructure")]
    [InlineData("CertSight.Web")]
    public void ProjectDoesNotBypassTenantQueryFilters(string project)
    {
        using var stream = File.OpenRead(Assembly.Load(project).Location);
        using var peReader = new PEReader(stream);
        var metadata = peReader.GetMetadataReader();

        var calls = metadata.MemberReferences
            .Select(handle => metadata.GetString(metadata.GetMemberReference(handle).Name))
            .Where(name => name == "IgnoreQueryFilters")
            .ToList();

        Assert.Empty(calls);
    }
}

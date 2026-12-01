using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace CertSight.Architecture.Tests;

// Rules from docs/architecture.md §3.
public sealed class DependencyRulesTests
{
    public static TheoryData<string, string> ForbiddenDependencies => new()
    {
        { "CertSight.Core", "Microsoft.AspNetCore" },
        { "CertSight.Core", "Microsoft.EntityFrameworkCore" },
        { "CertSight.Core", "Npgsql" },
        { "CertSight.Core", "CertSight.Infrastructure" },
        { "CertSight.Core", "CertSight.Web" },
        { "CertSight.Core", "CertSight.Worker" },
        { "CertSight.Core", "CertSight.Server" },
        { "CertSight.Infrastructure", "CertSight.Web" },
        { "CertSight.Infrastructure", "CertSight.Worker" },
        { "CertSight.Infrastructure", "CertSight.Server" },
        { "CertSight.Web", "CertSight.Worker" },
        { "CertSight.Web", "CertSight.Server" },
        { "CertSight.Worker", "CertSight.Web" },
        { "CertSight.Worker", "CertSight.Server" },
    };

    [Theory]
    [MemberData(nameof(ForbiddenDependencies))]
    public void ProjectDoesNotDependOnForbiddenAssembly(string project, string forbidden)
    {
        var violations = GetTransitiveDependencies(project)
            .Where(name => name == forbidden || name.StartsWith(forbidden + ".", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void WebDoesNotCallLocalAdministrationCommands()
    {
        using var stream = File.OpenRead(Assembly.Load("CertSight.Web").Location);
        using var peReader = new PEReader(stream);
        var metadata = peReader.GetMetadataReader();
        var violations = metadata.MemberReferences.Select(handle => metadata.GetMemberReference(handle))
            .Where(member => member.Parent.Kind == HandleKind.TypeReference)
            .Select(member => (
                Type: metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)member.Parent).Name),
                Method: metadata.GetString(member.Name)))
            .Where(member => member.Type == "WorkerControlService"
                || (member.Type == "ServerSettingsService" && member.Method == "SetAllowPrivateAddressesAsync")
                || (member.Type == "LocalCertificateService" && member.Method is "Generate" or "ExportPublicCertificate"));

        Assert.Empty(violations);
    }

    private static HashSet<string> GetTransitiveDependencies(string assemblyName)
    {
        var dependencies = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<Assembly>([Assembly.Load(assemblyName)]);

        while (pending.TryPop(out var assembly))
        {
            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                if (reference.Name is null || !dependencies.Add(reference.Name))
                {
                    continue;
                }

                try
                {
                    pending.Push(Assembly.Load(reference));
                }
                catch (Exception ex) when (ex is FileNotFoundException or FileLoadException)
                {
                    // Reference without a loadable assembly (e.g. reference-only facade): its name is enough.
                }
            }
        }

        return dependencies;
    }
}

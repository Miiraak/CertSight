using System.Reflection;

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
        { "CertSight.Infrastructure", "CertSight.Web" },
        { "CertSight.Infrastructure", "CertSight.Worker" },
        { "CertSight.Web", "CertSight.Worker" },
        { "CertSight.Worker", "CertSight.Web" },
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

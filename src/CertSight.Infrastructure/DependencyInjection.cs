using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "CertSight";

    public static IServiceCollection AddCertSightDatabase(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName);

        // Validated when the host starts, not at registration: EF Core design-time tools
        // (migrations add, migrations bundle) build the host without a connection string.
        services.AddOptions<DatabaseOptions>()
            .Configure(options => options.ConnectionString = connectionString)
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.ConnectionString),
                $"Connection string 'ConnectionStrings:{ConnectionStringName}' is missing.")
            .ValidateOnStart();

        services.AddDbContext<CertSightDbContext>(options => options.UseNpgsql(connectionString));

        return services;
    }

    private sealed class DatabaseOptions
    {
        public string? ConnectionString { get; set; }
    }
}

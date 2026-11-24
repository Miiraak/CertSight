using System.Net;
using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Identity;
using CertSight.Infrastructure.Monitoring;
using CertSight.Infrastructure.Persistence;
using CertSight.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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

        // No user is set outside the Web host: the tenant stays empty and tenant-owned queries return nothing.
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(provider => provider.GetRequiredService<TenantContext>());
        services.AddDbContext<CertSightDbContext>(options => options.UseNpgsql(connectionString));
        services.AddScoped<OrganizationService>();
        services.AddSingleton<IPublicSuffixList, PublicSuffixList>();
        services.AddScoped<DomainService>();
        services.AddCertSightMonitoring(configuration);

        return services;
    }

    public static IServiceCollection AddCertSightMonitoring(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<MonitoringOptions>()
            .Bind(configuration.GetSection(MonitoringOptions.SectionName))
            .Validate(
                options => options.DnsServers.All(server => IPEndPoint.TryParse(server, out _)),
                "Monitoring:DnsServers doit contenir des adresses IP de résolveurs DNS, avec un port facultatif.")
            .ValidateOnStart();
        services.AddSingleton<ISslCertificateChecker, SslCertificateChecker>();
        services.AddSingleton<IDnsChecker, DnsChecker>();
        services.AddSingleton<IDomainRegistrationChecker>(provider => new RdapChecker(
            new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 3, PooledConnectionLifetime = TimeSpan.FromMinutes(10) }),
            provider.GetRequiredService<IOptions<MonitoringOptions>>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddScoped<AlertService>();
        services.AddScoped<RetentionService>();
        services.AddScoped<DomainCheckRunner>();
        services.AddScoped<MonitoringSettingsService>();
        services.AddScoped<ManualCheckService>();
        services.AddSingleton<WorkerHeartbeatService>();
        services.AddScoped<WorkerControlService>();
        services.AddScoped<ServerStatusService>();
        services.AddScoped<MonitoringQueryService>();
        return services;
    }

    /// <summary>
    /// Registers ASP.NET Core Identity stores, roles and the password and lockout rules of docs/security.md §5.
    /// The host adds its sign-in and cookie configuration to the returned builder.
    /// </summary>
    public static IdentityBuilder AddCertSightIdentity(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<MspRegistrationService>();
        services.AddScoped<ServerSettingsService>();
        services.AddScoped<UserManagementService>();

        return services
            .AddIdentityCore<AppUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 12;
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<CertSightDbContext>()
            .AddClaimsPrincipalFactory<AppUserClaimsPrincipalFactory>();
    }

    private sealed class DatabaseOptions
    {
        public string? ConnectionString { get; set; }
    }
}

using System.Net;
using System.Net.Sockets;
using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Identity;
using CertSight.Infrastructure.Monitoring;
using CertSight.Infrastructure.Persistence;
using CertSight.Infrastructure.Tenancy;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace CertSight.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "CertSight";

    public static IServiceCollection AddCertSightDatabase(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = GetConnectionString(configuration);
        var keysPath = configuration["DataProtection:KeysPath"];
        var protection = services.AddDataProtection();
        if (!string.IsNullOrWhiteSpace(keysPath))
        {
            protection.SetApplicationName("CertSight").PersistKeysToFileSystem(new DirectoryInfo(keysPath));
        }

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

    private static string? GetConnectionString(IConfiguration configuration)
    {
        var configured = configuration.GetConnectionString(ConnectionStringName);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        var host = configuration["POSTGRES_HOST"];
        var database = configuration["POSTGRES_DB"];
        var username = configuration["POSTGRES_USER"];
        var password = configuration["POSTGRES_PASSWORD"];
        if (string.IsNullOrWhiteSpace(password) && configuration["POSTGRES_PASSWORD_FILE"] is { Length: > 0 } passwordFile)
        {
            password = File.ReadAllText(passwordFile).TrimEnd('\r', '\n');
        }

        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(database)
            || string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            return null;
        }

        return new NpgsqlConnectionStringBuilder
        {
            Host = host,
            Port = int.TryParse(configuration["POSTGRES_PORT"], out var port) ? port : 5432,
            Database = database,
            Username = username,
            Password = password,
        }.ConnectionString;
    }

    public static IServiceCollection AddCertSightMonitoring(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<ServerSettingsService>();
        services.AddOptions<MonitoringOptions>()
            .Bind(configuration.GetSection(MonitoringOptions.SectionName))
            .Validate(
                options => options.DnsServers.All(server => IPEndPoint.TryParse(server, out _)),
                "Monitoring:DnsServers doit contenir des adresses IP de résolveurs DNS, avec un port facultatif.")
            .Validate(
                options => IsHttpsUrl(options.RdapBootstrapUrl) && IsHttpsUrl(options.RdapBaseUrl),
                "Monitoring:RdapBootstrapUrl et Monitoring:RdapBaseUrl doivent être des URL HTTPS sans identifiants.")
            .ValidateOnStart();
        services.AddSingleton<ISslCertificateChecker, SslCertificateChecker>();
        services.AddSingleton<IDnsChecker, DnsChecker>();
        services.AddSingleton<ServerNetworkPolicy>();
        services.AddSingleton<IDomainRegistrationChecker>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<MonitoringOptions>>();
            var networkPolicy = provider.GetRequiredService<ServerNetworkPolicy>();
            var timeProvider = provider.GetRequiredService<TimeProvider>();
            return new RdapChecker(
                new HttpClient(CreateRdapHandler(networkPolicy)), options, timeProvider, new WhoisClient(networkPolicy, options, timeProvider));
        });
        services.AddSingleton<IHttpChecker, HttpChecker>();
        services.AddScoped<AlertService>();
        services.AddScoped<RetentionService>();
        services.AddSingleton<DomainCheckLimiter>();
        services.AddScoped<DomainCheckRunner>();
        services.AddScoped<MonitoringSettingsService>();
        services.AddScoped<SmtpSettingsService>();
        services.AddSingleton<ISmtpClientFactory, SmtpClientFactory>();
        services.AddScoped<SmtpTransport>();
        services.AddScoped<NotificationOutboxService>();
        services.AddScoped<ManualCheckService>();
        services.AddSingleton<WorkerHeartbeatService>();
        services.AddScoped<WorkerControlService>();
        services.AddScoped<ServerStatusService>();
        services.AddScoped<MonitoringQueryService>();
        return services;
    }

    internal static SocketsHttpHandler CreateRdapHandler(ServerNetworkPolicy networkPolicy) => new()
    {
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 3,
        PooledConnectionLifetime = TimeSpan.Zero,
        UseProxy = false,
        ConnectCallback = GuardedConnect(networkPolicy),
    };

    /// <summary>
    /// Connects every new HTTP connection, redirects included, to an address accepted by the anti-SSRF guard (docs/security.md §3.2).
    /// The policy is read again for each connection.
    /// </summary>
    internal static Func<SocketsHttpConnectionContext, CancellationToken, ValueTask<Stream>> GuardedConnect(ServerNetworkPolicy networkPolicy) =>
        async (context, cancellationToken) =>
        {
            var allowPrivate = await networkPolicy.AllowsPrivateAddressesAsync(cancellationToken);
            var address = await NetworkGuard.ResolveAsync(context.DnsEndPoint.Host, allowPrivate, cancellationToken);
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        };

    private static bool IsHttpsUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(uri.UserInfo);

    /// <summary>
    /// Registers ASP.NET Core Identity stores, roles and the password and lockout rules of docs/security.md §5.
    /// The host adds its sign-in and cookie configuration to the returned builder.
    /// </summary>
    public static IdentityBuilder AddCertSightIdentity(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<MspRegistrationService>();
        services.TryAddScoped<ServerSettingsService>();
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

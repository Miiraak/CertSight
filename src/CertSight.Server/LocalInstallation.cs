using System.Diagnostics;
using System.Security.Principal;
using System.ServiceProcess;
using CertSight.Infrastructure;
using CertSight.Infrastructure.Monitoring;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace CertSight.Server;

internal static class LocalInstallation
{
    public const string WebService = "CertSightWeb";
    public const string WorkerService = "CertSightWorker";
    private const string EventSource = "CertSight Serveur";
    private static readonly TimeSpan _serviceTimeout = TimeSpan.FromSeconds(45);

    public static string RootPath { get; } = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));

    public static ServiceControllerStatus GetStatus(string serviceName)
    {
        using var service = OpenService(serviceName);
        return service.Status;
    }

    public static void SetRunning(string serviceName, bool running)
    {
        using var service = OpenService(serviceName);
        if (service.Status == ServiceControllerStatus.StartPending)
        {
            service.WaitForStatus(ServiceControllerStatus.Running, _serviceTimeout);
        }
        else if (service.Status == ServiceControllerStatus.StopPending)
        {
            service.WaitForStatus(ServiceControllerStatus.Stopped, _serviceTimeout);
        }

        var target = running ? ServiceControllerStatus.Running : ServiceControllerStatus.Stopped;
        if (service.Status == target)
        {
            return;
        }

        Audit($"Service {serviceName}: demande {(running ? "de démarrage" : "d'arrêt")}.");
        if (running)
        {
            service.Start();
        }
        else
        {
            service.Stop();
        }

        service.WaitForStatus(target, _serviceTimeout);
        Audit($"Service {serviceName}: état {target} confirmé.");
    }

    public static string[] ReadEnvironment(string serviceName)
    {
        using var key = OpenServiceKey(serviceName, writable: false);
        return key.GetValue("Environment") as string[] ?? [];
    }

    public static void SaveEnvironment(string serviceName, string text)
    {
        var entries = ParseEnvironment(text);
        RequireStopped(serviceName);
        Audit($"Configuration du service {serviceName}: modification demandée.");
        using var key = OpenServiceKey(serviceName, writable: true);
        key.SetValue("Environment", entries, RegistryValueKind.MultiString);
        Audit($"Configuration du service {serviceName}: enregistrée, redémarrage nécessaire.");
    }

    internal static string[] ParseEnvironment(string text)
    {
        var entries = text.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            var separator = entry.IndexOf('=');
            if (separator <= 0 || entry.Contains('\0'))
            {
                throw new ArgumentException("Chaque ligne doit avoir la forme Nom__Cle=valeur.");
            }

            var name = entry[..separator];
            if (!name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
                || !char.IsAsciiLetter(name[0]) || !names.Add(name))
            {
                throw new ArgumentException("Les noms de variables doivent être valides et uniques.");
            }
        }

        return entries;
    }

    public static string ReadWebUrls()
    {
        using var key = OpenServiceKey(WebService, writable: false);
        var imagePath = key.GetValue("ImagePath") as string
            ?? throw new InvalidOperationException("Commande du service Web absente.");
        var separator = imagePath.IndexOf(" --urls ", StringComparison.OrdinalIgnoreCase);
        return separator >= 0 ? imagePath[(separator + 8)..] : "";
    }

    public static void SaveWebUrls(string urls)
    {
        ValidateWebUrls(urls);
        RequireStopped(WebService);
        var executable = Path.Combine(RootPath, "web", "CertSight.Web.exe");
        if (!File.Exists(executable))
        {
            throw new FileNotFoundException("Exécutable Web introuvable.", executable);
        }

        Audit("Adresses d'écoute Web : modification demandée.");
        using var key = OpenServiceKey(WebService, writable: true);
        key.SetValue("ImagePath", $"\"{executable}\" --urls {urls}", RegistryValueKind.String);
        Audit("Adresses d'écoute Web enregistrées. Redémarrage nécessaire.");
    }

    internal static void ValidateWebUrls(string urls)
    {
        if (string.IsNullOrWhiteSpace(urls) || urls.Any(c => char.IsWhiteSpace(c) || c is '"' or '\'')
            || urls.Split(';').Any(value => !Uri.TryCreate(value, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
                || uri.AbsolutePath != "/" || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0))
        {
            throw new ArgumentException("Indiquez des adresses http:// ou https:// séparées par ;, sans espace. Utilisez 0.0.0.0 pour toutes les interfaces IPv4.");
        }
    }

    public static ServiceProvider CreateServices(IConfiguration configuration)
    {
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddEventLog(options =>
        {
            options.SourceName = EventSource;
            options.LogName = "Application";
        }));
        services.AddCertSightDatabase(configuration);
        services.AddOptions<LocalHttpsOptions>().Bind(configuration.GetSection(LocalHttpsOptions.SectionName));
        services.AddSingleton<LocalCertificateService>();
        return services.BuildServiceProvider(validateScopes: true);
    }

    internal static ConfigurationManager LoadConfiguration(string webPath, string[] entries)
    {
        var environment = ParseEnvironment(string.Join('\n', entries))
            .Select(entry => entry.Split('=', 2))
            .ToDictionary(parts => parts[0].Replace("__", ":", StringComparison.Ordinal), parts => (string?)parts[1],
                StringComparer.OrdinalIgnoreCase);
        var environmentName = environment.GetValueOrDefault("DOTNET_ENVIRONMENT")
            ?? environment.GetValueOrDefault("ASPNETCORE_ENVIRONMENT") ?? "Production";
        if (environmentName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new InvalidOperationException("Le nom d'environnement du service Web est invalide.");
        }

        var configuration = new ConfigurationManager();
        configuration.SetBasePath(webPath)
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile($"appsettings.{environmentName}.json", optional: true)
            .AddInMemoryCollection(environment);
        return configuration;
    }

    public static void RequireStopped(string serviceName)
    {
        if (GetStatus(serviceName) != ServiceControllerStatus.Stopped)
        {
            throw new InvalidOperationException("Arrêtez d'abord le service concerné dans l'onglet Services.");
        }
    }

    public static void OpenEventViewer()
    {
        using var process = Process.Start(new ProcessStartInfo(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "eventvwr.exe"))
        { UseShellExecute = true });
    }

    public static void Audit(string message)
    {
        if (!EventLog.SourceExists(EventSource))
        {
            EventLog.CreateEventSource(EventSource, "Application");
        }

        using var identity = WindowsIdentity.GetCurrent();
        EventLog.WriteEntry(EventSource, $"{identity.User?.Value}: {message}", EventLogEntryType.Information);
    }

    private static ServiceController OpenService(string serviceName)
    {
        ValidateServiceName(serviceName);
        return new ServiceController(serviceName, ".");
    }

    private static RegistryKey OpenServiceKey(string serviceName, bool writable)
    {
        ValidateServiceName(serviceName);
        return Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{serviceName}", writable)
            ?? throw new InvalidOperationException($"Service {serviceName} absent. Relancez l'installeur CertSight.");
    }

    private static void ValidateServiceName(string serviceName)
    {
        if (serviceName is not (WebService or WorkerService))
        {
            throw new ArgumentException("Ce service n'appartient pas à CertSight.", nameof(serviceName));
        }
    }
}

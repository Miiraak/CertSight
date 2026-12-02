using System.ComponentModel;
using System.Data.Common;
using System.Diagnostics;
using System.Security.Cryptography;
using System.ServiceProcess;
using System.Text;
using CertSight.Infrastructure.Monitoring;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CertSight.Server;

internal sealed record ServiceSample(ServiceControllerStatus? Status, double? CpuPercent, long? MemoryBytes);

internal sealed record ServerSnapshot(
    DateTime At, ServiceSample Web, ServiceSample Worker, ServerOverview? Overview, bool? AllowsPrivateAddresses, string? Error);

/// <summary>
/// Live figures of the console: Windows services, their processes and the installation overview read from PostgreSQL.
/// The database services are kept between samples and rebuilt when the Web service configuration changes.
/// Not reentrant: one collection at a time.
/// </summary>
internal sealed class ServerMonitor : IAsyncDisposable
{
    private readonly ProcessSampler _web = new("CertSight.Web");
    private readonly ProcessSampler _worker = new("CertSight.Worker");
    private ConfigurationManager? _configuration;
    private ServiceProvider? _services;
    private string? _configurationKey;

    public async Task<ServerSnapshot> CollectAsync(CancellationToken cancellationToken)
    {
        var (web, worker) = await Task.Run(
            () => (Sample(LocalInstallation.WebService, _web), Sample(LocalInstallation.WorkerService, _worker)), cancellationToken);
        try
        {
            var services = await GetServicesAsync();
            await using var scope = services.CreateAsyncScope();
            var overview = await scope.ServiceProvider.GetRequiredService<ServerStatusService>().GetOverviewAsync(cancellationToken);
            bool? allowsPrivate = overview.Database.Health == ModuleHealth.Error
                ? null
                : await scope.ServiceProvider.GetRequiredService<ServerNetworkPolicy>().AllowsPrivateAddressesAsync(cancellationToken);
            return new(DateTime.Now, web, worker, overview, allowsPrivate, null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return new(DateTime.Now, web, worker, null, null, Describe(exception));
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_services is not null)
        {
            await _services.DisposeAsync();
        }

        _configuration?.Dispose();
    }

    // Never display connection strings or configuration values (docs/security.md §4).
    private static string Describe(Exception exception) => exception switch
    {
        DbException or System.TimeoutException => "PostgreSQL injoignable ou connexion refusée.",
        IOException or UnauthorizedAccessException => "Fichiers de configuration du Web illisibles.",
        ArgumentException or InvalidOperationException => exception.Message,
        _ => exception.GetType().Name,
    };

    private async Task<ServiceProvider> GetServicesAsync()
    {
        var webPath = Path.Combine(LocalInstallation.RootPath, "web");
        var environment = LocalInstallation.ReadEnvironment(LocalInstallation.WebService);
        var key = ConfigurationKey(webPath, environment);
        if (_services is not null && key == _configurationKey)
        {
            return _services;
        }

        if (_services is not null)
        {
            await _services.DisposeAsync();
            _services = null;
        }

        _configuration?.Dispose();
        _configuration = LocalInstallation.LoadConfiguration(webPath, environment);
        _services = LocalInstallation.CreateServices(_configuration);
        _configurationKey = key;
        return _services;
    }

    /// <summary>Fingerprint of the Web configuration; a hash so that secrets are not kept for comparison.</summary>
    private static string ConfigurationKey(string webPath, string[] environment)
    {
        var files = Directory.Exists(webPath)
            ? Directory.EnumerateFiles(webPath, "appsettings*.json").Order(StringComparer.Ordinal)
                .Select(file => $"{file}:{File.GetLastWriteTimeUtc(file).Ticks}")
            : [];
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', environment.Concat(files)))));
    }

    private static ServiceSample Sample(string serviceName, ProcessSampler sampler)
    {
        ServiceControllerStatus status;
        try
        {
            status = LocalInstallation.GetStatus(serviceName);
        }
        catch (InvalidOperationException)
        {
            sampler.Reset();
            return new(null, null, null);
        }

        if (status != ServiceControllerStatus.Running)
        {
            sampler.Reset();
            return new(status, null, null);
        }

        var (cpu, memory) = sampler.Sample();
        return new(status, cpu, memory);
    }
}

/// <summary>Processor and memory use of the processes of one executable, between two samples.</summary>
internal sealed class ProcessSampler(string processName)
{
    private TimeSpan? _lastProcessorTime;
    private long _lastTimestamp;

    public void Reset() => _lastProcessorTime = null;

    public (double? CpuPercent, long? MemoryBytes) Sample()
    {
        var processes = Process.GetProcessesByName(processName);
        try
        {
            if (processes.Length == 0)
            {
                Reset();
                return (null, null);
            }

            var processorTime = TimeSpan.Zero;
            long memory = 0;
            foreach (var process in processes)
            {
                processorTime += process.TotalProcessorTime;
                memory += process.WorkingSet64;
            }

            var now = Stopwatch.GetTimestamp();
            double? cpu = _lastProcessorTime is { } last
                ? CpuPercent(processorTime - last, Stopwatch.GetElapsedTime(_lastTimestamp, now), Environment.ProcessorCount)
                : null;
            (_lastProcessorTime, _lastTimestamp) = (processorTime, now);
            return (cpu, memory);
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            Reset();
            return (null, null);
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    /// <summary>Share of the whole machine, as the Windows task manager; a restarted process yields 0 rather than a negative value.</summary>
    internal static double CpuPercent(TimeSpan processorTime, TimeSpan elapsed, int processorCount) =>
        elapsed <= TimeSpan.Zero || processorCount <= 0
            ? 0
            : Math.Clamp(processorTime / elapsed / processorCount * 100, 0, 100);
}

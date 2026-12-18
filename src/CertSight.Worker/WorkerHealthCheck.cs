using CertSight.Infrastructure;
using CertSight.Infrastructure.Monitoring;
using Microsoft.Extensions.DependencyInjection;

namespace CertSight.Worker;

internal static partial class WorkerHealthCheck
{
    public static async Task<int> RunAsync()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = [] });
        builder.Services.AddCertSightDatabase(builder.Configuration);
        using var host = builder.Build();
        try
        {
            var status = await host.Services.GetRequiredService<WorkerHeartbeatService>().GetStatusAsync(CancellationToken.None);
            return status.Running ? 0 : 1;
        }
        catch (Exception exception)
        {
            LogHealthCheckFailed(host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("CertSight.Worker.Healthcheck"), exception);
            return 1;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Worker health check failed.")]
    private static partial void LogHealthCheckFailed(ILogger logger, Exception exception);
}

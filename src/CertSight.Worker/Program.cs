using CertSight.Infrastructure;
using CertSight.Worker;

if (args is ["--healthcheck"])
{
    return await WorkerHealthCheck.RunAsync();
}

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddCertSightDatabase(builder.Configuration);
builder.Services.AddSingleton<DueCheckScheduler>();
builder.Services.AddSingleton<NotificationScheduler>();
builder.Services.AddHostedService<MonitoringWorker>();

var host = builder.Build();
await host.RunAsync();
return 0;

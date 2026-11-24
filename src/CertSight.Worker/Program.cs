using CertSight.Infrastructure;
using CertSight.Worker;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(options => options.ServiceName = "CertSightWorker");
builder.Services.AddSystemd();
builder.Services.AddCertSightDatabase(builder.Configuration);
builder.Services.AddSingleton<DueCheckScheduler>();
builder.Services.AddSingleton<NotificationScheduler>();
builder.Services.AddHostedService<MonitoringWorker>();

var host = builder.Build();
host.Run();

using CertSight.Infrastructure;
using CertSight.Worker;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddCertSightDatabase(builder.Configuration);
builder.Services.AddHostedService<MonitoringWorker>();

var host = builder.Build();
host.Run();

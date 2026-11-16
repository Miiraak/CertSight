using CertSight.Infrastructure;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddCertSightDatabase(builder.Configuration);

var host = builder.Build();
host.Run();

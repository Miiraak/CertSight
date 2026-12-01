using CertSight.Infrastructure;
using CertSight.Infrastructure.Monitoring;
using CertSight.Infrastructure.Persistence;
using CertSight.Web.Components;
using CertSight.Web.Components.Account;
using CertSight.Web.Components.Pages;
using CertSight.Web.Security;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseWindowsService(options => options.ServiceName = "CertSightWeb");
builder.Host.UseSystemd();

// Add services to the container.
builder.Services.AddCertSightDatabase(builder.Configuration);
builder.Services.AddCertSightSecurity();
builder.AddLocalHttps();
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();
_ = app.Services.GetRequiredService<LocalCertificateService>();

app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
});

// Development convenience: a fresh clone (or a pulled migration) works without running "dotnet ef database update".
if (app.Environment.IsDevelopment())
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<CertSightDbContext>().Database.MigrateAsync();
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.UseTenantContext();
app.UseRequiredPasswordChange();

// Pages declare [Authorize] or [AllowAnonymous]; other endpoints fall back to requiring an authenticated user.
app.MapStaticAssets().AllowAnonymous();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();
app.MapIdentityEndpoints();
app.MapWorkerStatus();

app.Run();

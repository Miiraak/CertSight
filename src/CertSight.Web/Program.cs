using System.Net;
using CertSight.Infrastructure;
using CertSight.Infrastructure.Persistence;
using CertSight.Web.Components;
using CertSight.Web.Components.Account;
using CertSight.Web.Components.Pages;
using CertSight.Web.Security;
using Microsoft.AspNetCore.HttpOverrides;

if (args is ["--healthcheck", var healthPath])
{
    return await CheckHealthAsync(healthPath);
}

var builder = WebApplication.CreateBuilder(args);
var certificatePasswordKey = "Kestrel:Certificates:Default:Password";
if (string.IsNullOrEmpty(builder.Configuration[certificatePasswordKey]))
{
    builder.Configuration[certificatePasswordKey] = null;
}
KestrelCertificateValidator.Validate(builder.Configuration);

// Add services to the container.
builder.Services.AddCertSightDatabase(builder.Configuration);
builder.Services.AddCertSightSecurity();
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
AddForwardedHeaders(builder);

var app = builder.Build();

app.UseForwardedHeaders();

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
app.MapMonitoringExports();
app.MapCertSightHealth();

await app.RunAsync();
return 0;

static void AddForwardedHeaders(WebApplicationBuilder builder)
{
    var configuration = builder.Configuration.GetSection("ForwardedHeaders");
    var knownProxies = configuration.GetSection("KnownProxies").GetChildren()
        .Where(child => !string.IsNullOrWhiteSpace(child.Value))
        .Select(child => IPAddress.Parse(child.Value!))
        .ToArray();
    var knownNetworks = configuration.GetSection("KnownNetworks").GetChildren()
        .Where(child => !string.IsNullOrWhiteSpace(child.Value))
        .Select(child => System.Net.IPNetwork.Parse(child.Value!))
        .ToArray();

    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("127.0.0.0/8"));
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("::1/128"));
        foreach (var proxy in knownProxies)
        {
            options.KnownProxies.Add(proxy);
        }

        foreach (var network in knownNetworks)
        {
            options.KnownIPNetworks.Add(network);
        }
    });
}

static async Task<int> CheckHealthAsync(string path)
{
    if (path is not ("/healthz" or "/healthz/ready"))
    {
        return 2;
    }

    using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
    try
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:8080{path}");
        request.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
        using var response = await client.SendAsync(request);
        return response.IsSuccessStatusCode ? 0 : 1;
    }
    catch (HttpRequestException)
    {
        return 1;
    }
    catch (TaskCanceledException)
    {
        return 1;
    }
}

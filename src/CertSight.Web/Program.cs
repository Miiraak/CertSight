using CertSight.Infrastructure;
using CertSight.Web.Components;
using CertSight.Web.Components.Account;
using CertSight.Web.Security;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddCertSightDatabase(builder.Configuration);
builder.Services.AddCertSightSecurity();
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAntiforgery();
app.UseTenantContext();
app.UseRequiredPasswordChange();

// Pages declare [Authorize] or [AllowAnonymous]; other endpoints fall back to requiring an authenticated user.
app.MapStaticAssets().AllowAnonymous();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();
app.MapIdentityEndpoints();

app.Run();

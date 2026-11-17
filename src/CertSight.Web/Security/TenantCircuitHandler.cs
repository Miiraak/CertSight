using CertSight.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace CertSight.Web.Security;

/// <summary>
/// Sets the tenant of an interactive circuit's scope from its authentication state, and keeps it up to date
/// (e.g. signed out by revalidation). <see cref="HttpContext"/> is not available in circuits.
/// </summary>
internal sealed class TenantCircuitHandler(AuthenticationStateProvider authenticationStateProvider, TenantContext tenantContext)
    : CircuitHandler, IDisposable
{
    public override async Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        authenticationStateProvider.AuthenticationStateChanged += OnAuthenticationStateChanged;
        await SetUserAsync(authenticationStateProvider.GetAuthenticationStateAsync());
    }

    public override Task OnConnectionUpAsync(Circuit circuit, CancellationToken cancellationToken) =>
        SetUserAsync(authenticationStateProvider.GetAuthenticationStateAsync());

    public void Dispose() => authenticationStateProvider.AuthenticationStateChanged -= OnAuthenticationStateChanged;

    private void OnAuthenticationStateChanged(Task<AuthenticationState> state) => _ = SetUserAsync(state);

    private async Task SetUserAsync(Task<AuthenticationState> state)
    {
        try
        {
            tenantContext.SetUser((await state).User);
        }
        catch (Exception) when (!state.IsCompletedSuccessfully)
        {
            // Authentication state unavailable: fail closed.
            tenantContext.SetUser(new());
        }
    }
}

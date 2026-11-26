using CertSight.Infrastructure.Identity;
using Microsoft.Extensions.Options;

namespace CertSight.Web.Security;

/// <summary>
/// Whether <c>/Account/Register</c> may create an MSP account, according to server settings
/// and whether the first account exists or the server administrator opened public registration.
/// </summary>
public sealed class RegistrationAvailability(IOptions<RegistrationOptions> options, IServiceScopeFactory scopeFactory)
{
    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken)
    {
        // Own scope: the page and the navigation menu may query the request's DbContext at the same time.
        await using var scope = scopeFactory.CreateAsyncScope();
        var settings = scope.ServiceProvider.GetRequiredService<ServerSettingsService>();
        return await settings.IsRegistrationEnabledAsync(options.Value.Enabled, cancellationToken)
            && await settings.CanRegisterMspAccountAsync(cancellationToken);
    }
}

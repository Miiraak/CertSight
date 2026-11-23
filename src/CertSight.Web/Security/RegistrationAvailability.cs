using CertSight.Infrastructure.Identity;
using Microsoft.Extensions.Options;

namespace CertSight.Web.Security;

/// <summary>
/// Whether <c>/Account/Register</c> may create an MSP account: allowed by configuration (<see cref="RegistrationOptions"/>)
/// and either no account exists yet or the server administrator opened public registration.
/// </summary>
public sealed class RegistrationAvailability(IOptions<RegistrationOptions> options, IServiceScopeFactory scopeFactory)
{
    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled)
        {
            return false;
        }

        // Own scope: the page and the navigation menu may query the request's DbContext at the same time.
        await using var scope = scopeFactory.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ServerSettingsService>().CanRegisterMspAccountAsync(cancellationToken);
    }
}

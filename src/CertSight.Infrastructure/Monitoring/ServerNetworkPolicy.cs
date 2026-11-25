using CertSight.Infrastructure.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Monitoring;

public sealed class ServerNetworkPolicy(IServiceScopeFactory scopeFactory, IOptions<MonitoringOptions> options)
{
    public async Task<bool> AllowsPrivateAddressesAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ServerSettingsService>()
            .AllowsPrivateAddressesAsync(options.Value.AllowPrivateAddresses, cancellationToken);
    }
}

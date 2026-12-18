using CertSight.Infrastructure.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Monitoring;

public sealed class ServerNetworkPolicy
{
    private readonly Func<CancellationToken, Task<bool>> _readPolicy;

    public ServerNetworkPolicy(IServiceScopeFactory scopeFactory, IOptions<MonitoringOptions> options)
        : this(cancellationToken => ReadAsync(scopeFactory, options, cancellationToken))
    {
    }

    internal ServerNetworkPolicy(Func<CancellationToken, Task<bool>> readPolicy) => _readPolicy = readPolicy;

    public Task<bool> AllowsPrivateAddressesAsync(CancellationToken cancellationToken) => _readPolicy(cancellationToken);

    private static async Task<bool> ReadAsync(
        IServiceScopeFactory scopeFactory, IOptions<MonitoringOptions> options, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ServerSettingsService>()
            .AllowsPrivateAddressesAsync(options.Value.AllowPrivateAddresses, cancellationToken);
    }
}

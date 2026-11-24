using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CertSight.Infrastructure.Identity;

/// <summary>
/// Settings of the whole installation. Changes must be restricted to server administrators
/// (<c>AuthorizationPolicies.RequireServerAdmin</c>); reading is allowed to anyone, including anonymous visitors.
/// </summary>
public sealed partial class ServerSettingsService(CertSightDbContext dbContext, TimeProvider timeProvider, ILogger<ServerSettingsService> logger)
{
    public async Task<bool> IsPublicRegistrationEnabledAsync(CancellationToken cancellationToken) =>
        await dbContext.ServerSettings.AsNoTracking()
            .Where(s => s.Id == ServerSettings.SingletonId)
            .Select(s => s.PublicRegistrationEnabled)
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// The first MSP account can always be created (setup of the installation); further ones only when the server
    /// administrator opened public registration (docs/security.md §5).
    /// </summary>
    public async Task<bool> CanRegisterMspAccountAsync(CancellationToken cancellationToken) =>
        !await dbContext.MspAccounts.AnyAsync(cancellationToken)
        || await IsPublicRegistrationEnabledAsync(cancellationToken);

    public async Task SetPublicRegistrationAsync(bool enabled, Guid? actorId, CancellationToken cancellationToken)
    {
        var settings = await dbContext.ServerSettings.SingleOrDefaultAsync(s => s.Id == ServerSettings.SingletonId, cancellationToken);
        if (settings is null)
        {
            settings = new ServerSettings();
            dbContext.ServerSettings.Add(settings);
        }

        settings.SetPublicRegistration(enabled, timeProvider.GetUtcNow());
        await dbContext.SaveChangesAsync(cancellationToken);
        LogPublicRegistrationChanged(logger, enabled, actorId);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Public MSP registration set to {Enabled} by {ActorId}.")]
    private static partial void LogPublicRegistrationChanged(ILogger logger, bool enabled, Guid? actorId);
}

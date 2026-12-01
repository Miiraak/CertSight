using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CertSight.Infrastructure.Identity;

/// <summary>
/// Installation settings: registration requires the owner MSP administrator; network policy is changed
/// only by the elevated local console (docs/security.md §5). Reading also serves anonymous registration pages.
/// </summary>
public sealed partial class ServerSettingsService(CertSightDbContext dbContext, TimeProvider timeProvider, ILogger<ServerSettingsService> logger)
{
    public async Task<bool> IsRegistrationEnabledAsync(bool configuredDefault, CancellationToken cancellationToken) =>
        (await dbContext.ServerSettings.AsNoTracking()
            .Where(s => s.Id == ServerSettings.SingletonId)
            .Select(s => s.RegistrationEnabledOverride)
            .SingleOrDefaultAsync(cancellationToken)) ?? configuredDefault;

    public async Task<bool> AllowsPrivateAddressesAsync(bool configuredDefault, CancellationToken cancellationToken) =>
        (await dbContext.ServerSettings.AsNoTracking()
            .Where(s => s.Id == ServerSettings.SingletonId)
            .Select(s => s.AllowPrivateAddressesOverride)
            .SingleOrDefaultAsync(cancellationToken)) ?? configuredDefault;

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
        await UpdateAsync(settings => settings.SetPublicRegistration(enabled, timeProvider.GetUtcNow()), cancellationToken);
        LogPublicRegistrationChanged(logger, enabled, actorId);
    }

    public async Task SetRegistrationEnabledAsync(bool enabled, Guid? actorId, CancellationToken cancellationToken)
    {
        await UpdateAsync(settings => settings.SetRegistrationEnabled(enabled, timeProvider.GetUtcNow()), cancellationToken);
        LogRegistrationChanged(logger, enabled, actorId);
    }

    public async Task SetAllowPrivateAddressesAsync(bool enabled, Guid? actorId, CancellationToken cancellationToken)
    {
        await UpdateAsync(settings => settings.SetAllowPrivateAddresses(enabled, timeProvider.GetUtcNow()), cancellationToken);
        LogPrivateAddressesChanged(logger, enabled, actorId);
    }

    private async Task UpdateAsync(Action<ServerSettings> update, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(
            "SELECT pg_advisory_xact_lock(hashtextextended('CertSight.ServerSettings', 0))", cancellationToken);
        var settings = await dbContext.ServerSettings.SingleOrDefaultAsync(s => s.Id == ServerSettings.SingletonId, cancellationToken);
        if (settings is null)
        {
            settings = new ServerSettings();
            dbContext.ServerSettings.Add(settings);
        }

        update(settings);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Public MSP registration set to {Enabled} by {ActorId}.")]
    private static partial void LogPublicRegistrationChanged(ILogger logger, bool enabled, Guid? actorId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "MSP registration set to {Enabled} by {ActorId}.")]
    private static partial void LogRegistrationChanged(ILogger logger, bool enabled, Guid? actorId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Private network access set to {Enabled} by {ActorId}.")]
    private static partial void LogPrivateAddressesChanged(ILogger logger, bool enabled, Guid? actorId);
}

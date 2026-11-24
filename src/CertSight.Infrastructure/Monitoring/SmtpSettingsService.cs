using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace CertSight.Infrastructure.Monitoring;

public sealed record SmtpSettingsValues(string Host, int Port, SmtpSecurity Security, string Sender, string? Username, bool HasPassword);

public enum SmtpSettingsResult
{
    Saved,
    Invalid,
    KeysPathMissing,
}

public sealed partial class SmtpSettingsService(
    CertSightDbContext dbContext,
    ITenantContext tenant,
    IDataProtectionProvider protectionProvider,
    IConfiguration configuration,
    ILogger<SmtpSettingsService> logger)
{
    public const string PasswordPurpose = "CertSight.SmtpPassword.v1";

    public async Task<SmtpSettingsValues?> GetAsync(CancellationToken cancellationToken)
    {
        var settings = await dbContext.SmtpSettings.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        return settings is null ? null : new(settings.Host, settings.Port, settings.Security, settings.Sender, settings.Username, settings.ProtectedPassword is not null);
    }

    public async Task<SmtpSettingsResult> SaveAsync(
        string host, int port, SmtpSecurity security, string sender, string? username, string? password, CancellationToken cancellationToken)
    {
        var accountId = tenant.MspAccountId ?? throw new InvalidOperationException("SMTP settings require a tenant.");
        if (string.IsNullOrWhiteSpace(configuration["DataProtection:KeysPath"]))
        {
            return SmtpSettingsResult.KeysPathMissing;
        }

        var settings = await dbContext.SmtpSettings.SingleOrDefaultAsync(cancellationToken);
        var encryptedPassword = settings?.ProtectedPassword;
        if (string.IsNullOrWhiteSpace(username))
        {
            encryptedPassword = null;
        }
        else if (!string.IsNullOrEmpty(password))
        {
            if (password.Length > 1024)
            {
                return SmtpSettingsResult.Invalid;
            }

            encryptedPassword = protectionProvider.CreateProtector(PasswordPurpose).Protect(password);
        }

        settings ??= new SmtpSettings(accountId);
        try
        {
            settings.Change(host, port, security, sender, username, encryptedPassword);
        }
        catch (ArgumentException)
        {
            return SmtpSettingsResult.Invalid;
        }

        if (dbContext.Entry(settings).State == EntityState.Detached)
        {
            dbContext.SmtpSettings.Add(settings);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        LogSaved(logger, accountId, tenant.UserId);
        return SmtpSettingsResult.Saved;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "SMTP settings saved for MSP account {MspAccountId} by {ActorId}.")]
    private static partial void LogSaved(ILogger logger, Guid mspAccountId, Guid? actorId);
}

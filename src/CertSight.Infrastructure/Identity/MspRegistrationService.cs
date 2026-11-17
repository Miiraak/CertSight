using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace CertSight.Infrastructure.Identity;

public sealed record MspRegistrationResult(AppUser? User, IReadOnlyList<IdentityError> Errors)
{
    public bool Succeeded => User is not null;
}

/// <summary>Creates an <see cref="MspAccount"/> and its first <see cref="Roles.MspAdmin"/> user, atomically.</summary>
public sealed partial class MspRegistrationService(
    CertSightDbContext dbContext,
    UserManager<AppUser> userManager,
    TimeProvider timeProvider,
    ILogger<MspRegistrationService> logger)
{
    public async Task<MspRegistrationResult> RegisterAsync(
        string mspName, string email, string password, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var account = new MspAccount(mspName, timeProvider.GetUtcNow());
        dbContext.MspAccounts.Add(account);
        await dbContext.SaveChangesAsync(cancellationToken);

        var user = new AppUser(account.Id, email) { Email = email };
        var result = await userManager.CreateAsync(user, password);
        if (result.Succeeded)
        {
            result = await userManager.AddToRoleAsync(user, Roles.MspAdmin);
        }

        if (!result.Succeeded)
        {
            // The transaction rolls back on dispose; forget the entities it no longer contains.
            dbContext.ChangeTracker.Clear();
            return new MspRegistrationResult(null, [.. result.Errors]);
        }

        await transaction.CommitAsync(cancellationToken);
        LogRegistered(logger, account.Id, user.Id);
        return new MspRegistrationResult(user, []);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "MSP account {MspAccountId} registered with administrator {UserId}.")]
    private static partial void LogRegistered(ILogger logger, Guid mspAccountId, Guid userId);
}

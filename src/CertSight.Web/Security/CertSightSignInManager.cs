using System.Security.Claims;
using CertSight.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace CertSight.Web.Security;

/// <summary>
/// Refuses sign-in to disabled users, rejects their existing sessions when they are revalidated, records the last sign-in
/// and logs every password sign-in attempt by user ID (never the e-mail address or the password).
/// </summary>
internal sealed partial class CertSightSignInManager(
    UserManager<AppUser> userManager,
    IHttpContextAccessor contextAccessor,
    IUserClaimsPrincipalFactory<AppUser> claimsFactory,
    IOptions<IdentityOptions> optionsAccessor,
    ILogger<SignInManager<AppUser>> logger,
    IAuthenticationSchemeProvider schemes,
    IUserConfirmation<AppUser> confirmation,
    TimeProvider timeProvider)
    : SignInManager<AppUser>(userManager, contextAccessor, claimsFactory, optionsAccessor, logger, schemes, confirmation)
{
    public override async Task<bool> CanSignInAsync(AppUser user) => !user.IsDisabled && await base.CanSignInAsync(user);

    public override async Task<SignInResult> PasswordSignInAsync(string userName, string password, bool isPersistent, bool lockoutOnFailure)
    {
        if (await UserManager.FindByNameAsync(userName) is { } user)
        {
            return await PasswordSignInAsync(user, password, isPersistent, lockoutOnFailure);
        }

        LogUnknownAccount(Logger);
        return SignInResult.Failed;
    }

    public override async Task<SignInResult> PasswordSignInAsync(AppUser user, string password, bool isPersistent, bool lockoutOnFailure)
    {
        ArgumentNullException.ThrowIfNull(user);
        var result = await base.PasswordSignInAsync(user, password, isPersistent, lockoutOnFailure);
        if (result.Succeeded)
        {
            user.SignedIn(timeProvider.GetUtcNow());
            await UserManager.UpdateAsync(user);
            LogSignedIn(Logger, user.Id, user.MspAccountId);
        }
        else if (result.IsLockedOut)
        {
            LogLockedOut(Logger, user.Id, user.MspAccountId);
        }
        else if (result.IsNotAllowed)
        {
            LogNotAllowed(Logger, user.Id, user.MspAccountId);
        }
        else
        {
            LogFailed(Logger, user.Id, user.MspAccountId);
        }

        return result;
    }

    public override async Task<AppUser?> ValidateSecurityStampAsync(ClaimsPrincipal? principal) =>
        await base.ValidateSecurityStampAsync(principal) is { IsDisabled: false } user ? user : null;

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} signed in (MSP account {MspAccountId}).")]
    private static partial void LogSignedIn(ILogger logger, Guid userId, Guid mspAccountId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sign-in failed for user {UserId}: wrong password (MSP account {MspAccountId}).")]
    private static partial void LogFailed(ILogger logger, Guid userId, Guid mspAccountId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sign-in refused for user {UserId}: account locked out (MSP account {MspAccountId}).")]
    private static partial void LogLockedOut(ILogger logger, Guid userId, Guid mspAccountId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sign-in refused for user {UserId}: account disabled (MSP account {MspAccountId}).")]
    private static partial void LogNotAllowed(ILogger logger, Guid userId, Guid mspAccountId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sign-in failed for an unknown account.")]
    private static partial void LogUnknownAccount(ILogger logger);
}

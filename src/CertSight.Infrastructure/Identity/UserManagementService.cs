using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CertSight.Infrastructure.Identity;

public enum UserOperationStatus
{
    Succeeded,
    NotFound,
    InvalidOrganizations,
    NotClientUser,
    CannotDisableSelf,
    CannotChangeSelf,
    CannotChangeAdministrator,
    IdentityFailed,
}

public sealed record UserOperationResult(UserOperationStatus Status, IReadOnlyList<IdentityError> Errors)
{
    public bool Succeeded => Status == UserOperationStatus.Succeeded;

    internal static UserOperationResult Of(UserOperationStatus status) => new(status, []);
}

public sealed record ManagedUser(
    Guid Id,
    string Email,
    string? Role,
    bool IsDisabled,
    bool MustChangePassword,
    IReadOnlyList<Organization> Organizations,
    DateTimeOffset? LastSignInAt = null,
    DateTimeOffset? LockedUntil = null);

/// <summary>
/// Users of the current tenant's MSP account, managed by its administrators. <see cref="AppUser"/> has no
/// tenant query filter: every query here filters on <see cref="ITenantContext.MspAccountId"/> explicitly.
/// Users and organizations of another MSP account are reported as not found.
/// </summary>
public sealed partial class UserManagementService(
    CertSightDbContext dbContext,
    UserManager<AppUser> userManager,
    ITenantContext tenant,
    TimeProvider timeProvider,
    ILogger<UserManagementService> logger)
{
    /// <summary>Roles an administrator can give to the users they create.</summary>
    public static IReadOnlyList<string> AssignableRoles { get; } = [Roles.MspOperator, Roles.ClientUser];

    public Task<List<ManagedUser>> ListAsync(CancellationToken cancellationToken) => QueryAsync(null, cancellationToken);

    public async Task<ManagedUser?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        (await QueryAsync(id, cancellationToken)).SingleOrDefault();

    /// <summary>Creates a user who must replace <paramref name="password"/> at their first sign-in.</summary>
    public async Task<UserOperationResult> CreateAsync(
        string email, string password, string role, IReadOnlyCollection<Guid> organizationIds, CancellationToken cancellationToken)
    {
        if (!AssignableRoles.Contains(role))
        {
            throw new ArgumentOutOfRangeException(nameof(role), role, "Role cannot be assigned by an administrator.");
        }

        if (role != Roles.ClientUser && organizationIds.Count > 0)
        {
            throw new ArgumentException("Only client users are members of organizations.", nameof(organizationIds));
        }

        var mspAccountId = tenant.MspAccountId
            ?? throw new InvalidOperationException("A user can only be created for a tenant.");
        var ids = organizationIds.Distinct().ToList();
        if (!await AreVisibleOrganizationsAsync(ids, cancellationToken))
        {
            return UserOperationResult.Of(UserOperationStatus.InvalidOrganizations);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        email = email.Trim();
        var user = new AppUser(mspAccountId, email) { Email = email };
        user.RequirePasswordChange();
        var result = await userManager.CreateAsync(user, password);
        if (result.Succeeded)
        {
            result = await userManager.AddToRoleAsync(user, role);
        }

        if (!result.Succeeded)
        {
            // The transaction rolls back on dispose; forget the entities it no longer contains.
            dbContext.ChangeTracker.Clear();
            return new UserOperationResult(UserOperationStatus.IdentityFailed, [.. result.Errors]);
        }

        dbContext.OrganizationMemberships.AddRange(ids.Select(id => new OrganizationMembership(mspAccountId, user.Id, id)));
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        LogCreated(logger, user.Id, role, ids.Count, tenant.UserId, mspAccountId);
        return UserOperationResult.Of(UserOperationStatus.Succeeded);
    }

    /// <summary>Replaces the organizations a client user is a member of.</summary>
    public async Task<UserOperationResult> SetOrganizationsAsync(
        Guid userId, IReadOnlyCollection<Guid> organizationIds, CancellationToken cancellationToken)
    {
        var user = await FindUserAsync(userId, cancellationToken);
        if (user is null)
        {
            return UserOperationResult.Of(UserOperationStatus.NotFound);
        }

        if (!await userManager.IsInRoleAsync(user, Roles.ClientUser))
        {
            return UserOperationResult.Of(UserOperationStatus.NotClientUser);
        }

        var ids = organizationIds.Distinct().ToList();
        if (!await AreVisibleOrganizationsAsync(ids, cancellationToken))
        {
            return UserOperationResult.Of(UserOperationStatus.InvalidOrganizations);
        }

        var memberships = await dbContext.OrganizationMemberships.Where(m => m.AppUserId == userId).ToListAsync(cancellationToken);
        dbContext.OrganizationMemberships.RemoveRange(memberships.Where(m => !ids.Contains(m.OrganizationId)));
        dbContext.OrganizationMemberships.AddRange(ids
            .Where(id => !memberships.Any(m => m.OrganizationId == id))
            .Select(id => new OrganizationMembership(user.MspAccountId, user.Id, id)));
        await dbContext.SaveChangesAsync(cancellationToken);

        LogOrganizationsSet(logger, user.Id, ids.Count, tenant.UserId, user.MspAccountId);
        return UserOperationResult.Of(UserOperationStatus.Succeeded);
    }

    /// <summary>
    /// Disables or re-enables a user. Disabling changes the security stamp, so that the user's open
    /// sessions are rejected at their next validation.
    /// </summary>
    public async Task<UserOperationResult> SetDisabledAsync(Guid userId, bool disabled, CancellationToken cancellationToken)
    {
        var user = await FindUserAsync(userId, cancellationToken);
        if (user is null)
        {
            return UserOperationResult.Of(UserOperationStatus.NotFound);
        }

        if (user.Id == tenant.UserId)
        {
            return UserOperationResult.Of(UserOperationStatus.CannotDisableSelf);
        }

        if (user.IsDisabled == disabled)
        {
            return UserOperationResult.Of(UserOperationStatus.Succeeded);
        }

        IdentityResult result;
        if (disabled)
        {
            user.Disable(timeProvider.GetUtcNow());
            result = await userManager.UpdateSecurityStampAsync(user);
        }
        else
        {
            user.Enable();
            result = await userManager.UpdateAsync(user);
        }

        if (!result.Succeeded)
        {
            return new UserOperationResult(UserOperationStatus.IdentityFailed, [.. result.Errors]);
        }

        LogDisabledChanged(logger, user.Id, disabled ? "disabled" : "enabled", tenant.UserId, user.MspAccountId);
        return UserOperationResult.Of(UserOperationStatus.Succeeded);
    }

    /// <summary>Gives a user a new initial password, which they must replace at their next sign-in. Also unlocks the user and closes their sessions.</summary>
    public async Task<UserOperationResult> ResetPasswordAsync(Guid userId, string newPassword, CancellationToken cancellationToken)
    {
        var user = await FindUserAsync(userId, cancellationToken);
        if (user is null)
        {
            return UserOperationResult.Of(UserOperationStatus.NotFound);
        }

        if (user.Id == tenant.UserId)
        {
            return UserOperationResult.Of(UserOperationStatus.CannotChangeSelf);
        }

        var validation = await ValidatePasswordAsync(user, newPassword);
        if (!validation.Succeeded)
        {
            return new UserOperationResult(UserOperationStatus.IdentityFailed, [.. validation.Errors]);
        }

        var result = user.PasswordHash is null
            ? await userManager.AddPasswordAsync(user, newPassword)
            : await ReplacePasswordAsync(user, newPassword);
        if (result.Succeeded)
        {
            user.RequirePasswordChange();
            result = await userManager.SetLockoutEndDateAsync(user, null);
        }

        if (result.Succeeded)
        {
            await userManager.ResetAccessFailedCountAsync(user);
            result = await userManager.UpdateSecurityStampAsync(user);
        }

        if (!result.Succeeded)
        {
            return new UserOperationResult(UserOperationStatus.IdentityFailed, [.. result.Errors]);
        }

        LogChanged(logger, user.Id, "password reset", tenant.UserId, user.MspAccountId);
        return UserOperationResult.Of(UserOperationStatus.Succeeded);
    }

    /// <summary>Lifts a lockout caused by too many failed sign-ins.</summary>
    public async Task<UserOperationResult> UnlockAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await FindUserAsync(userId, cancellationToken);
        if (user is null)
        {
            return UserOperationResult.Of(UserOperationStatus.NotFound);
        }

        var result = await userManager.SetLockoutEndDateAsync(user, null);
        if (!result.Succeeded)
        {
            return new UserOperationResult(UserOperationStatus.IdentityFailed, [.. result.Errors]);
        }

        await userManager.ResetAccessFailedCountAsync(user);
        LogChanged(logger, user.Id, "unlocked", tenant.UserId, user.MspAccountId);
        return UserOperationResult.Of(UserOperationStatus.Succeeded);
    }

    /// <summary>Closes the open sessions of a user (they are rejected at their next validation); the user can sign in again.</summary>
    public async Task<UserOperationResult> RevokeSessionsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await FindUserAsync(userId, cancellationToken);
        if (user is null)
        {
            return UserOperationResult.Of(UserOperationStatus.NotFound);
        }

        var result = await userManager.UpdateSecurityStampAsync(user);
        if (!result.Succeeded)
        {
            return new UserOperationResult(UserOperationStatus.IdentityFailed, [.. result.Errors]);
        }

        LogChanged(logger, user.Id, "sessions revoked", tenant.UserId, user.MspAccountId);
        return UserOperationResult.Of(UserOperationStatus.Succeeded);
    }

    /// <summary>Switches a user between operator and client. Administrators and the current user cannot be changed.</summary>
    public async Task<UserOperationResult> ChangeRoleAsync(Guid userId, string role, CancellationToken cancellationToken)
    {
        if (!AssignableRoles.Contains(role))
        {
            throw new ArgumentOutOfRangeException(nameof(role), role, "Role cannot be assigned by an administrator.");
        }

        var user = await FindUserAsync(userId, cancellationToken);
        if (user is null)
        {
            return UserOperationResult.Of(UserOperationStatus.NotFound);
        }

        if (user.Id == tenant.UserId)
        {
            return UserOperationResult.Of(UserOperationStatus.CannotChangeSelf);
        }

        var current = await userManager.GetRolesAsync(user);
        if (current.Contains(Roles.MspAdmin))
        {
            return UserOperationResult.Of(UserOperationStatus.CannotChangeAdministrator);
        }

        if (current.Contains(role))
        {
            return UserOperationResult.Of(UserOperationStatus.Succeeded);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var result = current.Count == 0 ? IdentityResult.Success : await userManager.RemoveFromRolesAsync(user, current);
        if (result.Succeeded)
        {
            result = await userManager.AddToRoleAsync(user, role);
        }

        if (result.Succeeded)
        {
            // Only client users are members of organizations.
            dbContext.OrganizationMemberships.RemoveRange(await dbContext.OrganizationMemberships.Where(m => m.AppUserId == userId).ToListAsync(cancellationToken));
            await dbContext.SaveChangesAsync(cancellationToken);
            result = await userManager.UpdateSecurityStampAsync(user);
        }

        if (!result.Succeeded)
        {
            dbContext.ChangeTracker.Clear();
            return new UserOperationResult(UserOperationStatus.IdentityFailed, [.. result.Errors]);
        }

        await transaction.CommitAsync(cancellationToken);
        LogChanged(logger, user.Id, $"role changed to {role}", tenant.UserId, user.MspAccountId);
        return UserOperationResult.Of(UserOperationStatus.Succeeded);
    }

    /// <summary>Deletes a user and their memberships. Administrators and the current user cannot be deleted.</summary>
    public async Task<UserOperationResult> DeleteAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await FindUserAsync(userId, cancellationToken);
        if (user is null)
        {
            return UserOperationResult.Of(UserOperationStatus.NotFound);
        }

        if (user.Id == tenant.UserId)
        {
            return UserOperationResult.Of(UserOperationStatus.CannotChangeSelf);
        }

        if (await userManager.IsInRoleAsync(user, Roles.MspAdmin))
        {
            return UserOperationResult.Of(UserOperationStatus.CannotChangeAdministrator);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        dbContext.OrganizationMemberships.RemoveRange(await dbContext.OrganizationMemberships.Where(m => m.AppUserId == userId).ToListAsync(cancellationToken));
        await dbContext.SaveChangesAsync(cancellationToken);
        var result = await userManager.DeleteAsync(user);
        if (!result.Succeeded)
        {
            dbContext.ChangeTracker.Clear();
            return new UserOperationResult(UserOperationStatus.IdentityFailed, [.. result.Errors]);
        }

        await transaction.CommitAsync(cancellationToken);
        LogChanged(logger, userId, "deleted", tenant.UserId, user.MspAccountId);
        return UserOperationResult.Of(UserOperationStatus.Succeeded);
    }

    /// <summary>The MSP account of the current tenant.</summary>
    public async Task<MspAccount?> GetAccountAsync(CancellationToken cancellationToken)
    {
        var mspAccountId = tenant.MspAccountId;
        return mspAccountId is null
            ? null
            : await dbContext.MspAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == mspAccountId, cancellationToken);
    }

    public async Task<UserOperationResult> RenameAccountAsync(string name, CancellationToken cancellationToken)
    {
        var mspAccountId = tenant.MspAccountId;
        var account = mspAccountId is null ? null : await dbContext.MspAccounts.SingleOrDefaultAsync(a => a.Id == mspAccountId, cancellationToken);
        if (account is null)
        {
            return UserOperationResult.Of(UserOperationStatus.NotFound);
        }

        account.Rename(name);
        await dbContext.SaveChangesAsync(cancellationToken);
        LogChanged(logger, account.Id, "MSP account renamed", tenant.UserId, account.Id);
        return UserOperationResult.Of(UserOperationStatus.Succeeded);
    }

    private async Task<IdentityResult> ValidatePasswordAsync(AppUser user, string password)
    {
        foreach (var validator in userManager.PasswordValidators)
        {
            var result = await validator.ValidateAsync(userManager, user, password);
            if (!result.Succeeded)
            {
                return result;
            }
        }

        return IdentityResult.Success;
    }

    private async Task<IdentityResult> ReplacePasswordAsync(AppUser user, string newPassword)
    {
        var result = await userManager.RemovePasswordAsync(user);
        return result.Succeeded ? await userManager.AddPasswordAsync(user, newPassword) : result;
    }

    private Task<AppUser?> FindUserAsync(Guid id, CancellationToken cancellationToken)
    {
        var mspAccountId = tenant.MspAccountId;
        return mspAccountId is null
            ? Task.FromResult<AppUser?>(null)
            : dbContext.Users.SingleOrDefaultAsync(u => u.Id == id && u.MspAccountId == mspAccountId, cancellationToken);
    }

    private async Task<bool> AreVisibleOrganizationsAsync(List<Guid> ids, CancellationToken cancellationToken) =>
        ids.Count == 0 || await dbContext.Organizations.CountAsync(o => ids.Contains(o.Id), cancellationToken) == ids.Count;

    private async Task<List<ManagedUser>> QueryAsync(Guid? id, CancellationToken cancellationToken)
    {
        var mspAccountId = tenant.MspAccountId;
        if (mspAccountId is null)
        {
            return [];
        }

        var users = await dbContext.Users.AsNoTracking()
            .Where(u => u.MspAccountId == mspAccountId && (id == null || u.Id == id))
            .OrderBy(u => u.Email).ThenBy(u => u.Id)
            .Select(u => new
            {
                u.Id,
                u.Email,
                u.DisabledAt,
                u.MustChangePassword,
                u.LastSignInAt,
                u.LockoutEnd,
                Role = dbContext.UserRoles
                    .Where(ur => ur.UserId == u.Id)
                    .Join(dbContext.Roles, ur => ur.RoleId, r => r.Id, (_, r) => r.Name)
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        var now = timeProvider.GetUtcNow();
        var userIds = users.Select(u => u.Id).ToList();
        var memberships = await dbContext.OrganizationMemberships.AsNoTracking()
            .Where(m => userIds.Contains(m.AppUserId))
            .Join(dbContext.Organizations.AsNoTracking(), m => m.OrganizationId, o => o.Id, (m, o) => new { m.AppUserId, Organization = o })
            .OrderBy(m => m.Organization.Name).ThenBy(m => m.Organization.Id)
            .ToListAsync(cancellationToken);

        return
        [
            .. users.Select(u => new ManagedUser(
                u.Id,
                u.Email ?? "",
                u.Role,
                u.DisabledAt is not null,
                u.MustChangePassword,
                [.. memberships.Where(m => m.AppUserId == u.Id).Select(m => m.Organization)],
                u.LastSignInAt,
                u.LockoutEnd > now ? u.LockoutEnd : null)),
        ];
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "User {UserId} created with role {Role} and {OrganizationCount} organizations by {ActorId} in MSP account {MspAccountId}.")]
    private static partial void LogCreated(
        ILogger logger, Guid userId, string role, int organizationCount, Guid? actorId, Guid mspAccountId);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Organizations of user {UserId} set to {OrganizationCount} organizations by {ActorId} in MSP account {MspAccountId}.")]
    private static partial void LogOrganizationsSet(ILogger logger, Guid userId, int organizationCount, Guid? actorId, Guid mspAccountId);

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} {Change} by {ActorId} in MSP account {MspAccountId}.")]
    private static partial void LogDisabledChanged(ILogger logger, Guid userId, string change, Guid? actorId, Guid mspAccountId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "User {UserId}: {Change} by {ActorId} in MSP account {MspAccountId}.")]
    private static partial void LogChanged(ILogger logger, Guid userId, string change, Guid? actorId, Guid mspAccountId);
}

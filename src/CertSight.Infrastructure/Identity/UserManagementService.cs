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
    IdentityFailed,
}

public sealed record UserOperationResult(UserOperationStatus Status, IReadOnlyList<IdentityError> Errors)
{
    public bool Succeeded => Status == UserOperationStatus.Succeeded;

    internal static UserOperationResult Of(UserOperationStatus status) => new(status, []);
}

public sealed record ManagedUser(
    Guid Id, string Email, string? Role, bool IsDisabled, bool MustChangePassword, IReadOnlyList<Organization> Organizations);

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
                Role = dbContext.UserRoles
                    .Where(ur => ur.UserId == u.Id)
                    .Join(dbContext.Roles, ur => ur.RoleId, r => r.Id, (_, r) => r.Name)
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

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
                [.. memberships.Where(m => m.AppUserId == u.Id).Select(m => m.Organization)])),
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
}

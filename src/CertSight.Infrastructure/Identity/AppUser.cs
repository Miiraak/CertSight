using CertSight.Core.Tenancy;
using Microsoft.AspNetCore.Identity;

namespace CertSight.Infrastructure.Identity;

public sealed class AppUser : IdentityUser<Guid>, ITenantOwned
{
    public AppUser(Guid mspAccountId, string userName)
        : base(userName)
    {
        if (mspAccountId == Guid.Empty)
        {
            throw new ArgumentException("Identifier must not be empty.", nameof(mspAccountId));
        }

        Id = Guid.CreateVersion7();
        MspAccountId = mspAccountId;
    }

    public Guid MspAccountId { get; private set; }

    /// <summary>When set, the user can no longer sign in and existing sessions are rejected.</summary>
    public DateTimeOffset? DisabledAt { get; private set; }

    public bool IsDisabled => DisabledAt is not null;

    /// <summary>The password was chosen by an administrator: the user must replace it before using the application.</summary>
    public bool MustChangePassword { get; private set; }

    /// <summary>Last successful password sign-in.</summary>
    public DateTimeOffset? LastSignInAt { get; private set; }

    public void SignedIn(DateTimeOffset at) => LastSignInAt = at;

    public void Disable(DateTimeOffset at) => DisabledAt ??= at;

    public void Enable() => DisabledAt = null;

    public void RequirePasswordChange() => MustChangePassword = true;

    public void PasswordChanged() => MustChangePassword = false;
}

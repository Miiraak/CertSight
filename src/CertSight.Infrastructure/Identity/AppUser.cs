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
}

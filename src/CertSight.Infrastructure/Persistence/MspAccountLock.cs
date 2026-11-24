using Microsoft.EntityFrameworkCore;

namespace CertSight.Infrastructure.Persistence;

internal static class MspAccountLock
{
    public static Task<int> AcquireAsync(CertSightDbContext context, Guid accountId, CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"MspAccounts\" WHERE \"Id\" = {accountId} FOR UPDATE", cancellationToken);
}

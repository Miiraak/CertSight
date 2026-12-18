using Microsoft.EntityFrameworkCore;

namespace CertSight.Infrastructure.Monitoring;

public sealed record QueryPage<T>(
    IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount, int TotalPages)
{
    internal static async Task<QueryPage<T>> LoadAsync(
        IQueryable<T> query, int page, int pageSize, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        var totalCount = await query.CountAsync(cancellationToken);
        var totalPages = totalCount == 0 ? 0 : (totalCount - 1) / pageSize + 1;
        var currentPage = Math.Clamp(page, 1, Math.Max(1, totalPages));
        var items = totalCount == 0
            ? []
            : await query.Skip((currentPage - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return new(items, currentPage, pageSize, totalCount, totalPages);
    }
}

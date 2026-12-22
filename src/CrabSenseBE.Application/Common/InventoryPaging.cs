using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Common;

internal static class InventoryPaging
{
    // Callers filter by the authorized areas and order by a unique tie-breaker first.
    public static async Task<PagedResult<T>> ReadPageAsync<T>(
        this IOrderedQueryable<T> query, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 500);
        var total = await query.CountAsync(ct);
        var offset = (long)(page - 1) * pageSize;
        return new PagedResult<T>
        {
            Page = page,
            PageSize = pageSize,
            TotalCount = total,
            Items = offset >= total ? [] : await query.Skip((int)offset).Take(pageSize).ToListAsync(ct)
        };
    }

    public static PagedResult<TResult> MapItems<T, TResult>(this PagedResult<T> page, Func<T, TResult> map)
        => new()
        {
            Page = page.Page,
            PageSize = page.PageSize,
            TotalCount = page.TotalCount,
            Items = page.Items.Select(map).ToArray()
        };
}

using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Common;

internal static class FarmOperationQueries
{
    private const int BatchSize = 128;

    public static IQueryable<FarmOperation> Filter(this IRepository<FarmOperation> repository,
        string? type = null, DateTime? startDate = null, DateTime? endDate = null)
    {
        var query = repository.Query().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(type))
        {
            var key = type.ToLowerInvariant();
            query = query.Where(o => o.Type.ToLower() == key);
        }
        if (startDate is DateTime start)
        {
            var from = Utc(start);
            query = query.Where(o => o.Timestamp >= from);
        }
        if (endDate is DateTime end)
        {
            var to = Utc(end);
            query = query.Where(o => o.Timestamp <= to);
        }
        return query;
    }

    private static DateTime Utc(DateTime date) => date.Kind == DateTimeKind.Local
        ? date.ToUniversalTime() : DateTime.SpecifyKind(date, DateTimeKind.Utc);

    // The identifiers are stored as text arrays. This narrows candidates in SQL.
    // A matching substring is never evidence that all referenced IDs are authorized.
    public static IQueryable<FarmOperation> ForBoxes(this IQueryable<FarmOperation> query,
        IEnumerable<Guid> ids, bool includeCrabs = false)
    {
        var keys = ids.Select(id => id.ToString("N")).ToArray();
        if (keys.Length == 1)
        {
            var key = keys[0];
            return query.Where(o => (includeCrabs && o.CrabIdsJson != "[]" && o.CrabIdsJson != "")
                || o.BoxIdsJson.ToLower().Replace("-", "").Contains(key));
        }
        return query.Where(o => (includeCrabs && o.CrabIdsJson != "[]" && o.CrabIdsJson != "")
            || keys.Any(k => o.BoxIdsJson.ToLower().Replace("-", "").Contains(k)));
    }

    public static IQueryable<FarmOperation> ForOccupants(this IQueryable<FarmOperation> query,
        Guid boxId, string[] crabKeys)
    {
        var boxKey = boxId.ToString();
        return query.Where(o => o.BoxIdsJson.ToLower().Contains(boxKey)
            || crabKeys.Any(k => o.CrabIdsJson.ToLower().Contains(k)));
    }

    public static IQueryable<FarmOperation> ForCrab(this IQueryable<FarmOperation> query,
        Guid crabId, IReadOnlyList<CrabBoxAllocation> allocations)
    {
        var crabKey = crabId.ToString();
        var boxKeys = allocations.Select(a => a.BoxId.ToString()).Distinct().ToArray();
        return query.Where(o => o.CrabIdsJson.ToLower().Contains(crabKey)
            || boxKeys.Any(k => o.BoxIdsJson.ToLower().Contains(k)));
    }

    private static IOrderedQueryable<FarmOperation> NewestFirst(this IQueryable<FarmOperation> query) =>
        query.OrderByDescending(o => o.Timestamp).ThenByDescending(o => o.Id);

    private static IQueryable<FarmOperation> OlderThan(this IQueryable<FarmOperation> query,
        DateTime time, Guid id) =>
        query.Where(o => o.Timestamp < time || (o.Timestamp == time && o.Id.CompareTo(id) < 0));

    // Apply offset only after exact checks for legacy JSON and allocation history.
    // A keyset cursor avoids rescanning earlier pages as we skip rejected candidates.
    public static async Task<List<FarmOperation>> ReadPageAsync(this IQueryable<FarmOperation> query,
        int page, int? limit, CancellationToken ct,
        Func<List<FarmOperation>, Task<List<FarmOperation>>>? check = null)
    {
        long skip = (long)(Math.Max(1, page) - 1) * (limit ?? 0);
        if (check is null)
        {
            if (skip > int.MaxValue) return [];
            var ordered = query.NewestFirst().Skip((int)skip);
            if (limit is int size) ordered = ordered.Take(size);
            return await ordered.ReadListAsync(ct);
        }

        var result = new List<FarmOperation>();
        var candidates = query;
        while (true)
        {
            var batch = await candidates.NewestFirst().Take(BatchSize).ReadListAsync(ct);
            if (batch.Count == 0) break;
            foreach (var item in await check(batch))
            {
                if (skip > 0) { skip--; continue; }
                result.Add(item);
                if (result.Count == limit) return result;
            }
            if (batch.Count < BatchSize) break;
            candidates = query.OlderThan(batch[^1].Timestamp, batch[^1].Id);
        }
        return result;
    }

    public static async Task<Dictionary<Guid, DateTime>> LatestByBoxAsync(
        this IRepository<FarmOperation> repository, IEnumerable<Guid> ids, CancellationToken ct)
    {
        var pending = ids.ToHashSet();
        var last = new Dictionary<Guid, DateTime>();
        var query = repository.Filter();
        var candidates = query;
        while (pending.Count > 0)
        {
            var batch = await candidates.ForBoxes(pending).NewestFirst()
                .Select(o => new { o.Id, o.BoxIdsJson, o.Timestamp })
                .Take(BatchSize).ReadListAsync(ct);
            foreach (var item in batch)
            foreach (var raw in JsonStringList.Parse(item.BoxIdsJson))
                if (Guid.TryParse(raw, out var id) && pending.Remove(id))
                    last.Add(id, item.Timestamp);
            if (batch.Count < BatchSize) break;
            candidates = query.OlderThan(batch[^1].Timestamp, batch[^1].Id);
        }
        return last;
    }
}

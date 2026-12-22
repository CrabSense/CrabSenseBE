using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;

namespace CrabSenseBE.Application.Common;

internal static class HistoryQueries
{
    // Repository queries use EF in production and LINQ to Objects in lightweight tests.
    public static Task<List<T>> ReadListAsync<T>(this IQueryable<T> query, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return query.Provider is IAsyncQueryProvider ? query.ToListAsync(ct) : Task.FromResult(query.ToList());
    }

    public static async Task<Dictionary<Guid, WaterMeasurement>> LatestBySensorAsync(
        this IRepository<WaterMeasurement> measurements, IEnumerable<Guid> sensorIds, CancellationToken ct)
    {
        var ids = sensorIds.Distinct().ToArray();
        if (ids.Length == 0) return [];
        // Pick the actual last sample before checking quality or freshness. A rejected
        // sample must never cause an earlier good value to actuate a relay.
        var query = measurements.Query().AsNoTracking().Where(m => ids.Contains(m.SensorId));
        var latest = ids.Length == 1
            ? query.OrderByDescending(m => m.MeasuredAt).ThenByDescending(m => m.Id).Take(1)
            : query.GroupBy(m => m.SensorId)
                .Select(g => g.OrderByDescending(m => m.MeasuredAt).ThenByDescending(m => m.Id).First());
        return (await latest.ReadListAsync(ct)).ToDictionary(m => m.SensorId);
    }
}

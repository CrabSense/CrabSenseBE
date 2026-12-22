using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace CrabSenseBE.UnitTests.Infrastructure;

public class HistoryQueryTests
{
    [Fact]
    public void OperationFilters_TranslateToPostgresWithoutFetchingHistory()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=metadata_only").Options);
        var repo = new GenericRepository<FarmOperation>(db);
        var box = Guid.NewGuid();
        var crab = Guid.NewGuid();
        var query = repo.Filter("feeding", DateTime.UtcNow.AddDays(-3), DateTime.UtcNow);
        var ts = DateTime.UtcNow;
        foreach (var filtered in new[]
        {
            query.ForBoxes([box], includeCrabs: true),
            query.ForOccupants(box, [crab.ToString()]),
            query.ForOccupants(box, []),
            query.ForCrab(crab, [new CrabBoxAllocation { BoxId = box }])
        })
        {
            var sql = filtered.Where(o => o.Timestamp < ts || (o.Timestamp == ts && o.Id.CompareTo(box) < 0))
                .OrderByDescending(o => o.Timestamp).ThenByDescending(o => o.Id)
                .Skip(10).Take(5).ToQueryString();
            Assert.Contains("WHERE", sql);
            Assert.Contains("ORDER BY", sql);
            Assert.Contains("LIMIT", sql);
            Assert.Contains("OFFSET", sql);
        }
    }

    [Fact]
    public async Task PageOffset_CountsOnlyAcceptedRows_EvenAcrossBatchesAndTimestampTies()
    {
        var now = DateTime.UtcNow;
        var records = Enumerable.Range(0, 315).Select(i => new FarmOperation
        {
            Timestamp = now, Id = Guid.NewGuid(), Quantity = i
        }).OrderByDescending(o => o.Id).ToList();
        var page = await records.AsQueryable().ReadPageAsync(2, 6, default,
            batch => Task.FromResult(batch.Where(o => o.Quantity % 25 == 0).ToList()));
        Assert.Equal(records.Where(o => o.Quantity % 25 == 0).Skip(6).Take(6), page);
    }

    [Fact]
    public async Task LatestOperation_UsesEachBoxInListAndIgnoresMalformedRecords()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var repo = new Mock<IRepository<FarmOperation>>(MockBehavior.Strict);
        repo.Setup(r => r.Query()).Returns(new[]
        {
            new FarmOperation { BoxIdsJson = $"[\"{first}\",\"{second:N}\"]", Timestamp = now.AddDays(-1) },
            new FarmOperation { BoxIdsJson = $"[\"{first.ToString().ToUpperInvariant()}\"]", Timestamp = now },
            new FarmOperation { BoxIdsJson = $"[{second}]", Timestamp = now }
        }.AsQueryable());
        var result = await repo.Object.LatestByBoxAsync([first, second, Guid.NewGuid()], default);
        Assert.Equal(2, result.Count);
        Assert.Equal(now, result[first]);
        Assert.Equal(now.AddDays(-1), result[second]);
    }

    [Fact]
    public async Task LatestSample_RestrictsSensorsAndResolvesTiesById()
    {
        var now = DateTime.UtcNow;
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var rows = new[]
        {
            new WaterMeasurement { SensorId = first, Id = Guid.Empty, MeasuredAt = now },
            new WaterMeasurement { SensorId = first, Id = Guid.NewGuid(), MeasuredAt = now },
            new WaterMeasurement { SensorId = first, MeasuredAt = now.AddSeconds(-1) },
            new WaterMeasurement { SensorId = second, MeasuredAt = now.AddMinutes(-2) },
            new WaterMeasurement { SensorId = Guid.NewGuid(), MeasuredAt = now.AddMinutes(1) }
        };
        var repo = new Mock<IRepository<WaterMeasurement>>(MockBehavior.Strict);
        repo.Setup(r => r.Query()).Returns(rows.AsQueryable());
        var result = await repo.Object.LatestBySensorAsync([first, second], default);
        Assert.Equal(2, result.Count);
        Assert.Same(rows[1], result[first]);
        Assert.Same(rows[3], result[second]);
        Assert.Same(rows[1], (await repo.Object.LatestBySensorAsync([first], default))[first]);
    }
}

using System.Text.Json;
using CrabSenseBE.Api.Controllers;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.UnitTests.Api;

public sealed class SyncPullWindowTests
{
    private static AppDbContext CreateDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static JsonElement Data(IActionResult result) =>
        JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(result).Value,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)).GetProperty("data");

    [Theory]
    [InlineData(201)]
    [InlineData(500)]
    [InlineData(1001)]
    public async Task PullUsesStableWindowAndDoesNotSkipTiedTimestamps(int count)
    {
        await using var db = CreateDb();
        var area = Guid.NewGuid();
        var row = new FarmingRow { FarmingAreaId = area };
        db.Add(row);
        var stamp = DateTime.UtcNow.AddHours(-1);
        for (var i = 0; i < count; i++)
            db.Add(new Box { Code = $"B{i}", CreatedAt = stamp, FarmingRowId = row.Id, IsOccupied = i % 2 == 0 });
        db.Add(new Box { Code = "other", FarmingRow = new FarmingRow { FarmingAreaId = Guid.NewGuid() } });
        await db.SaveChangesAsync();

        var api = new SyncQueueStubController(db, null!, null!, null!);
        var ids = new HashSet<Guid>();
        string? cursor = null;
        DateTimeOffset? until = null;
        do
        {
            var page = Data(await api.PullEntities(since: stamp, cursor: cursor, farmingAreaId: area, until: until));
            var boundary = page.GetProperty("syncUntil").GetDateTimeOffset();
            if (until is null)
            {
                until = boundary;
                db.Add(new Box { Code = "later", FarmingRowId = row.Id });
                await db.SaveChangesAsync();
            }
            Assert.Equal(until.Value, boundary);
            var boxes = page.GetProperty("changes").GetProperty("box");
            Assert.InRange(boxes.GetArrayLength(), 1, 200);
            foreach (var box in boxes.EnumerateArray())
            {
                Assert.True(ids.Add(box.GetProperty("id").GetGuid()));
                Assert.Equal(area, box.GetProperty("farmingAreaId").GetGuid());
                Assert.Equal(1, box.GetProperty("capacity").GetInt32());
                Assert.Equal(box.GetProperty("isOccupied").GetBoolean() ? 1 : 0,
                    box.GetProperty("currentCrabCount").GetInt32());
            }
            cursor = page.GetProperty("hasMore").GetBoolean()
                ? page.GetProperty("nextCursor").GetString() : null;
        } while (cursor != null);
        Assert.Equal(count, ids.Count);
        var delta = Data(await api.PullEntities(since: until, farmingAreaId: area));
        Assert.Contains(delta.GetProperty("changes").GetProperty("box").EnumerateArray(),
            b => b.GetProperty("code").GetString() == "later");
    }

    [Fact]
    public async Task CursorCrossesFromBoxToCrabAtSameInstant()
    {
        await using var db = CreateDb();
        var area = Guid.NewGuid();
        var stamp = DateTime.UtcNow.AddMinutes(-5);
        var box = new Box { CreatedAt = stamp, IsOccupied = true,
            FarmingRow = new FarmingRow { FarmingAreaId = area } };
        var crab = new Crab { BoxId = box.Id, CreatedAt = stamp, StockedAt = stamp };
        db.Add(box);
        db.Add(crab);
        await db.SaveChangesAsync();
        var api = new SyncQueueStubController(db, null!, null!, null!);
        var first = Data(await api.PullEntities(farmingAreaId: area, limit: 1));
        Assert.True(first.GetProperty("hasMore").GetBoolean());
        Assert.Equal(box.Id, first.GetProperty("changes").GetProperty("box")[0].GetProperty("id").GetGuid());
        var second = Data(await api.PullEntities(farmingAreaId: area, limit: 1,
            cursor: first.GetProperty("nextCursor").GetString(),
            until: first.GetProperty("syncUntil").GetDateTimeOffset()));
        Assert.False(second.GetProperty("hasMore").GetBoolean());
        var result = second.GetProperty("changes").GetProperty("crab")[0];
        Assert.Equal(crab.Id, result.GetProperty("id").GetGuid());
        Assert.Equal(area, result.GetProperty("farmingAreaId").GetGuid());
    }

    [Fact]
    public async Task RejectsInvalidCursorAndInvalidBoundaries()
    {
        await using var db = CreateDb();
        var api = new SyncQueueStubController(db, null!, null!, null!);
        await Assert.ThrowsAsync<AppException>(() => api.PullEntities(cursor: "bad"));
        await Assert.ThrowsAsync<AppException>(() => api.PullEntities(until: DateTimeOffset.UtcNow.AddDays(1)));
        await Assert.ThrowsAsync<AppException>(() => api.PullEntities(
            since: DateTimeOffset.UtcNow, until: DateTimeOffset.UtcNow.AddDays(-1)));
    }
}

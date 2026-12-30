using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CrabSenseBE.UnitTests.Application;

public sealed class DashboardActivitiesTests
{
    private static readonly DateTime Now = new(2026, 1, 2, 17, 5, 0, DateTimeKind.Utc);
    private static AppDbContext Create() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static (FarmingArea Area, Box Box) AddLocation(AppDbContext db, string code)
    {
        var area = new FarmingArea { Code = code };
        var row = new FarmingRow { FarmingAreaId = area.Id };
        var box = new Box { Code = code, FarmingRowId = row.Id };
        db.AddRange(area, row, box);
        return (area, box);
    }

    [Fact]
    public async Task Feed_uses_confirmation_and_completion_times_and_only_first_stocking()
    {
        await using var db = Create();
        var (area, box) = AddLocation(db, "A");
        var (other, moved) = AddLocation(db, "B");
        var crab = new Crab { BoxId = moved.Id, Code = "C" };
        db.AddRange(crab,
            new CrabBoxAllocation { CrabId = crab.Id, BoxId = box.Id, StartTime = Now.AddDays(-3), EndTime = Now.AddDays(-2) },
            new CrabBoxAllocation { CrabId = crab.Id, BoxId = moved.Id, StartTime = Now.AddDays(-2) },
            new MoltingRecord { CrabId = crab.Id, BoxId = box.Id, MoltTime = Now.AddHours(-2) },
            new MoltingRecord { CrabId = crab.Id, BoxId = box.Id, MoltTime = Now, IsVoided = true },
            new MoltingRecord { CrabId = crab.Id, BoxId = box.Id, MoltTime = Now.AddHours(1) },
            new MoltingRecord { CrabId = crab.Id, BoxId = moved.Id, MoltTime = Now },
            new CrabMortalityRecord { CrabId = crab.Id, BoxId = box.Id,
                MortalityDate = Now.AddHours(-4), ConfirmedAt = Now.AddHours(-1) },
            new CrabMortalityRecord { CrabId = crab.Id, BoxId = box.Id, MortalityDate = Now, ConfirmationStatus = "Pending" },
            new HarvestVoucher { FarmingAreaId = area.Id, HarvestDate = Now.AddDays(-1), ExecutionCompletedAt = Now,
                Status = HarvestStatus.Completed, VoucherCode = "V", TotalQuantity = 3, TotalWeightKg = 0.421m },
            new HarvestVoucher { FarmingAreaId = area.Id, HarvestDate = Now, Status = HarvestStatus.Approved },
            new HarvestVoucher { FarmingAreaId = other.Id, HarvestDate = Now, Status = HarvestStatus.Completed });
        await db.SaveChangesAsync();
        var feed = new DashboardActivities(new UnitOfWork(db), [area.Id], Now);
        var page = await feed.ReadAsync(null, "all", 5, null, default);
        Assert.Equal(new[] { "harvest", "mortality", "molting", "stocking" }, page.Items.Select(x => x.Category));
        Assert.Equal((Now, 3, .421m), (page.Items[0].OccurredAt, page.Items[0].CrabCount, page.Items[0].WeightKg));
        Assert.Equal(Now.AddHours(-1), page.Items[1].OccurredAt);
        var death = await feed.DetailAsync(area.Id, "mortality", page.Items[1].Id, default);
        Assert.Equal(Now.AddHours(-4), death.MortalityDate);
        Assert.Equal(Now.AddHours(-1), death.ConfirmedAt);
        foreach (var item in page.Items.Skip(1))
        {
            var details = await feed.DetailAsync(null, item.Category, item.Id, default);
            Assert.Equal(box.Id, details.Activity.BoxId);
            Assert.Equal("boxes", details.NavigationTarget);
            Assert.Equal(crab.Id, details.Activity.CrabId);
        }
        Assert.All(page.Items, i => Assert.Equal("A", Assert.Single(i.AreaCodes)));
        Assert.Null(page.NextCursor);
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(
            () => feed.ReadAsync(other.Id, "all", 5, null, default))).StatusCode);
        var both = new DashboardActivities(new UnitOfWork(db), [area.Id, other.Id], Now);
        Assert.Empty((await both.ReadAsync(other.Id, "stocking", 5, null, default)).Items);
    }

    [Fact]
    public async Task Care_checks_all_references_and_uses_allocation_at_operation_even_after_transfer()
    {
        await using var db = Create();
        var (a, box) = AddLocation(db, "A");
        var (_, outside) = AddLocation(db, "B");
        var crab = new Crab { BoxId = outside.Id, Code = "Crab-01" };
        var boxes = JsonSerializer.Serialize(new[] { box.Id });
        var crabs = JsonSerializer.Serialize(new[] { crab.Id });
        var mixed = new FarmOperation { Timestamp = Now, BoxIdsJson = boxes, CrabIdsJson = crabs };
        db.AddRange(crab, mixed,
            new CrabBoxAllocation { CrabId = crab.Id, BoxId = box.Id, StartTime = Now.AddDays(-2), EndTime = Now },
            new CrabBoxAllocation { CrabId = crab.Id, BoxId = outside.Id, StartTime = Now },
            new FarmOperation { Timestamp = Now.AddMinutes(-1), CrabIdsJson = crabs, Type = "feeding", Quantity = 8, Unit = "g" },
            new FarmOperation { Timestamp = Now, BoxIdsJson = boxes, CrabIdsJson = "bad" },
            new FarmOperation { Timestamp = Now, BoxIdsJson = JsonSerializer.Serialize(new[] { box.Id, outside.Id }) });
        await db.SaveChangesAsync();
        var feed = new DashboardActivities(new UnitOfWork(db), [a.Id], Now);
        var item = Assert.Single((await feed.ReadAsync(null, "care", 1, null, default)).Items);
        Assert.Equal("feeding", item.CareType);
        Assert.Equal("A", Assert.Single(item.BoxCodes));
        Assert.Equal("Crab-01", Assert.Single(item.CrabCodes));
        var detail = await feed.DetailAsync(a.Id, "care", item.Id, default);
        Assert.Equal(8m, detail.Quantity);
        Assert.Equal("g", detail.Unit);
        Assert.Null(detail.ActorName);
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() =>
            feed.DetailAsync(a.Id, "care", mixed.Id, default))).StatusCode);
    }

    [Fact]
    public async Task Search_and_Vietnam_days_are_applied_before_limit_and_cursor()
    {
        await using var db = Create();
        var (a, box) = AddLocation(db, "BOX-AB");
        var midnight = Now.AddMinutes(-5);
        var boxes = JsonSerializer.Serialize(new[] { box.Id });
        foreach (var time in new[] { midnight, midnight.AddTicks(-1), midnight.AddDays(-6),
                     midnight.AddDays(-7), midnight.AddDays(-29), midnight.AddDays(-30) })
            db.Add(new FarmOperation { Timestamp = time, BoxIdsJson = boxes });
        db.Add(new HarvestVoucher { FarmingAreaId = a.Id, HarvestDate = Now, Status = HarvestStatus.Completed });
        await db.SaveChangesAsync();
        var feed = new DashboardActivities(new UnitOfWork(db), [a.Id], Now);
        var today = await feed.ReadAsync(a.Id, "all", 1, null, default, "today", "  box-ab ");
        Assert.Equal(midnight, Assert.Single(today.Items).OccurredAt);
        Assert.Equal("box-ab", today.Search);
        Assert.Null(today.NextCursor);
        var week = await feed.ReadAsync(a.Id, "all", 2, null, default, "7d", "box");
        Assert.NotNull(week.NextCursor);
        var next = await feed.ReadAsync(a.Id, "all", 2, week.NextCursor, default, "7d", "box");
        Assert.Equal(midnight.AddDays(-6), Assert.Single(next.Items).OccurredAt);
        Assert.Null(next.NextCursor);
        Assert.Equal(5, (await feed.ReadAsync(a.Id, "care", 10, null, default, "30d")).Items.Count);
    }

    [Fact]
    public async Task Device_detail_links_only_open_disconnects_of_the_same_device_and_area()
    {
        await using var db = Create();
        var (a, _) = AddLocation(db, "A");
        var (b, _) = AddLocation(db, "B");
        var device = new Device { FarmingAreaId = a.Id, DeviceCode = "waterbench-master-001" };
        var change = new DeviceConnectionEvent { FarmingAreaId = a.Id, SourceId = device.Id, SourceType = "controller",
            PreviousStatus = "Online", NewStatus = "Offline", OccurredAt = Now, ReasonCode = "heartbeat_timeout" };
        Alert Loss(Guid area, Guid id, AlertStatus status = AlertStatus.Active) => new()
            { FarmingAreaId = area, SourceType = "Device", SourceId = id.ToString(), IncidentType = "device_disconnect", Status = status };
        var related = Loss(a.Id, device.Id);
        db.AddRange(device, change, related, Loss(b.Id, device.Id), Loss(a.Id, Guid.NewGuid()),
            Loss(a.Id, device.Id, AlertStatus.Resolved));
        await db.SaveChangesAsync();
        var feed = new DashboardActivities(new UnitOfWork(db), [a.Id, b.Id], Now);
        Assert.Equal(change.Id, Assert.Single((await feed.ReadAsync(a.Id, "devices", 1, null, default,
            search: "WaterBench Master")).Items).Id);
        var result = await feed.DetailAsync(null, "devices", change.Id, default);
        Assert.Equal(related.Id, Assert.Single(result.RelatedAlertIds));
        Assert.Equal("Online", result.Activity.PreviousStatus);
        Assert.Equal("heartbeat_timeout", result.Activity.ReasonCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() =>
            feed.DetailAsync(b.Id, "devices", change.Id, default))).StatusCode);
    }

    [Fact]
    public async Task Voucher_detail_and_search_exclude_failed_and_cross_area_lines()
    {
        await using var db = Create();
        var (a, box) = AddLocation(db, "A");
        var (b, other) = AddLocation(db, "B");
        var voucher = new HarvestVoucher { FarmingAreaId = a.Id, HarvestDate = Now, Status = HarvestStatus.Completed,
            TotalQuantity = 2, VoucherCode = "HV-01" };
        db.AddRange(voucher,
            new HarvestLine { HarvestVoucherId = voucher.Id, BoxId = box.Id, CrabCode = "Good", WeightGram = 120 },
            new HarvestLine { HarvestVoucherId = voucher.Id, BoxId = box.Id, CrabCode = "Bad", Result = "failed" },
            new HarvestLine { HarvestVoucherId = voucher.Id, BoxId = other.Id, CrabCode = "Outside" });
        await db.SaveChangesAsync();
        var feed = new DashboardActivities(new UnitOfWork(db), [a.Id, b.Id], Now);
        var detail = await feed.DetailAsync(null, "harvest", voucher.Id, default);
        Assert.Equal("partial", detail.DataStatus);
        Assert.Equal("Good", Assert.Single(detail.HarvestItems).CrabCode);
        foreach (var search in new[] { "Bad", "Outside" })
            Assert.Empty((await feed.ReadAsync(null, "harvest", 1, null, default, search: search)).Items);
        Assert.Single((await feed.ReadAsync(null, "harvest", 1, null, default, search: "good")).Items);
        voucher.Status = HarvestStatus.Approved;
        await db.SaveChangesAsync();
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() =>
            feed.DetailAsync(null, "harvest", voucher.Id, default))).StatusCode);
    }

    [Fact]
    public async Task Cursor_handles_same_timestamp_and_shared_ids_without_duplicates_or_skips()
    {
        await using var db = Create();
        var (a, box) = AddLocation(db, "A");
        var (b, _) = AddLocation(db, "B");
        var device = new Device { FarmingAreaId = a.Id, DeviceCode = "D" };
        var id = Guid.NewGuid();
        db.AddRange(device, new DeviceConnectionEvent { Id = id, FarmingAreaId = a.Id, SourceId = device.Id,
                SourceType = "controller", OccurredAt = Now, PreviousStatus = "Online", NewStatus = "Offline" },
            new DeviceConnectionEvent { FarmingAreaId = b.Id, SourceId = device.Id, SourceType = "controller",
                OccurredAt = Now, PreviousStatus = "Online", NewStatus = "Offline" },
            new DeviceConnectionEvent { FarmingAreaId = a.Id, SourceId = device.Id, SourceType = "controller",
                OccurredAt = Now, NewStatus = "Offline" });
        for (var i = 0; i < 7; i++)
            db.Add(new FarmOperation { Id = i == 0 ? id : Guid.NewGuid(), Timestamp = Now,
                BoxIdsJson = JsonSerializer.Serialize(new[] { box.Id }) });
        await db.SaveChangesAsync();
        var feed = new DashboardActivities(new UnitOfWork(db), [a.Id], Now);
        var first = await feed.ReadAsync(null, "all", 5, null, default);
        Assert.NotNull(first.NextCursor);
        var next = await feed.ReadAsync(null, "all", 5, first.NextCursor, default);
        Assert.Null(next.NextCursor);
        Assert.Equal(8, first.Items.Concat(next.Items).Select(x => (x.Category, x.Id)).Distinct().Count());
        Assert.Equal("D", Assert.Single(next.Items, x => x.Category == "devices").DeviceCode);
        Assert.Single((await feed.ReadAsync(null, "devices", 1, null, default)).Items);
    }
}

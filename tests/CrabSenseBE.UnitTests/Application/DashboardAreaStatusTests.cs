using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.DTOs.Dashboard;
using Moq;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CrabSenseBE.UnitTests.Application;

public sealed class DashboardAreaStatusTests
{
    private static readonly DateTime Now = new(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);
    private static AppDbContext Create() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Fact]
    public async Task Aggregates_every_page_and_keeps_empty_rows_and_non_stockable_boxes()
    {
        await using var db = Create();
        var farm = new FarmingArea { Code = "Z" };
        var suspended = new FarmingArea { Code = "A", Status = FarmStatus.Suspended };
        var outside = new FarmingArea { Code = "B" };
        var row = new FarmingRow { FarmingAreaId = farm.Id, Code = "R1" };
        var empty = new FarmingRow { FarmingAreaId = farm.Id, Code = "R2" };
        var other = new FarmingRow { FarmingAreaId = suspended.Id };
        var occupied = new Box { FarmingRowId = row.Id, Status = "empty" };
        db.AddRange(farm, suspended, outside, row, empty, other, occupied,
            new Box { FarmingRowId = row.Id, Status = "empty" },
            new Box { FarmingRowId = row.Id, Status = "maintenance" },
            new Box { FarmingRowId = row.Id, Status = "empty", StockingHoldExpiresAt = Now.AddHours(1) },
            new Box { FarmingRowId = other.Id, Status = "empty" },
            new Crab { BoxId = occupied.Id, StockedAt = Now.AddDays(-2), MoltedAt = Now.AddDays(-1) },
            new Crab { BoxId = occupied.Id, StockedAt = Now.AddDays(-3), Status = CrabStatus.Dead },
            new Alert { FarmingAreaId = farm.Id, Severity = AlertSeverity.Critical, Status = AlertStatus.InProgress },
            new Alert { FarmingAreaId = outside.Id, Severity = AlertSeverity.Critical });
        await db.SaveChangesAsync();
        var status = new DashboardAreaStatus(new UnitOfWork(db), [farm.Id, suspended.Id], Now);
        var page = await status.ReadAsync(null, 1, 1, default);
        Assert.Equal((2, 1, 1, 1, 1), (page.TotalCount, page.ActiveAreas, page.AreasWithAlerts,
            page.AvailableBoxes, page.MaintenanceBoxes));
        var area = Assert.Single(page.Items);
        Assert.Equal(farm.Id, area.AreaId);
        Assert.Equal((2, 4, 1, 1, 1, 1), (area.RowCount, area.TotalBoxes, area.OccupiedBoxes,
            area.AvailableBoxes, area.MaintenanceBoxes, area.OtherUnavailableBoxes));
        Assert.Equal((1, 1, 0), (area.LivingCrabs, area.MoltedCrabs, area.UnmoltedCrabs));
        var second = await status.ReadAsync(null, 2, 1, default);
        Assert.False(Assert.Single(second.Items).IsActive);
        Assert.Equal(0, second.Items[0].AvailableBoxes);
        Assert.Equal(page.AvailableBoxes, second.AvailableBoxes);
        var rows = await status.ReadAsync(farm.Id, 1, 6, default);
        Assert.Equal((2, 1), (rows.TotalCount, rows.RowsWithBoxes));
        Assert.Equal(25d, rows.SelectedArea!.OccupancyRate);
        Assert.Null(rows.Items.Single(x => x.RowId == empty.Id).OccupancyRate);
        Assert.Equal(area.TotalBoxes, rows.Items.Sum(x => x.TotalBoxes));
        Assert.Equal(0, (await new DashboardAreaStatus(new UnitOfWork(db), [], Now)
            .ReadAsync(null, 1, 6, default)).TotalCount);
    }

    [Fact]
    public async Task Groups_devices_and_alerts_only_by_verified_location_and_preserves_legacy_incidents()
    {
        await using var db = Create();
        var farm = new FarmingArea();
        var row = new FarmingRow { FarmingAreaId = farm.Id };
        var device = new Device { FarmingRowId = row.Id, EdgeState = "Approved", Status = DeviceStatus.Offline, LastSeenAt = Now.AddHours(-1) };
        var water = new WaterSystem { FarmingAreaId = farm.Id };
        var sensor = new Sensor { WaterSystemId = water.Id, IsActive = false };
        db.AddRange(farm, row, device, water, sensor,
            new FarmingRow { FarmingAreaId = farm.Id },
            new Device { FarmingAreaId = farm.Id, Status = DeviceStatus.Offline, LastSeenAt = Now.AddHours(-1) },
            new Device { FarmingAreaId = farm.Id, EdgeState = "Revoked" },
            new Device { FarmingAreaId = Guid.NewGuid(), FarmingRowId = row.Id },
            new Alert { FarmingAreaId = farm.Id, IncidentType = "device_disconnect", SourceType = "Device",
                SourceId = device.Id.ToString("N"), Severity = AlertSeverity.Critical },
            new Alert { FarmingAreaId = farm.Id, IncidentType = "device_disconnect", SourceType = "Device",
                SourceId = Guid.NewGuid().ToString(), Status = AlertStatus.Acknowledged },
            new Alert { SensorId = sensor.Id, IncidentType = "sensor_disconnect" },
            new Alert { FarmingAreaId = farm.Id, Status = AlertStatus.Resolved });
        await db.SaveChangesAsync();
        var status = new DashboardAreaStatus(new UnitOfWork(db), [farm.Id], Now);
        var rows = await status.ReadAsync(farm.Id, 1, 1, default);
        var area = rows.SelectedArea!;
        Assert.Equal((3, 2, 2), (area.OpenAlerts, area.UnverifiedSourceAlerts, area.OfflineDevices));
        Assert.Equal((2, 1, 1), (rows.AreaOnlyOpenAlerts, rows.AreaOnlyDevices, rows.AreaOnlyOfflineDevices));
        var first = Assert.Single(rows.Items);
        Assert.Equal(row.Id, first.RowId);
        Assert.Equal((1, 1), (first.OpenAlerts, first.OfflineDevices));
        var next = Assert.Single((await status.ReadAsync(farm.Id, 2, 1, default)).Items);
        Assert.Equal((0, 0), (next.OpenAlerts, next.TotalDevices));
    }

    [Fact]
    public async Task Counts_all_verified_molts_beyond_preview_without_restarting_duplicate_or_expired_cycles()
    {
        await using var db = Create();
        var farm = new FarmingArea();
        var row = new FarmingRow { FarmingAreaId = farm.Id };
        db.AddRange(farm, row);
        for (var i = 0; i < 8; i++)
        {
            var box = new Box { FarmingRowId = row.Id };
            var crab = new Crab { BoxId = box.Id, StockedAt = Now.AddDays(-1) };
            Alert Detection(int age) => new() { FarmingAreaId = farm.Id, SourceType = "Box",
                SourceId = box.Id.ToString(), IncidentType = "crab_molting", ReviewCrabId = crab.Id,
                CreatedAt = Now.AddMinutes(-age) };
            db.AddRange(box, crab, new CrabBoxAllocation { CrabId = crab.Id, BoxId = box.Id, StartTime = crab.StockedAt },
                Detection(i == 0 ? 180 : i == 1 ? 150 : 20));
            if (i < 2) db.Add(Detection(5));
        }
        await db.SaveChangesAsync();
        var status = new DashboardAreaStatus(new UnitOfWork(db), [farm.Id], Now);
        var rows = await status.ReadAsync(farm.Id, 1, 6, default);
        Assert.Equal(0, rows.SelectedArea!.OpenAlerts);
        Assert.Equal(0, rows.AreasWithAlerts);
        Assert.Equal("attention", rows.SelectedArea.AttentionLevel);
        Assert.Contains("urgent", rows.SelectedArea.AttentionReasons);
        Assert.Equal(7, rows.SelectedArea.PendingMoltingReviews);
        Assert.Equal(7, Assert.Single(rows.Items).PendingMoltingReviews);
        Assert.Equal(1, rows.Items[0].UrgentMoltingReviews);
    }

    [Fact]
    public async Task Detail_survives_paging_and_keeps_shared_incidents_off_individual_rows()
    {
        await using var db = Create();
        var farm = new FarmingArea();
        var row = new FarmingRow { FarmingAreaId = farm.Id, Code = "R2" };
        var empty = new FarmingRow { FarmingAreaId = farm.Id, Code = "R1" };
        var shared = new Device { FarmingAreaId = farm.Id, EdgeState = "Approved" };
        var local = new Device { FarmingRowId = row.Id, EdgeState = "Online", LastSeenAt = Now };
        var manager = new AppUser { FullName = "Manager", Role = UserRole.FarmManager, IsActive = true };
        db.AddRange(farm, row, empty, shared, local, manager,
            new FarmManagerAssignment { FarmingAreaId = farm.Id, ManagerUserId = manager.Id },
            new Alert { FarmingAreaId = farm.Id, IncidentType = "device_disconnect", SourceType = "Device",
                SourceId = Guid.NewGuid().ToString("N"), Severity = AlertSeverity.Critical },
            new Alert { FarmingAreaId = farm.Id, IncidentType = "device_disconnect", SourceType = "Device",
                SourceId = local.Id.ToString("N"), Status = AlertStatus.Acknowledged },
            new Alert { FarmingAreaId = farm.Id, IncidentType = "crab_molting", Severity = AlertSeverity.Critical });
        for (var i = 0; i < 8; i++)
            db.Add(new Box { FarmingRowId = row.Id, Code = "B" + i, Status = "maintenance" });
        await db.SaveChangesAsync();
        var uow = new UnitOfWork(db);
        var status = new DashboardAreaStatus(uow, [farm.Id], Now);
        var page = await status.ReadAsync(farm.Id, 1, 1, default);
        Assert.Equal((1, 1, 1), (page.AreaOnlyOpenAlerts, page.AreaOnlyUnverifiedAlerts, page.AreaOnlyCriticalAlerts));
        var detail = await status.DetailAsync(farm.Id, null, default);
        Assert.Equal(("critical", 1, 2, 1, 0), (detail.Item.AttentionLevel, detail.Item.RowsWithoutBoxes,
            detail.Item.OpenAlerts, detail.Item.AcknowledgedAlerts, detail.Item.AcknowledgeableAlerts));
        Assert.Equal("Manager", Assert.Single(detail.AssignedManagers));
        Assert.Equal(8, detail.Item.MaintenanceBoxes);
        Assert.Equal(5, detail.MaintenanceBoxPreview.Count);
        Assert.Equal("unknown", Assert.Single(detail.DeviceIssues).State);
        var sub = await status.DetailAsync(farm.Id, row.Id, default);
        Assert.Equal((1, 1, 1), (sub.Item.OpenAlerts, sub.AreaOnlyOpenAlerts, sub.AreaOnlyDevices));
        Assert.Equal(row.Id, Assert.Single(sub.AlertPreview).RowId);
        Assert.Empty(sub.DeviceIssues);
        var unused = await status.DetailAsync(farm.Id, empty.Id, default);
        Assert.Equal("unknown", unused.Item.AttentionLevel);
        Assert.Empty(unused.MaintenanceBoxPreview);
        Assert.Empty(unused.AlertPreview);
        var devices = await new DashboardCards(uow, [farm.Id], Now).PageAsync("devices", 1, default,
            filters: new DashboardCardFilters { RowId = row.Id });
        Assert.Equal(local.Id, Assert.Single(devices.Items).Id);
    }

    [Fact]
    public async Task Alert_navigation_filters_operational_incidents_by_verified_row_before_pagination()
    {
        await using var db = Create();
        var admin = new AppUser { Role = UserRole.FarmAdministrator };
        var farm = new FarmingArea();
        farm.Administrators.Add(admin);
        var row = new FarmingRow { FarmingAreaId = farm.Id };
        var device = new Device { FarmingRowId = row.Id, EdgeState = "Approved" };
        var local = new Alert { FarmingAreaId = farm.Id, IncidentType = "device_disconnect", SourceType = "Device",
            SourceId = device.Id.ToString("N"), CreatedAt = Now.AddMinutes(-5) };
        db.AddRange(admin, farm, row, device, local,
            new Alert { FarmingAreaId = farm.Id, IncidentType = "crab_molting", CreatedAt = Now },
            new Alert { FarmingAreaId = farm.Id, IncidentType = "device_disconnect", SourceType = "Device",
                SourceId = Guid.NewGuid().ToString("N"), CreatedAt = Now });
        await db.SaveChangesAsync();
        var service = new AlertService(new UnitOfWork(db), Mock.Of<INotificationService>(),
            Mock.Of<ICurrentUserService>(u => u.IsAuthenticated && u.UserId == admin.Id));
        var all = await service.QueryAsync(true, farm.Id, null, null, new() { OperationalOnly = true }, default);
        Assert.Equal(2, all.Data!.Count());
        var selected = await service.QueryAsync(true, farm.Id, null, null,
            new() { RowId = row.Id, PageSize = 1, SourceKind = "device" }, default);
        Assert.Equal(local.Id, Assert.Single(selected.Data!).Id);
        await Assert.ThrowsAsync<AppException>(() => service.QueryAsync(true, farm.Id, null, null,
            new() { RowId = Guid.NewGuid() }, default));
    }

    [Fact]
    public async Task Detail_checks_current_user_area_and_row_membership_before_returning_data()
    {
        await using var db = Create();
        var admin = new AppUser { Role = UserRole.FarmAdministrator };
        var manager = new AppUser { Role = UserRole.FarmManager };
        var farm = new FarmingArea();
        var other = new FarmingArea();
        var row = new FarmingRow { FarmingAreaId = other.Id };
        farm.Administrators.Add(admin);
        db.AddRange(admin, manager, farm, other, row);
        await db.SaveChangesAsync();
        DashboardService Service(AppUser user) => new(new UnitOfWork(db),
            Mock.Of<ICurrentUserService>(u => u.IsAuthenticated && u.UserId == user.Id));
        var result = (await Service(admin).GetAreaStatusDetailAsync(farm.Id)).Data!;
        Assert.Equal("area:" + farm.Id, result.ScopeVersion);
        Assert.Equal((await Service(admin).GetAreaScopeAsync()).Data!.ScopeVersion, result.AllAreasScopeVersion);
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() =>
            Service(admin).GetAreaStatusDetailAsync(farm.Id, row.Id))).StatusCode);
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() =>
            Service(admin).GetAreaStatusDetailAsync(other.Id))).StatusCode);
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() =>
            Service(manager).GetAreaStatusDetailAsync(farm.Id))).StatusCode);
    }
}

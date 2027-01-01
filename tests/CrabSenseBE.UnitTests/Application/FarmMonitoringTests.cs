using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace CrabSenseBE.UnitTests.Application;

public sealed class FarmMonitoringTests : IDisposable
{
    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly AppUser admin = new() { Role = UserRole.FarmAdministrator, IsActive = true };
    private readonly FarmingArea area = new() { Name = "A", Code = "A", IsActive = true };
    private readonly FarmingRow row = new() { Code = "R", Name = "Row", IsActive = true };
    private readonly FarmMonitoringService service;

    public FarmMonitoringTests()
    {
        area.Administrators.Add(admin);
        row.FarmingAreaId = area.Id;
        db.AddRange(area, row);
        service = new(new UnitOfWork(db), Mock.Of<ICurrentUserService>(u => u.IsAuthenticated && u.UserId == admin.Id));
    }

    public void Dispose() => db.Dispose();

    [Fact]
    public async Task Alert_counts_follow_verified_box_source_and_not_message_or_area()
    {
        var box = new Box { Code = "B1", FarmingRowId = row.Id, Status = "maintenance" };
        var other = new Box { Code = "B2", FarmingRowId = row.Id, Status = "empty" };
        Alert Incident(AlertStatus status) => new() { SourceType = "Box", SourceId = box.Id.ToString("N"),
            FarmingAreaId = area.Id, IncidentType = "rail_capture_failed", Message = "B2", Status = status };
        db.AddRange(box, other, Incident(AlertStatus.Acknowledged), Incident(AlertStatus.InProgress),
            Incident(AlertStatus.Resolved), new Alert { FarmingAreaId = area.Id, Message = "B2" },
            new Alert { FarmingAreaId = area.Id, IncidentType = "crab_molting" },
            new Alert { FarmingAreaId = Guid.NewGuid(), Message = "B2" });
        await db.SaveChangesAsync();
        var overview = await service.OverviewAsync(area.Id, default);
        Assert.Equal(3, overview.OperationalOpenAlerts);
        Assert.Equal(1, overview.AcknowledgedAlerts);
        Assert.Equal("B1", overview.MaintenanceCode);
        Assert.Equal(1, overview.AvailableBoxes);
        var page = await service.BoxesAsync(area.Id, 1, null, "alerts", null, default);
        var hit = Assert.Single(page.Items);
        Assert.Equal(box.Id, hit.Id);
        Assert.Equal(2, hit.BoxAlertCount);
        Assert.Equal(2, (await service.BoxAsync(area.Id, box.Id, default)).RelatedAlertIds.Length);
        Assert.Empty((await service.BoxAsync(area.Id, other.Id, default)).RelatedAlertIds);
    }

    [Fact]
    public async Task Reconciliation_and_search_run_before_pagination_without_choosing_a_duplicate()
    {
        for (int i = 0; i < 5; i++)
            db.Add(new Box { Code = $"B{i}", FarmingRowId = row.Id, Status = "empty" });
        var box = new Box { Code = "C", FarmingRowId = row.Id, IsOccupied = true };
        db.AddRange(box, new Crab { BoxId = box.Id, Code = "One", StockedAt = DateTime.UtcNow.AddDays(-1) },
            new Crab { BoxId = box.Id, Code = "Two", StockedAt = DateTime.UtcNow.AddDays(-1) });
        await db.SaveChangesAsync();
        var page = await service.BoxesAsync(area.Id, 1, null, null, null, default);
        Assert.True(page.HasMore);
        Assert.Equal(5, page.Items.Count);
        var hit = Assert.Single((await service.BoxesAsync(area.Id, 1, row.Id, "review", "TWO", default)).Items);
        Assert.Null(hit.CurrentCrab);
        Assert.Equal("duplicate", hit.ReviewReason);
    }

    [Fact]
    public async Task Permissions_and_device_lookup_are_scoped_on_every_read()
    {
        var denied = Guid.NewGuid();
        var device = new Device { FarmingAreaId = area.Id, Status = DeviceStatus.Online, EdgeState = "Approved",
            LastSeenAt = DateTime.UtcNow, DeviceCode = "A" };
        var outside = new Device { FarmingAreaId = denied, DeviceCode = "B" };
        db.AddRange(device, outside);
        await db.SaveChangesAsync();
        Assert.Equal(device.Id, Assert.Single((await service.DevicesAsync(null, 1, default)).Items).Id);
        Assert.Equal("online", (await service.DeviceAsync(area.Id, device.Id, default)).Item.State);
        await Assert.ThrowsAsync<AppException>(() => service.DeviceAsync(area.Id, outside.Id, default));
        await Assert.ThrowsAsync<AppException>(() => service.OverviewAsync(denied, default));
        await Assert.ThrowsAsync<AppException>(() => service.BoxesAsync(area.Id, 1, Guid.NewGuid(), null, null, default));
        await Assert.ThrowsAsync<AppException>(() => service.BoxAsync(area.Id, Guid.NewGuid(), default));
        admin.Role = UserRole.FarmManager;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<AppException>(() => service.DevicesAsync(area.Id, 1, default));
    }
}

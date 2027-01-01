using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using CrabSenseBE.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CrabSenseBE.UnitTests.Application;

public class DeviceConnectionPolicyTests
{
    private static readonly DateTime Now = new(2026, 12, 29, 8, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(null, DeviceStatus.Offline, "Approved", "Unknown")]
    [InlineData(6, DeviceStatus.Online, "Approved", "Unknown")]
    [InlineData(-900, DeviceStatus.Offline, "Approved", "Online")]
    [InlineData(-901, DeviceStatus.Online, "Online", "Offline")]
    [InlineData(0, DeviceStatus.Error, "Approved", "Error")]
    [InlineData(-901, DeviceStatus.Error, "Approved", "Offline")]
    [InlineData(null, DeviceStatus.Maintenance, "Approved", "Maintenance")]
    [InlineData(0, DeviceStatus.Online, "Pending", "Unknown")]
    [InlineData(0, DeviceStatus.Maintenance, "Revoked", "Disabled")]
    public void Evaluates_evidence_at_the_boundary(int? offset, DeviceStatus cached, string edge, string expected)
    {
        var d = new Device { LastSeenAt = offset.HasValue ? Now.AddSeconds(offset.Value) : null,
            Status = cached, EdgeState = edge };
        Assert.Equal(expected, DeviceConnectionPolicy.Status(d, Now, 900));
    }

    [Fact]
    public async Task Same_evidence_for_cards_monitoring_and_area_with_scoped_filter_and_kiosk()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var area = new FarmingArea { Code = "A" };
        var row = new FarmingRow { FarmingAreaId = area.Id };
        var kiosk = new FarmKiosk { FarmingAreaId = area.Id, Status = "Online", LastSeenAt = Now.AddMinutes(-4) };
        var board = new Device { DeviceCode = "Master", FarmingAreaId = area.Id, KioskId = kiosk.Id,
            FirmwareVersion = "waterbench-wifi-onboarding", LastSeenAt = Now.AddSeconds(-20) };
        var other = new Device { DeviceCode = "Slave", FarmingRowId = row.Id, LastSeenAt = Now.AddSeconds(-60) };
        var camera = new Device { DeviceCode = "USB", DeviceType = "usb-camera", FarmingAreaId = area.Id };
        db.AddRange(area, row, kiosk, board, other, camera,
            new Device { FarmingAreaId = Guid.NewGuid(), DeviceCode = "outside" },
            new Device { FarmingAreaId = area.Id, EdgeState = "Rejected" },
            new Device { FarmingAreaId = area.Id, DeviceCode = "err", LastSeenAt = Now, Status = DeviceStatus.Error },
            new Device { FarmingAreaId = area.Id, DeviceCode = "stale", LastSeenAt = Now.AddSeconds(-31) },
            new DeviceMonitoringPolicy { SourceType = "controller", SourceId = Guid.Empty, TimeoutSeconds = 30 },
            new DeviceMonitoringPolicy { SourceType = "controller", SourceId = other.Id, TimeoutSeconds = 90 },
            new ControllerEvent { DeviceId = board.Id, Kind = DeviceConnectionPolicy.PeerLoss, CreatedAt = Now.AddSeconds(-5) });
        await db.SaveChangesAsync();
        var uow = new UnitOfWork(db);
        var cards = new DashboardCards(uow, [area.Id], Now);
        var p = await cards.PageAsync("devices", 1, default);
        var summary = p.DeviceTotals!;
        Assert.Equal((5, 1, 2, 1, 1, 20d), (summary.TotalDevices, summary.OnlineDevices, summary.OfflineDevices,
            summary.UnknownDevices, summary.ErrorDevices, summary.IotOnlinePercentage!.Value));
        Assert.Equal("upstream_kiosk_offline", p.Items.Single(x => x.Id == board.Id).ReasonCode);
        var monitor = await new DeviceMonitoringReader(db).ReadAsync(Now, default, false);
        foreach (var item in p.Items)
        {
            var current = monitor.Single(x => x.Id == item.Id);
            Assert.Equal(area.Id, current.FarmingAreaId);
            Assert.Equal(item.State, current.ConnectionStatus.ToLowerInvariant());
        }
        var selected = await cards.PageAsync("devices", 1, default, "unknown");
        Assert.Equal(camera.Id, Assert.Single(selected.Items).Id);
        Assert.Equal(summary, selected.DeviceTotals);
        await Assert.ThrowsAsync<AppException>(() => cards.PageAsync("devices", 1, default, "invalid"));
        var byArea = await new DashboardAreaStatus(uow, [area.Id], Now).ReadAsync(area.Id, 1, 10, default);
        Assert.Equal((4, 2, 1, 1), (byArea.AreaOnlyDevices, byArea.AreaOnlyOfflineDevices,
            byArea.AreaOnlyUnknownDevices, byArea.AreaOnlyErrorDevices));
        board.LastSeenAt = Now;
        await db.SaveChangesAsync();
        var restored = await cards.PageAsync("devices", 1, default, "online");
        Assert.Contains(restored.Items, x => x.Id == board.Id);
    }
}

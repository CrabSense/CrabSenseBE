using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace CrabSenseBE.UnitTests.Application;

public class FarmingAreaDimensionsTests : IDisposable
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly AppUser _owner = new()
    {
        Username = "dimensions-test", FullName = "Farm admin",
        Role = UserRole.FarmAdministrator, IsActive = true
    };
    private readonly FarmingService _service;
    private readonly RailDesk _desk;
    private readonly Mock<IAreaGeocoder> _geocoder = new();

    public FarmingAreaDimensionsTests()
    {
        _db.Add(_owner);
        _db.SaveChanges();
        var repos = new UnitOfWork(_db);
        var uow = new Mock<IUnitOfWork>();
        uow.SetupSerializableExecution<Guid>();
        uow.SetupSerializableExecution<ApiResponse<FarmingAreaDto>>();
        uow.SetupGet(x => x.OperationLogs).Returns(repos.OperationLogs);
        uow.SetupSerializableExecution<ApiResponse<FarmingRowDto>>();
        uow.SetupSerializableExecution<ApiResponse<BoxDto>>();
        uow.SetupSerializableExecution<ApiResponse<IReadOnlyList<BoxDto>>>();
        uow.SetupGet(x => x.Crabs).Returns(repos.Crabs);
        uow.SetupGet(x => x.CrabBoxAllocations).Returns(repos.CrabBoxAllocations);
        uow.SetupGet(x => x.BoxStatusHistories).Returns(repos.BoxStatusHistories);
        uow.SetupGet(x => x.QrCodes).Returns(repos.QrCodes);
        uow.SetupGet(x => x.Boxes).Returns(repos.Boxes);
        uow.SetupGet(x => x.FarmKiosks).Returns(repos.FarmKiosks);
        uow.SetupGet(x => x.EdgeCommands).Returns(repos.EdgeCommands);
        uow.SetupGet(x => x.RailCaptureRequests).Returns(repos.RailCaptureRequests);
        uow.SetupGet(x => x.Devices).Returns(repos.Devices);
        uow.SetupGet(x => x.CameraRails).Returns(repos.CameraRails);
        uow.SetupGet(x => x.RailBoxSlots).Returns(repos.RailBoxSlots);
        uow.SetupGet(x => x.Users).Returns(repos.Users);
        uow.SetupGet(x => x.FarmingAreas).Returns(repos.FarmingAreas);
        uow.SetupGet(x => x.FarmingRows).Returns(repos.FarmingRows);
        uow.SetupGet(x => x.Alerts).Returns(repos.Alerts);
        uow.SetupGet(x => x.WaterSystems).Returns(repos.WaterSystems);
        uow.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken ct) => _db.SaveChangesAsync(ct));
        var actor = Mock.Of<ICurrentUserService>(x => x.IsAuthenticated && x.UserId == _owner.Id);
        _geocoder.Setup(x => x.LookupAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AreaGeocodeResult("notFound"));
        _service = new FarmingService(uow.Object, Mock.Of<IBoxQrService>(), Mock.Of<IPublicImageStorage>(), actor, _geocoder.Object);
        _desk = new RailDesk(uow.Object, actor);
    }

    private static readonly CreateFarmingAreaRequest ValidCreate = new("A", Address: "12 đường A",
        RegionCode: "NORTH", SubRegionCode: "RED_RIVER_DELTA", ProvinceCode: "01", CommuneCode: "00004");
    private static readonly UpdateFarmingAreaRequest ValidEdit = new("B", Address: "12 đường A",
        RegionCode: "NORTH", SubRegionCode: "RED_RIVER_DELTA", ProvinceCode: "01", CommuneCode: "00004");

    private async Task<Guid> CreateRoomAsync()
    {
        var area = await _service.CreateAreaAsync(ValidCreate with
        {
            LengthMeters = 6m, WidthMeters = 4m, HeightMeters = 3m
        }, _owner.Id);
        return area.Data!.Id;
    }

    [Fact]
    public async Task SimulationRailFollowsOnlyItsRackAndNeverAcceptsHardwareCommands()
    {
        var area = await CreateRoomAsync();
        var row = (await _service.CreateRowAsync(new(area, "Kệ A", TierCount: 3, ColumnCount: 5))).Data!;
        var other = (await _service.CreateRowAsync(new(area, "Kệ B", TierCount: 1, ColumnCount: 1))).Data!;
        await _service.CreateBoxAsync(new(other.Id));
        var box = (await _service.CreateBoxAsync(new(row.Id, TierNumber: 3, ColumnNumber: 5))).Data!;
        var id = await _desk.CreateSimulationAsync(row.Id, "SIM-01");
        var rail = await _db.CameraRails.SingleAsync();
        Assert.Equal((3, 5, CameraRail.Simulation), (rail.TierCount, rail.ColumnCount, rail.OperationMode));
        Assert.Null(rail.ControllerDeviceId);
        Assert.Empty(_db.Devices);
        var slot = await _db.RailBoxSlots.SingleAsync();
        Assert.Equal((box.Id, 2, 4), (slot.BoxId, slot.Tier, slot.Column));
        Assert.Null(slot.StopXmm);
        var layout = Assert.Single(await _desk.LayoutsAsync());
        Assert.Equal((row.Id, CameraRail.Simulation), (layout.FarmingRowId!.Value, layout.OperationMode));
        Assert.Empty(await _desk.DueRailIdsAsync());
        Assert.Empty(await _desk.ListAsync());
        Assert.Equal(box.Id, Assert.Single(await _desk.SlotsAsync(id)).BoxId);
        await Assert.ThrowsAsync<AppException>(() => _desk.SetSimulationOffsetAsync(id, new(1000, 0, 0)));
        await Assert.ThrowsAsync<AppException>(() => _desk.CreateSimulationAsync(row.Id, "SIM-02"));
        await Assert.ThrowsAsync<AppException>(() => _desk.CreateSimulationAsync(other.Id, "SIM-01"));
        await Assert.ThrowsAsync<AppException>(() => _desk.HomeAsync(id));
        await Assert.ThrowsAsync<AppException>(() => _desk.SetLayoutAsync(id, 4, 4));
        Assert.Null(rail.CurrentKind);
        await _service.CreateBoxesBulkAsync(row.Id, 3);
        await _service.CreateBoxAsync(new(row.Id));
        Assert.Equal(5, await _db.RailBoxSlots.CountAsync());
        await _service.UpdateBoxAsync(box.Id, new(box.Code, "empty", false, TierNumber: 2, ColumnNumber: 3));
        await _service.UpdateRowAsync(row.Id, new("Kệ A", TierCount: 2, ColumnCount: 4));
        await _desk.SetSimulationOffsetAsync(id, new(10, 15, -20));
        _db.ChangeTracker.Clear();
        slot = await _db.RailBoxSlots.SingleAsync(s => s.BoxId == box.Id);
        rail = await _db.CameraRails.SingleAsync();
        Assert.Equal((1, 2), (slot.Tier, slot.Column));
        Assert.Equal((2, 4, 10m, 15m, -20m), (rail.TierCount, rail.ColumnCount, rail.OffsetXmm, rail.OffsetYmm, rail.OffsetZmm));
        await _service.DeleteBoxAsync(box.Id);
        Assert.Equal(4, await _db.RailBoxSlots.CountAsync());
        await _desk.DeleteSimulationAsync(id);
        Assert.Empty(_db.CameraRails);
        Assert.Empty(_db.RailBoxSlots);
        Assert.Equal(5, await _db.Boxes.CountAsync());
    }

    [Fact]
    public async Task PairingPreservesAllFifteenSlotsAndDoesNotStartHardware()
    {
        var area = await CreateRoomAsync();
        var row = (await _service.CreateRowAsync(new(area, "A", TierCount: 3, ColumnCount: 5))).Data!;
        await _service.CreateBoxAsync(new(row.Id, TierNumber: 3, ColumnNumber: 5));
        await _service.CreateBoxesBulkAsync(row.Id, 14);
        var id = await _desk.CreateSimulationAsync(row.Id, "KEEP", new(-15, 10, 20));
        var kiosk = new FarmKiosk { Code = "K1", FarmingAreaId = area };
        var controller = new Device { DeviceCode = "RailCam-A123", DeviceType = "esp32-rail",
            FarmingAreaId = area, KioskId = kiosk.Id, Status = DeviceStatus.Offline };
        _db.AddRange(kiosk, controller);
        await _db.SaveChangesAsync();
        var before = await _db.RailBoxSlots.AsNoTracking().OrderBy(s => s.Id).ToListAsync();
        Assert.Equal(15, before.Count);
        await _desk.PairControllerAsync(id, controller.Id);
        _db.ChangeTracker.Clear();
        var rail = await _db.CameraRails.SingleAsync();
        Assert.Equal((id, CameraRail.Hardware, "KEEP", row.Id, 3, 5, -15m), (rail.Id, rail.OperationMode, rail.Code,
            rail.FarmingRowId!.Value, rail.TierCount, rail.ColumnCount, rail.OffsetXmm));
        Assert.Equal(controller.Id, rail.ControllerDeviceId);
        Assert.Equal(kiosk.Id, rail.KioskId);
        Assert.Null(rail.CurrentKind);
        Assert.False(rail.IsHomed);
        Assert.True(rail.SchedulePaused);
        Assert.Equal("Unverified", rail.CalibrationStatus);
        var after = await _db.RailBoxSlots.OrderBy(s => s.Id).ToListAsync();
        Assert.Equal(before.Select(s => (s.Id, s.BoxId, s.Tier, s.Column)), after.Select(s => (s.Id, s.BoxId, s.Tier, s.Column)));
        var boxes = await _db.Boxes.Where(x => x.FarmingRowId == row.Id).ToDictionaryAsync(x => x.Id);
        Assert.All(after, s =>
        {
            Assert.Equal((s.Tier + 1, s.Column + 1), (boxes[s.BoxId].TierNumber!.Value, boxes[s.BoxId].ColumnNumber!.Value));
            Assert.Null(s.StopXmm);
            Assert.Null(s.StopZmm);
        });
        Assert.Single(await _db.OperationLogs.Where(l => l.EntityId == id && l.Action == "PairRailController").ToListAsync());
        Assert.Empty(_db.RailCaptureRuns);
    }

    [Fact]
    public async Task KioskRegistrationAndHeartbeatAreSpecificToOnePhysicalRail()
    {
        const string key = "test-rail-kiosk";
        var area = await CreateRoomAsync();
        var row = (await _service.CreateRowAsync(new(area, "A", TierCount: 3, ColumnCount: 5))).Data!;
        await _service.CreateBoxesBulkAsync(row.Id, 15);
        var id = await _desk.CreateSimulationAsync(row.Id, "A");
        var before = await _db.RailBoxSlots.AsNoTracking().OrderBy(s => s.Id).ToListAsync();
        var board = new Device { DeviceCode = "RAY-A01", DeviceType = "esp32-rail", FarmingAreaId = area };
        var kiosk = new FarmKiosk { Code = "K1", FarmingAreaId = area, Status = "Online" };
        var second = new Device { DeviceCode = "RailCam-BCDE", DeviceType = "esp32-rail",
            MacAddress = "10:20:30:40:BC:DE", FarmingAreaId = area, KioskId = kiosk.Id };
        _db.AddRange(board, kiosk, second, new KioskCredential { KioskId = kiosk.Id,
            SecretHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key))) },
            new CameraRail { Code = "B", FarmingAreaId = area, KioskId = kiosk.Id, ControllerDeviceId = second.Id });
        await _db.SaveChangesAsync();
        Assert.Single(await _desk.ConnectionsAsync());
        await _desk.PairControllerAsync(id, board.Id);
        async Task<RailConnection> Link() => (await _desk.ConnectionsAsync()).Single(c => c.RailId == id);
        Assert.Equal("Unlinked", (await Link()).State);
        await _desk.ConnectKioskAsync(id, new(board.Id, kiosk.Id, null));
        Assert.Equal("NoBoard", (await Link()).State);
        await Assert.ThrowsAsync<AppException>(() => _desk.ConnectKioskAsync(id, new(board.Id, kiosk.Id, kiosk.Id, "invalid")));
        await Assert.ThrowsAsync<AppException>(() => _desk.ConnectKioskAsync(id, new(board.Id, kiosk.Id, kiosk.Id, second.MacAddress)));
        Assert.Null(board.MacAddress);
        await _desk.ConnectKioskAsync(id, new(board.Id, kiosk.Id, kiosk.Id, "10-20-30-40-aa-bb"));
        _db.ChangeTracker.Clear();
        Assert.Equal("Unprovisioned", (await Link()).State);
        var edge = new KioskProvisioningService(new UnitOfWork(_db),
            Mock.Of<ICurrentUserService>(x => x.IsAuthenticated && x.UserId == _owner.Id));
        var registration = await edge.RegisterControllerAsync(key,
            new("RailCam-AABB", "10:20:30:40:AA:BB", null, null, null, ResolveRailProfile: true));
        Assert.Equal(board.Id, registration.Data!.DeviceId);
        Assert.True((await Link()).CanApprove);
        await edge.ApproveControllerAsync(board.Id);
        await edge.TouchAsync(key, null);
        await _desk.JobForDeviceAsync(board.DeviceCode);
        Assert.Equal("Waiting", (await Link()).State);
        await edge.TouchAsync(key, null, railPeers: [new(board.DeviceCode, "10:20:30:40:AA:FF", DateTimeOffset.UtcNow)]);
        Assert.False((await Link()).Online);
        await edge.TouchAsync(key, null, railPeers: [new(board.DeviceCode, "10:20:30:40:AA:BB", DateTimeOffset.UtcNow)]);
        _db.ChangeTracker.Clear();
        Assert.True((await Link()).Online);
        Assert.True((await _desk.StatusAsync(id)).Online);
        Assert.False((await _desk.ConnectionsAsync()).Single(c => c.RailId != id).Online);
        var connected = await _db.CameraRails.SingleAsync(r => r.Id == id);
        Assert.Equal(kiosk.Id, connected.KioskId);
        Assert.Null(connected.CurrentKind);
        Assert.True(connected.SchedulePaused);
        var after = await _db.RailBoxSlots.OrderBy(s => s.Id).ToListAsync();
        Assert.Equal(15, before.Count);
        Assert.Equal(before.Select(s => (s.Id, s.BoxId, s.Tier, s.Column)), after.Select(s => (s.Id, s.BoxId, s.Tier, s.Column)));

        var device = await _db.Devices.SingleAsync(d => d.Id == board.Id);
        device.LastSeenAt = DateTime.UtcNow.AddSeconds(-45);
        await _db.SaveChangesAsync();
        Assert.Equal("Delayed", (await Link()).State);
        Assert.True((await Link()).Online);
        Assert.True((await _desk.StatusAsync(id)).Online);
        device.LastSeenAt = DateTime.UtcNow.AddMinutes(-2);
        await _db.SaveChangesAsync();
        Assert.Equal("Offline", (await Link()).State);
        device.LastSeenAt = DateTime.UtcNow;
        (await _db.FarmKiosks.SingleAsync()).LastSeenAt = DateTime.UtcNow.AddMinutes(-2);
        await _db.SaveChangesAsync();
        Assert.Equal("KioskDelayed", (await Link()).State);
        Assert.True((await _desk.StatusAsync(id)).Online);
        device.LastSeenAt = DateTime.UtcNow.AddMinutes(-2);
        await _db.SaveChangesAsync();
        Assert.Equal("Offline", (await Link()).State);
        Assert.False((await _desk.StatusAsync(id)).Online);
        device.LastSeenAt = DateTime.UtcNow;
        (await _db.FarmKiosks.SingleAsync()).LastSeenAt = DateTime.UtcNow.AddMinutes(-6);
        await _db.SaveChangesAsync();
        Assert.Equal("KioskOffline", (await Link()).State);
        Assert.False((await _desk.StatusAsync(id)).Online);
    }

    [Fact]
    public async Task KioskLinkRejectsInactiveForeignStaleBusyOrAlreadyOwnedEquipment()
    {
        var area = await CreateRoomAsync();
        var row = (await _service.CreateRowAsync(new(area, "A", TierCount: 3, ColumnCount: 5))).Data!;
        var id = await _desk.CreateSimulationAsync(row.Id, "A");
        var controller = new Device { DeviceCode = "RailCam-0111", DeviceType = "esp32-rail", FarmingAreaId = area,
            MacAddress = "11:22:33:44:01:11", LastSeenAt = DateTime.UtcNow, Status = DeviceStatus.Online };
        var ok = new FarmKiosk { FarmingAreaId = area, Code = "K1", Status = "Offline" };
        var foreign = new FarmKiosk { FarmingAreaId = Guid.NewGuid(), Code = "K2", Status = "Online" };
        var revoked = new FarmKiosk { FarmingAreaId = area, Code = "K3", Status = "Revoked" };
        var draft = new FarmKiosk { FarmingAreaId = area, Code = "K4" };
        _db.AddRange(controller, ok, foreign, revoked, draft);
        await _db.SaveChangesAsync();
        var link = new RailKioskLink(controller.Id, ok.Id, null);
        await Assert.ThrowsAsync<AppException>(() => _desk.ConnectKioskAsync(id, link));
        await _desk.PairControllerAsync(id, controller.Id);
        Assert.Equal(ok.Id, Assert.Single(await _desk.KioskOptionsAsync(id)).Id);
        foreach (var bad in new[] { link with { KioskId = foreign.Id }, link with { KioskId = revoked.Id },
                     link with { KioskId = draft.Id }, link with { ControllerDeviceId = Guid.NewGuid() },
                     link with { ExpectedKioskId = Guid.NewGuid() }, link with { BoardMac = "10:20:30:40:AA:BB" } })
            await Assert.ThrowsAsync<AppException>(() => _desk.ConnectKioskAsync(id, bad));
        var rail = await _db.CameraRails.SingleAsync();
        rail.CurrentKind = "home";
        await _db.SaveChangesAsync();
        await Assert.ThrowsAsync<AppException>(() => _desk.ConnectKioskAsync(id, link));
        rail.CurrentKind = null;
        var command = new EdgeCommand { DeviceCode = controller.DeviceCode, ExpiresAt = DateTime.UtcNow.AddSeconds(60) };
        _db.Add(command);
        await _db.SaveChangesAsync();
        await Assert.ThrowsAsync<AppException>(() => _desk.ConnectKioskAsync(id, link));
        Assert.Null(controller.KioskId);
        Assert.Null(rail.KioskId);
        command.Status = "acknowledged";
        await _db.SaveChangesAsync();
        await _desk.ConnectKioskAsync(id, link);
        Assert.Equal("Approved", controller.EdgeState);
        Assert.Null(controller.LastSeenAt);
        var other = new FarmKiosk { FarmingAreaId = area, Code = "K5", Status = "Online" };
        _db.Add(other);
        await _db.SaveChangesAsync();
        await Assert.ThrowsAsync<AppException>(() => _desk.ConnectKioskAsync(id, new(controller.Id, other.Id, ok.Id)));
        Assert.Equal(ok.Id, controller.KioskId);
        Assert.Equal(ok.Id, rail.KioskId);
    }

    [Fact]
    public async Task ControllerChosenBeforeAnotherPairingCannotBeClaimedTwice()
    {
        var area = await CreateRoomAsync();
        var a = (await _service.CreateRowAsync(new(area, "A", TierCount: 3, ColumnCount: 5))).Data!;
        var b = (await _service.CreateRowAsync(new(area, "B", TierCount: 3, ColumnCount: 5))).Data!;
        var first = await _desk.CreateSimulationAsync(a.Id, null);
        var second = await _desk.CreateSimulationAsync(b.Id, null);
        var controller = new Device { DeviceCode = "RailCam-0111", DeviceType = "esp32-rail", FarmingAreaId = area };
        _db.Add(controller);
        await _db.SaveChangesAsync();
        var choice = Assert.Single(await _desk.AvailableControllersAsync(second));

        await _desk.PairControllerAsync(first, controller.Id);
        _db.ChangeTracker.Clear();
        var failure = await Assert.ThrowsAsync<AppException>(() => _desk.PairControllerAsync(second, choice.Id));
        Assert.Equal(409, failure.StatusCode);
        Assert.Empty(await _desk.AvailableControllersAsync(second));
        Assert.Equal(first, (await _db.CameraRails.SingleAsync(r => r.ControllerDeviceId == controller.Id)).Id);
        Assert.Equal(CameraRail.Simulation, (await _db.CameraRails.SingleAsync(r => r.Id == second)).OperationMode);
    }

    [Fact]
    public async Task PairingRechecksAvailableDevicesAndRejectsStalePositions()
    {
        var area = await CreateRoomAsync();
        var row = (await _service.CreateRowAsync(new(area, "A", TierCount: 2, ColumnCount: 3))).Data!;
        var id = await _desk.CreateSimulationAsync(row.Id, null);
        await _service.CreateBoxAsync(new(row.Id, TierNumber: 2, ColumnNumber: 3));
        var revoked = new FarmKiosk { FarmingAreaId = area, Code = "K-OLD", Status = "Revoked" };
        Device Board(string code) => new() { DeviceCode = code, DeviceType = "esp32-rail", FarmingAreaId = area };
        var ok = Board("OK");
        var busy = Board("BUSY");
        var foreign = Board("OTHER");
        foreign.FarmingAreaId = Guid.NewGuid();
        var badKiosk = Board("OLD");
        badKiosk.KioskId = revoked.Id;
        var sensor = Board("OTHER-TYPE");
        sensor.DeviceType = "esp32-realtime-sensor";
        var pending = Board("PENDING");
        pending.EdgeState = "Pending";
        var maintenance = Board("MAINT");
        maintenance.Status = DeviceStatus.Maintenance;
        var invalid = new[] { busy, foreign, badKiosk, sensor, pending, maintenance };
        _db.AddRange(invalid);
        _db.AddRange(revoked, ok, new CameraRail { Code = "REAL", FarmingAreaId = area, ControllerDeviceId = busy.Id });
        await _db.SaveChangesAsync();
        Assert.Equal(ok.Id, Assert.Single(await _desk.AvailableControllersAsync(id)).Id);
        foreach (var board in invalid)
            await Assert.ThrowsAsync<AppException>(() => _desk.PairControllerAsync(id, board.Id));
        var slot = await _db.RailBoxSlots.SingleAsync();
        slot.Column = 0;
        await _db.SaveChangesAsync();
        await Assert.ThrowsAsync<AppException>(() => _desk.PairControllerAsync(id, ok.Id));
        _db.ChangeTracker.Clear();
        Assert.Equal(CameraRail.Simulation, (await _db.CameraRails.SingleAsync(r => r.Id == id)).OperationMode);
        Assert.Equal(0, (await _db.RailBoxSlots.SingleAsync()).Column);
        Assert.Equal(3, (await _db.Boxes.SingleAsync()).ColumnNumber);
    }

    [Fact]
    public async Task SimulationRailCanStartEmptyAndPreservesRealCalibration()
    {
        var area = await CreateRoomAsync();
        var row = (await _service.CreateRowAsync(new(area, "A", TierCount: 3, ColumnCount: 5))).Data!;
        var real = new CameraRail { FarmingAreaId = area, Code = "REAL" };
        _db.CameraRails.Add(real);
        await _db.SaveChangesAsync();
        await Assert.ThrowsAsync<AppException>(() => _desk.DeleteSimulationAsync(real.Id));
        var foreignArea = new FarmingArea { Name = "Another farm", Code = "FOREIGN" };
        var foreignRow = new FarmingRow { FarmingAreaId = foreignArea.Id, Code = "OUT", TierCount = 1, ColumnCount = 1 };
        _db.AddRange(foreignArea, foreignRow);
        await _db.SaveChangesAsync();
        await Assert.ThrowsAsync<AppException>(() => _desk.CreateSimulationAsync(foreignRow.Id, null));
        var id = await _desk.CreateSimulationAsync(row.Id, null);
        Assert.Empty(await _desk.SlotsAsync(id));
        Assert.Empty(_db.RailBoxSlots);
        await _desk.DeleteSimulationAsync(id);
        var box = (await _service.CreateBoxAsync(new(row.Id))).Data!;
        _db.RailBoxSlots.Add(new RailBoxSlot { CameraRailId = real.Id, BoxId = box.Id, StopXmm = 25, StopZmm = 55 });
        await _db.SaveChangesAsync();
        await Assert.ThrowsAsync<AppException>(() => _desk.CreateSimulationAsync(row.Id, null));
        _db.ChangeTracker.Clear();
        Assert.Equal(real.Id, (await _db.CameraRails.SingleAsync()).Id);
        Assert.Equal(25m, (await _db.RailBoxSlots.SingleAsync()).StopXmm);
    }

    [Fact]
    public async Task RowFrameUsesCountsOnWriteAndReadWithoutCreatingBoxes()
    {
        var areaId = await CreateRoomAsync();
        var created = (await _service.CreateRowAsync(new(areaId, "Dãy 1", TierCount: 3, ColumnCount: 5))).Data!;
        Assert.Equal(15, created.Capacity);
        Assert.Equal(1.90m, created.FrameLengthMeters);
        Assert.Equal(.55m, created.FrameWidthMeters);
        Assert.Equal(1.75m, created.FrameHeightMeters);
        Assert.Empty(_db.Boxes);
        _db.ChangeTracker.Clear();
        var update = (await _service.UpdateRowAsync(created.Id, new("Dãy 1", TierCount: 4, ColumnCount: 6))).Data!;
        Assert.Equal(24, update.Capacity);
        Assert.Equal(2.251m, update.FrameLengthMeters);
        Assert.Equal(2.07m, update.FrameHeightMeters);
        _db.ChangeTracker.Clear();
        await _service.UpdateRowAsync(created.Id, new("Dãy đổi tên"));
        var read = Assert.Single((await _service.GetRowsAsync(new(areaId))).Data!.Items);
        Assert.Equal(4, read.TierCount);
        Assert.Equal(6, read.ColumnCount);
        Assert.Equal(24, read.Capacity);
        Assert.Equal(2.251m, read.FrameLengthMeters);
        Assert.Equal(0, read.BoxCount);
        Assert.Empty(_db.Boxes);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(3, -1)]
    [InlineData(null, 5)]
    [InlineData(3, null)]
    [InlineData(10, 51)]
    [InlineData(int.MaxValue, int.MaxValue)]
    public async Task RejectInvalidFrames(int? tiers, int? columns)
    {
        var area = await CreateRoomAsync();
        await Assert.ThrowsAsync<AppException>(() => _service.CreateRowAsync(
            new(area, "R", TierCount: tiers, ColumnCount: columns)));
        Assert.Empty(_db.FarmingRows);
    }

    [Fact]
    public async Task LegacyRowRetainsCapacityUntilConfiguredAndCannotLoseExistingBoxes()
    {
        var row = new FarmingRow { Name = "Dãy cũ", Code = "DAY-A01", Capacity = 0, FarmingAreaId = await CreateRoomAsync() };
        _db.FarmingRows.Add(row);
        await _db.SaveChangesAsync();
        var saved = (await _service.UpdateRowAsync(row.Id, new("Dãy cũ"))).Data!;
        Assert.Null(saved.FrameLengthMeters);
        Assert.Equal(0, saved.Capacity);
        _db.Boxes.AddRange(new Box { Code = "BOX-01", FarmingRowId = row.Id }, new Box { Code = "BOX-02", FarmingRowId = row.Id });
        await _db.SaveChangesAsync();
        await Assert.ThrowsAsync<AppException>(() => _service.UpdateRowAsync(row.Id, new("Dãy cũ", TierCount: 1, ColumnCount: 1)));
        Assert.Null(row.TierCount);
        Assert.Equal(2, _db.Boxes.Count());
        await _service.UpdateRowAsync(row.Id, new("Dãy cũ", TierCount: 2, ColumnCount: 1));
        Assert.Equal(new int?[] { 1, 2 }, _db.Boxes.OrderBy(b => b.Code).Select(b => b.TierNumber).ToList());
        Assert.All(_db.Boxes, b => Assert.Equal(1, b.ColumnNumber));
    }

    [Fact]
    public async Task BoxPlacementFillsHolesFromLowerLeftAndKeepsExistingPositions()
    {
        var area = await CreateRoomAsync();
        var row = (await _service.CreateRowAsync(new(area, "Kệ A", TierCount: 2, ColumnCount: 3))).Data!;
        var manual = (await _service.CreateBoxAsync(new(row.Id, TierNumber: 1, ColumnNumber: 2))).Data!;
        var batch = (await _service.CreateBoxesBulkAsync(row.Id, 3)).Data!;
        Assert.Equal(new[] { (1, 1), (1, 3), (2, 1) },
            batch.Select(b => (b.TierNumber!.Value, b.ColumnNumber!.Value)).ToArray());
        var move = new UpdateBoxRequest(manual.Code, "empty", false, TierNumber: 2, ColumnNumber: 3,
            ExpectedTierNumber: 1, ExpectedColumnNumber: 2);
        var moved = (await _service.UpdateBoxAsync(manual.Id, move)).Data!;
        Assert.Equal((2, 3), (moved.TierNumber, moved.ColumnNumber));
        await Assert.ThrowsAsync<AppException>(() => _service.UpdateBoxAsync(manual.Id, move with { ColumnNumber = 2 }));
        var next = (await _service.CreateBoxAsync(new(row.Id))).Data!;
        Assert.Equal((1, 2), (next.TierNumber, next.ColumnNumber));
        await _service.UpdateBoxAsync(manual.Id, new(manual.Code, "maintenance", false));
        var same = (await _service.GetBoxByIdAsync(manual.Id)).Data!;
        Assert.Equal((2, 3), (same.TierNumber, same.ColumnNumber));
        await Assert.ThrowsAsync<AppException>(() => _service.UpdateRowAsync(row.Id, new("Kệ A", TierCount: 3, ColumnCount: 2)));
        var other = (await _service.CreateRowAsync(new(area, "Kệ B", TierCount: 1, ColumnCount: 2))).Data!;
        var first = (await _service.CreateBoxAsync(new(other.Id))).Data!;
        Assert.Equal((1, 1), (first.TierNumber, first.ColumnNumber));
    }

    [Fact]
    public async Task ManualBatchReservesSelectedBaysInOrderAndAutoPlacementSkipsThem()
    {
        var row = (await _service.CreateRowAsync(new(await CreateRoomAsync(), "Kệ B", TierCount: 3, ColumnCount: 5))).Data!;
        var placed = (await _service.CreateBoxesBulkAsync(row.Id, 3, [new(3,5), new(1,1), new(2,3)])).Data!;
        Assert.Equal(new[] { (3,5), (1,1), (2,3) }, placed.Select(b => (b.TierNumber!.Value, b.ColumnNumber!.Value)));
        Assert.Equal(3, placed.Select(b => b.Code).Distinct().Count());
        var auto = (await _service.CreateBoxesBulkAsync(row.Id, 2)).Data!;
        Assert.Equal(new[] { (1,2), (1,3) }, auto.Select(b => (b.TierNumber!.Value, b.ColumnNumber!.Value)));
        Assert.Equal(5, _db.Boxes.Count());
    }

    [Fact]
    public async Task ManualBatchRejectsPartialDuplicateOrUnavailableChoicesBeforeSaving()
    {
        var row = (await _service.CreateRowAsync(new(await CreateRoomAsync(), "Kệ B", TierCount: 2, ColumnCount: 3))).Data!;
        await _service.CreateBoxAsync(new(row.Id));
        BoxPositionRequest[][] invalid = [
            [], [new(1,2)], [new(1,2), null!], [new(1,2), new(1,1)], [new(1,2), new(1,2)],
            [new(1,2), new(3,1)], [new(1,2), new(1,4)], [new(1,2), new(0,1)]
        ];
        foreach (var selection in invalid)
        {
            await Assert.ThrowsAsync<AppException>(() => _service.CreateBoxesBulkAsync(row.Id, 2, selection));
            Assert.Single(_db.Boxes);
            Assert.DoesNotContain(_db.ChangeTracker.Entries<Box>(), entry => entry.State == EntityState.Added);
        }
        var retry = (await _service.CreateBoxesBulkAsync(row.Id, 2, [new(1,2), new(2,3)])).Data!;
        Assert.Equal(2, retry.Count);
        Assert.Equal(3, _db.Boxes.Count());
    }

    [Fact]
    public async Task RejectOverlapsPartialPositionsOutOfBoundsAndOverCapacity()
    {
        var row = (await _service.CreateRowAsync(new(await CreateRoomAsync(), "Kệ B", TierCount: 1, ColumnCount: 3))).Data!;
        var one = (await _service.CreateBoxAsync(new(row.Id))).Data!;
        var two = (await _service.CreateBoxAsync(new(row.Id))).Data!;
        foreach (var (tier, column) in new (int?, int?)[] { (1,1), (0,2), (2,1), (1,4), (null,3), (1,null) })
            await Assert.ThrowsAsync<AppException>(() => _service.CreateBoxAsync(new(row.Id, TierNumber: tier, ColumnNumber: column)));
        await Assert.ThrowsAsync<AppException>(() => _service.UpdateBoxAsync(two.Id,
            new(two.Code, two.Status, false, TierNumber: one.TierNumber, ColumnNumber: one.ColumnNumber)));
        await Assert.ThrowsAsync<AppException>(() => _service.CreateBoxesBulkAsync(row.Id, 2));
        Assert.Equal(2, _db.Boxes.Count());
    }

    [Fact]
    public async Task MeasurementsDriveAreaOnCreateEditAndRead()
    {
        var first = (await _service.CreateAreaAsync(ValidCreate with { AreaSquareMeters = 999,
            LengthMeters = 4.125m, WidthMeters = 3m, HeightMeters = 2.5m }, _owner.Id)).Data!;
        Assert.Equal(12.38m, first.AreaSquareMeters);
        _db.ChangeTracker.Clear();

        var edit = (await _service.UpdateAreaAsync(first.Id, ValidEdit with { WidthMeters = 4m })).Data!;
        Assert.Equal(16.5m, edit.AreaSquareMeters);
        await _service.UpdateAreaAsync(first.Id, ValidEdit with { AreaSquareMeters = 888, HeightMeters = 3.2m });
        _db.ChangeTracker.Clear();

        var area = (await _service.GetAreaByIdAsync(first.Id)).Data!;
        Assert.Equal(4.125m, area.LengthMeters);
        Assert.Equal(4m, area.WidthMeters);
        Assert.Equal(3.2m, area.HeightMeters);
        Assert.Equal(16.5m, area.AreaSquareMeters);
        var list = (await _service.GetAreasAsync(new(IsActive: true))).Data!;
        Assert.Equal(area.LengthMeters, Assert.Single(list.Items).LengthMeters);
    }

    [Fact]
    public async Task LegacyAreaRemainsUnmeasuredUntilAllDimensionsProvided()
    {
        var area = new FarmingArea { Code = "AREA-A01", Name = "A", AreaSquareMeters = 25 };
        area.Administrators.Add(_owner);
        _db.Add(area);
        await _db.SaveChangesAsync();
        var rename = (await _service.UpdateAreaAsync(area.Id, ValidEdit)).Data!;
        Assert.Equal(25m, rename.AreaSquareMeters);
        Assert.Null(rename.LengthMeters);
        var edit = (await _service.UpdateAreaAsync(area.Id, ValidEdit with { LengthMeters = 10, WidthMeters = 5, HeightMeters = 3 })).Data!;
        Assert.Equal(50m, edit.AreaSquareMeters);
        await _service.UpdateAreaAsync(area.Id, new("B", Status: "Closed", StatusOnly: true));
        Assert.Equal(10m, (await _db.FarmingAreas.SingleAsync()).LengthMeters);
    }

    [Fact]
    public async Task ExactLimitsAreAcceptedAndAnAreaAloneCannotBypassThem()
    {
        var ex = await Assert.ThrowsAsync<AppException>(() =>
            _service.CreateAreaAsync(ValidCreate with { Name = "Missing", AreaSquareMeters = 50 }, _owner.Id));
        Assert.Equal(400, ex.StatusCode);
        var result = (await _service.CreateAreaAsync(ValidCreate with { Name = "Minimum", LengthMeters = 2.5m,
            WidthMeters = 2m, HeightMeters = 2.5m }, _owner.Id)).Data!;
        Assert.Equal(5m, result.AreaSquareMeters);
        var edit = (await _service.UpdateAreaAsync(result.Id, ValidEdit with { Name = "Minimum", HeightMeters = 2.5m })).Data!;
        Assert.Equal(5m, edit.AreaSquareMeters);
        var maximum = (await _service.CreateAreaAsync(ValidCreate with { Name = "Maximum", LengthMeters = 25m,
            WidthMeters = 12m, HeightMeters = 5m }, _owner.Id)).Data!;
        Assert.Equal(300m, maximum.AreaSquareMeters);
        var expanded = (await _service.UpdateAreaAsync(result.Id,
            ValidEdit with { Name = "Expanded", LengthMeters = 25m, WidthMeters = 12m, HeightMeters = 5m })).Data!;
        Assert.Equal(300m, expanded.AreaSquareMeters);
        Assert.Equal(5m, expanded.HeightMeters);
    }

    [Theory]
    [InlineData(2499, 5000, 3000, "Chiều dài", "2,5 m")]
    [InlineData(6000, 1999, 3000, "Chiều rộng", "2 m")]
    [InlineData(6000, 5000, 2499, "Chiều cao", "2,5 m")]
    [InlineData(25001, 5000, 3000, "Chiều dài", "25 m")]
    [InlineData(6000, 12001, 3000, "Chiều rộng", "12 m")]
    [InlineData(6000, 5000, 5001, "Chiều cao", "5 m")]
    public async Task OneMillimeterOutsideRangeIsRejectedOnCreateAndEdit(
        int lengthMm, int widthMm, int heightMm, string field, string limit)
    {
        var length = lengthMm / 1000m;
        var width = widthMm / 1000m;
        var height = heightMm / 1000m;
        var createError = await Assert.ThrowsAsync<AppException>(() => _service.CreateAreaAsync(
            ValidCreate with { Name = "Small", LengthMeters = length, WidthMeters = width, HeightMeters = height }, _owner.Id));
        Assert.Equal(400, createError.StatusCode);
        Assert.Contains(field, createError.Message);
        Assert.Contains(limit, createError.Message);
        Assert.Empty(_db.FarmingAreas);

        var area = (await _service.CreateAreaAsync(ValidCreate with { Name = "Original", LengthMeters = 6,
            WidthMeters = 5, HeightMeters = 3 }, _owner.Id)).Data!;
        var editError = await Assert.ThrowsAsync<AppException>(() => _service.UpdateAreaAsync(area.Id,
            ValidEdit with { Name = "Changed", LengthMeters = length, WidthMeters = width, HeightMeters = height }));
        Assert.Equal(400, editError.StatusCode);
        Assert.Equal(createError.Message, editError.Message);
        var saved = await _db.FarmingAreas.SingleAsync();
        Assert.Equal("Original", saved.Name);
        Assert.Equal(30m, saved.AreaSquareMeters);
        Assert.Equal(3m, saved.HeightMeters);
    }

    [Fact]
    public async Task RejectsIncompleteNonPositiveAndOutOfPrecisionMeasurements()
    {
        foreach (var invalid in new decimal?[] { null, -1, 0, 2.0001m, 100000 })
        {
            var error = await Assert.ThrowsAsync<AppException>(() => _service.CreateAreaAsync(
                ValidCreate with { Name = "Invalid", LengthMeters = 5, WidthMeters = invalid, HeightMeters = 3 }, _owner.Id));
            Assert.Equal(400, error.StatusCode);
        }
        Assert.Empty(_db.FarmingAreas);
    }

    [Fact]
    public void AdministrativeCatalogCoversEveryCommuneExactlyOnce()
    {
        var regions = VietnamAddressCatalog.Regions;
        var subRegions = regions.SelectMany(r => r.SubRegions).ToArray();
        var provinces = subRegions.SelectMany(s => s.Provinces).ToArray();
        var communes = provinces.SelectMany(p => p.Communes).ToArray();
        Assert.Equal(3, regions.Count);
        Assert.Equal(6, subRegions.Length);
        Assert.Equal(34, provinces.Length);
        Assert.Equal(3321, communes.Length);
        Assert.Equal(3321, communes.Select(c => c.Code).Distinct().Count());
        Assert.All(communes, c => Assert.Matches("^[0-9]{5}$", c.Code));
        Assert.Equal(13, communes.Count(c => c.Type == "Đặc khu"));
    }

    [Fact]
    public async Task AreaRestoresAddressFromCommuneCodeAndKeepsDetailSeparate()
    {
        var area = (await _service.CreateAreaAsync(new("A", LengthMeters: 6, WidthMeters: 5, HeightMeters: 3,
            Location: "Nhà 1", Address: "  12 đường A  ", RegionCode: "NORTH", SubRegionCode: "RED_RIVER_DELTA",
            ProvinceCode: "01", CommuneCode: "00004"), _owner.Id)).Data!;
        _db.ChangeTracker.Clear();
        var listed = Assert.Single((await _service.GetAreasAsync(new(IsActive: true))).Data!.Items);
        Assert.Equal(("NORTH", "RED_RIVER_DELTA", "01", "00004"),
            (listed.RegionCode, listed.SubRegionCode, listed.ProvinceCode, listed.CommuneCode));
        Assert.Equal("12 đường A", listed.Address);
        Assert.Equal("Nhà 1", listed.Location);
        await _service.UpdateAreaAsync(area.Id, new("A", RegionCode: "SOUTH", SubRegionCode: "MEKONG_RIVER_DELTA",
            ProvinceCode: "91", CommuneCode: "31078", Address: "  Ấp 2  "));
        _db.ChangeTracker.Clear();
        var missing = await Assert.ThrowsAsync<AppException>(() => _service.UpdateAreaAsync(area.Id, new("B")));
        Assert.Equal(400, missing.StatusCode);
        var clear = await Assert.ThrowsAsync<AppException>(() => _service.UpdateAreaAsync(area.Id,
            new("B", RegionCode: "", SubRegionCode: "", ProvinceCode: "", CommuneCode: "", Address: "")));
        Assert.Equal(400, clear.StatusCode);
        var saved = (await _service.GetAreaByIdAsync(area.Id)).Data!;
        Assert.Equal(("SOUTH", "MEKONG_RIVER_DELTA", "91", "31078"),
            (saved.RegionCode, saved.SubRegionCode, saved.ProvinceCode, saved.CommuneCode));
        Assert.Equal("Đồng bằng sông Cửu Long", saved.Region);
        Assert.Equal("Ấp 2", saved.Address);
        Assert.Equal("Nhà 1", saved.Location);
        Assert.Equal("A", saved.Name);
    }

    [Theory]
    [InlineData("SOUTH", "RED_RIVER_DELTA", "01", "00004")]
    [InlineData("NORTH", "MEKONG_RIVER_DELTA", "01", "00004")]
    [InlineData("NORTH", "RED_RIVER_DELTA", "96", "00004")]
    [InlineData("NORTH", "RED_RIVER_DELTA", "01", "99999")]
    [InlineData(null, null, null, null)]
    [InlineData("", "", "", "")]
    [InlineData("  ", "RED_RIVER_DELTA", "01", "00004")]
    [InlineData("NORTH", null, "01", "00004")]
    [InlineData("NORTH", "RED_RIVER_DELTA", null, "00004")]
    [InlineData("NORTH", "RED_RIVER_DELTA", "01", null)]
    public async Task RejectsInvalidAddressWithoutChangingLegacyFields(string? region, string? subRegion, string? province, string? commune)
    {
        var createError = await Assert.ThrowsAsync<AppException>(() => _service.CreateAreaAsync(new("A",
            LengthMeters: 6, WidthMeters: 5, HeightMeters: 3, Address: "12 đường A", RegionCode: region, SubRegionCode: subRegion,
            ProvinceCode: province, CommuneCode: commune), _owner.Id));
        Assert.Equal(400, createError.StatusCode);
        Assert.Empty(_db.FarmingAreas);
        var legacy = new FarmingArea { Code = "AREA-A01", Name = "A", Region = "Vùng cũ", Address = "Ấp 1" };
        legacy.Administrators.Add(_owner);
        _db.Add(legacy);
        await _db.SaveChangesAsync();
        var editError = await Assert.ThrowsAsync<AppException>(() => _service.UpdateAreaAsync(legacy.Id,
            new("Changed", RegionCode: region, SubRegionCode: subRegion, ProvinceCode: province,
                CommuneCode: commune, Address: "Khác")));
        Assert.Equal(400, editError.StatusCode);
        Assert.Equal("A", legacy.Name);
        Assert.Equal("Vùng cũ", legacy.Region);
        Assert.Equal("Ấp 1", legacy.Address);
        Assert.Null(legacy.CommuneCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\u00a0\n")]
    public async Task DetailCannotBeMissingOrWhitespaceOnCreateOrEdit(string? address)
    {
        var request = ValidCreate with { LengthMeters = 6, WidthMeters = 5, HeightMeters = 3 };
        var createError = await Assert.ThrowsAsync<AppException>(() =>
            _service.CreateAreaAsync(request with { Address = address }, _owner.Id));
        Assert.Equal(400, createError.StatusCode);
        Assert.Contains("địa chỉ chi tiết", createError.Message);
        Assert.Empty(_db.FarmingAreas);
        var area = (await _service.CreateAreaAsync(request, _owner.Id)).Data!;
        var editError = await Assert.ThrowsAsync<AppException>(() => _service.UpdateAreaAsync(area.Id,
            ValidEdit with { Address = address, WidthMeters = 7 }));
        Assert.Equal(400, editError.StatusCode);
        Assert.Equal(createError.Message, editError.Message);
        var saved = await _db.FarmingAreas.SingleAsync();
        Assert.Equal(area.Name, saved.Name);
        Assert.Equal(area.Address, saved.Address);
        Assert.Equal(area.WidthMeters, saved.WidthMeters);
    }

    [Fact]
    public async Task StatusOnlyCannotEditOrClearLegacyDetails()
    {
        var area = new FarmingArea { Code = "AREA-A01", Name = "A", Address = "Ấp 1" };
        area.Administrators.Add(_owner);
        _db.Add(area);
        await _db.SaveChangesAsync();
        var closed = (await _service.UpdateAreaAsync(area.Id, new("Changed", Address: "",
            StatusOnly: true, Status: "Closed"))).Data!;
        Assert.Equal("Closed", closed.Status);
        Assert.Equal("A", closed.Name);
        Assert.Equal("Ấp 1", closed.Address);
        Assert.Null(closed.CommuneCode);
    }

    [Fact]
    public void AddressEndpointReturnsTheHierarchyUsedByTheAreaForm()
    {
        var controller = new CrabSenseBE.Api.Controllers.FarmingAreasController(_service);
        var result = Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(controller.GetAdministrativeUnits());
        var json = System.Text.Json.JsonSerializer.SerializeToElement(result.Value,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.True(json.GetProperty("success").GetBoolean());
        var north = json.GetProperty("data").EnumerateArray().Single(item => item.GetProperty("code").GetString() == "NORTH");
        var delta = north.GetProperty("sub_regions").EnumerateArray().Single(item => item.GetProperty("code").GetString() == "RED_RIVER_DELTA");
        var hanoi = delta.GetProperty("provinces").EnumerateArray().Single(item => item.GetProperty("code").GetString() == "01");
        var ward = hanoi.GetProperty("communes").EnumerateArray().Single(item => item.GetProperty("code").GetString() == "00004");
        Assert.Equal("Phường Ba Đình", ward.GetProperty("name").GetString());
    }

    [Fact]
    public async Task AutomaticLookupPersistsCoordinatesHonorsPinAndClearsOldPointOnMiss()
    {
        _geocoder.Setup(x => x.LookupAsync("12 đường A", "Phường Ba Đình", "Thành phố Hà Nội", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AreaGeocodeResult("ok", new AreaPoint(21.04, 105.82)));
        var req = ValidCreate with { LengthMeters = 6, WidthMeters = 5, HeightMeters = 3 };
        var created = (await _service.CreateAreaAsync(req, _owner.Id)).Data!;
        _db.ChangeTracker.Clear();
        var fromList = Assert.Single((await _service.GetAreasAsync(new())).Data!.Items);
        Assert.Equal(21.04, fromList.Latitude);
        Assert.Equal(105.82, fromList.Longitude);
        Assert.Equal("Phường Ba Đình", fromList.CommuneName);
        Assert.Equal("Thành phố Hà Nội", fromList.ProvinceName);
        await _service.UpdateAreaAsync(created.Id, ValidEdit);
        var manual = ValidEdit with { Latitude = 21.045, Longitude = 105.824 };
        await _service.UpdateAreaAsync(created.Id, manual);
        _db.ChangeTracker.Clear();
        var retained = (await _service.UpdateAreaAsync(created.Id, ValidEdit with { Name = "B2" })).Data!;
        Assert.Equal(manual.Latitude, retained.Latitude);
        Assert.Equal(manual.Longitude, retained.Longitude);
        Assert.Single(_geocoder.Invocations);

        _geocoder.Setup(x => x.LookupAsync("45 đường B", "Phường Ba Đình", "Thành phố Hà Nội", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AreaGeocodeResult("ok", new AreaPoint(21.05, 105.84)));
        var moved = (await _service.UpdateAreaAsync(created.Id, ValidEdit with { Address = "45 đường B" })).Data!;
        Assert.Equal(21.05, moved.Latitude);
        Assert.Equal(105.84, moved.Longitude);
        var unknown = (await _service.UpdateAreaAsync(created.Id, ValidEdit with { Address = "Vị trí chưa xác định" })).Data!;
        Assert.Null(unknown.Latitude);
        Assert.Null(unknown.Longitude);
        Assert.Equal(3, _geocoder.Invocations.Count);
    }

    [Fact]
    public async Task ManualPinSkipsGoongAndPartialPointIsInvalid()
    {
        var req = ValidCreate with { LengthMeters = 6, WidthMeters = 5, HeightMeters = 3, Latitude = 21.1 };
        await Assert.ThrowsAsync<AppException>(() => _service.CreateAreaAsync(req, _owner.Id));
        var created = (await _service.CreateAreaAsync(req with { Longitude = 105.7 }, _owner.Id)).Data!;
        Assert.Equal(req.Latitude, created.Latitude);
        await Assert.ThrowsAsync<AppException>(() => _service.UpdateAreaAsync(created.Id,
            ValidEdit with { Latitude = 21.3, Longitude = 205 }));
        Assert.Empty(_geocoder.Invocations);
    }

    public void Dispose() => _db.Dispose();
}

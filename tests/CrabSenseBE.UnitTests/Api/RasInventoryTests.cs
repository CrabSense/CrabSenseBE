using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using CrabSenseBE.Api.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.IoT;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using static CrabSenseBE.UnitTests.AuthorizationFixtureExtensions;

namespace CrabSenseBE.UnitTests.Api;

public sealed partial class RasInventoryTests : IAsyncLifetime
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Guid _adminId = Guid.NewGuid();
    private readonly Guid _managerId = Guid.NewGuid();
    private readonly Guid _areaId = Guid.NewGuid();
    private readonly Guid _secondArea = Guid.NewGuid();
    private readonly Guid _washPumpCatalogId = Guid.NewGuid();
    private readonly Guid _secondWashPumpCatalogId = Guid.NewGuid();
    private readonly Guid _motorCatalogId = Guid.NewGuid();
    private PermissionApiFactory _api = null!;
    private readonly IConfiguration _configuration = new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string?> { ["EdgeSync:ControlDisabled"] = "true" }).Build();
    private string Path => $"/api/areas/{_areaId}/ras-flow";

    public Task InitializeAsync()
    {
        var admin = CreateAdministrator(_adminId);
        var manager = CreateManager(_managerId, _adminId);
        var area = CreateOwnedArea(_areaId, admin);
        var repo = new UnitOfWork(_db);
        var uow = new Mock<IUnitOfWork>();
        uow.SetupAuthorizationGraph([admin, manager], [area, CreateOwnedArea(_secondArea, admin)],
            [CreateManagerAssignment(_managerId, _areaId, _adminId)], []);
        uow.SetupGet(u => u.WaterSystems).Returns(repo.WaterSystems);
        uow.SetupGet(u => u.RasComponents).Returns(repo.RasComponents);
        uow.SetupGet(u => u.WaterFlows).Returns(repo.WaterFlows);
        uow.SetupGet(u => u.RasEquipment).Returns(repo.RasEquipment);
        uow.SetupGet(u => u.RasEquipmentCatalog).Returns(repo.RasEquipmentCatalog);
        uow.SetupGet(u => u.Devices).Returns(repo.Devices);
        uow.SetupGet(u => u.FarmingRows).Returns(repo.FarmingRows);
        uow.SetupGet(u => u.DeviceMonitoringPolicies).Returns(repo.DeviceMonitoringPolicies);
        uow.SetupGet(u => u.ControllerEvents).Returns(repo.ControllerEvents);
        uow.SetupGet(u => u.Alerts).Returns(repo.Alerts);
        uow.SetupGet(u => u.CameraRails).Returns(repo.CameraRails);
        uow.SetupGet(u => u.ControllerPorts).Returns(repo.ControllerPorts);
        uow.SetupGet(u => u.Sensors).Returns(repo.Sensors);
        uow.SetupGet(u => u.WaterMeasurements).Returns(repo.WaterMeasurements);
        uow.SetupGet(u => u.OperationLogs).Returns(repo.OperationLogs);
        uow.SetupGet(u => u.EdgeCommands).Returns(repo.EdgeCommands);
        uow.SetupSerializableExecution<ApiResponse<EdgeCommandDto>>();
        uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken ct) => repo.SaveChangesAsync(ct));
        // EF's in-memory provider has no relational transactions.
        uow.Setup(u => u.ExecuteSerializableAsync(
                It.IsAny<Func<CancellationToken, Task<(FarmingArea, WaterSystem)>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<(FarmingArea, WaterSystem)>> action, CancellationToken ct) => action(ct));
        _api = PermissionApiFactory.Create(services =>
        {
            services.AddSingleton(_db);
            services.AddSingleton(uow.Object);
            services.AddSingleton(_configuration);
            services.AddScoped<IEdgeCommandService, EdgeCommandService>();
            services.AddScoped<IRasFlowService, RasFlowService>();
            services.AddSingleton(Mock.Of<IStorageService>());
            services.AddSingleton(Mock.Of<IAlertService>());
            services.AddScoped<IIotService, IotService>();
        });
        _db.RasEquipmentCatalog.AddRange(
            new RasEquipmentCatalogItem { Id = _washPumpCatalogId, Code = "WASH-PUMP-TEST", Name = "Bơm rửa", Type = "WASH_PUMP", SpeedLevels = 5 },
            new RasEquipmentCatalogItem { Id = _secondWashPumpCatalogId, Code = "WASH-PUMP-TEST-2", Name = "Bơm rửa 2", Type = "WASH_PUMP", SpeedLevels = 5 },
            new RasEquipmentCatalogItem { Id = _motorCatalogId, Code = "DRUM-MOTOR-TEST", Name = "Quay trống", Type = "DRUM_MOTOR" });
        _db.SaveChanges();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Catalog_is_platform_owned_unique_and_in_use_items_cannot_be_deleted()
    {
        const string route = "/api/ras/equipment-catalog";
        var payload = new { code = "PHYSICAL-01", name = "Bơm thử", type = "PUMP", model = "P-1",
            voltageV = 220, ratedPowerW = 100, ratedFlowLph = 1200, speedLevels = (int?)null, isActive = true };
        using var denied = await _api.SendAsync(AppRoles.FarmAdministrator, _adminId,
            HttpMethod.Post, route, JsonContent.Create(payload));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var created = await _api.SendAsync(AppRoles.SystemAdministrator, _adminId,
            HttpMethod.Post, route, JsonContent.Create(payload));
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var item = Assert.Single(_db.RasEquipmentCatalog.Where(x => x.Code == "PHYSICAL-01"));
        using var duplicate = await _api.SendAsync(AppRoles.SystemAdministrator, _adminId,
            HttpMethod.Post, route, JsonContent.Create(payload));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        _db.RasEquipment.Add(new RasEquipment { RasComponentId = Guid.NewGuid(), CatalogItemId = item.Id,
            Code = "PLACED-01", Name = "Bơm thử", Type = "PUMP" });
        await _db.SaveChangesAsync();
        using var inUse = await _api.SendAsync(AppRoles.SystemAdministrator, _adminId,
            HttpMethod.Delete, route + "/" + item.Id);
        Assert.Equal(HttpStatusCode.Conflict, inUse.StatusCode);
    }

    public async Task DisposeAsync()
    {
        await _api.DisposeAsync();
        await _db.DisposeAsync();
    }

    private async Task<RasFlowDiagramDto?> Send(HttpMethod method, string route = "", object? body = null,
        HttpStatusCode expected = HttpStatusCode.OK)
    {
        _db.ChangeTracker.Clear();
        var role = route is "/controller" or "/controllers" or "/wiring" ? AppRoles.SystemAdministrator : AppRoles.FarmAdministrator;
        using var response = await _api.SendAsync(role, _adminId, method, Path + route,
            body is null ? null : JsonContent.Create(body));
        Assert.True(response.StatusCode == expected, $"{method} {route} {response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return response.IsSuccessStatusCode
            ? (await response.Content.ReadFromJsonAsync<ApiResponse<RasFlowDiagramDto>>())!.Data : null;
    }

    [Fact]
    public async Task Template_is_opt_in_closed_and_cannot_overwrite_a_system()
    {
        var empty = (await Send(HttpMethod.Get))!;
        Assert.Empty(empty.Nodes);
        Assert.Empty(_db.WaterSystems);
        Assert.Equal(8, empty.SimulationTemplate.Nodes.Count);
        var created = (await Send(HttpMethod.Post, "/template"))!;
        Assert.Equal(8, created.Nodes.Count);
        Assert.Equal(8, created.Flows.Count);
        Assert.Equal(13, created.Nodes.Sum(n => n.Equipment.Count));
        Assert.Equal(0, created.OnlineCount);
        Assert.All(created.Nodes, n =>
        {
            Assert.False(n.HasRelay);
            Assert.Null(n.IsOn);
            Assert.Null(n.RelayDeviceId);
            Assert.All(n.Equipment, e => Assert.Equal(n.Id, e.RasComponentId));
        });
        await Send(HttpMethod.Post, "/template", expected: HttpStatusCode.Conflict);
        var saved = (await Send(HttpMethod.Get))!;
        Assert.Equal(created.Nodes.Select(n => n.Id), saved.Nodes.Select(n => n.Id));
        Assert.Equal(13, _db.RasEquipment.Count());
        foreach (var link in saved.SimulationTemplate.Flows)
            Assert.Contains(saved.Flows, flow =>
                flow.FromComponentId == saved.Nodes.Single(n => n.NodeCode == link.From).Id &&
                flow.ToComponentId == saved.Nodes.Single(n => n.NodeCode == link.To).Id);
    }

    [Fact]
    public async Task Manual_component_and_equipment_stay_scoped_after_reloading()
    {
        var first = (await Send(HttpMethod.Post, "/nodes",
            new { nodeCode = "drum", displayLabel = "Trống lọc" }))!;
        var drum = Assert.Single(first.Nodes);
        Assert.Empty(drum.Equipment);
        Assert.Empty(first.Flows);
        await Send(HttpMethod.Post, "/template", expected: HttpStatusCode.Conflict);
        var other = (await Send(HttpMethod.Post, "/nodes",
            new { nodeCode = "bio", displayLabel = "Bể vi sinh", capacity = 200 }))!.Nodes.Last();
        var route = $"/nodes/{drum.Id}/equipment";
        var spec = new { code = " bom01 ", name = "Bơm rửa", type = "WASH_PUMP", speedLevels = 5, catalogItemId = _washPumpCatalogId };
        var result = (await Send(HttpMethod.Post, route, spec))!;
        var item = Assert.Single(result.Nodes.First().Equipment);
        Assert.Equal("BOM01", item.Code);
        Assert.Equal(5, item.SpeedLevels);
        await Send(HttpMethod.Post, route, new { code = "BOM01", name = "Bơm", type = "PUMP", catalogItemId = _washPumpCatalogId }, HttpStatusCode.Conflict);
        await Send(HttpMethod.Post, route, new { code = "MA", name = "Van", type = "VALVE", speedLevels = 5 }, HttpStatusCode.BadRequest);
        await Send(HttpMethod.Post, route, new { code = "M", name = "Quay trống", type = "DRUM_MOTOR", catalogItemId = _motorCatalogId });
        await Send(HttpMethod.Put, route + "/" + item.Id, spec with { name = "Đã sửa" });
        await Send(HttpMethod.Post, $"/nodes/{other.Id}/equipment", spec, HttpStatusCode.Conflict);
        await Send(HttpMethod.Post, $"/nodes/{other.Id}/equipment", spec with { catalogItemId = _secondWashPumpCatalogId });
        await Send(HttpMethod.Delete, $"/nodes/{other.Id}/equipment/{item.Id}", expected: HttpStatusCode.NotFound);
        await Send(HttpMethod.Post, $"/nodes/{Guid.NewGuid()}/equipment", spec, HttpStatusCode.NotFound);
        using var wrongArea = await _api.SendAsync(AppRoles.FarmAdministrator, _adminId,
            HttpMethod.Post, $"/api/areas/{Guid.NewGuid()}/ras-flow/template");
        Assert.Equal(HttpStatusCode.Forbidden, wrongArea.StatusCode);
        var loaded = (await Send(HttpMethod.Get))!;
        Assert.Equal(2, loaded.Nodes.First().Equipment.Count);
        Assert.Equal("Đã sửa", loaded.Nodes.First().Equipment.Single(e => e.Id == item.Id).Name);
        var removed = (await Send(HttpMethod.Delete, route + "/" + item.Id))!;
        Assert.Single(removed.Nodes.First().Equipment);
        Assert.Single(removed.Nodes.Last().Equipment);
        Assert.Empty(removed.Flows);
    }

    private static SetRasControllerRequest Binding(RasFlowDiagramDto diagram, Guid? controller)
        => new(controller, diagram.Nodes.SelectMany(n => n.Equipment)
            .Where(e => e.ControllerGroup is not null)
            .Select(e => new RasEquipmentBinding(e.Id, e.ControllerDeviceId,
                ExpectedObservationPortId: e.ObservationPortId,
                ExpectedObservationConfigVersion: e.ObservationConfigVersion)).ToList());

    [Fact]
    public async Task Physical_wiring_links_one_board_individual_ssr_and_two_float_inputs()
    {
        var board = new Device { DeviceCode = "RAS-WIRING", FarmingAreaId = _areaId,
            EdgeState = "Approved", Status = DeviceStatus.Online, CapabilityVersion = 4 };
        var output = new ControllerPort { DeviceId = board.Id, PortCode = "SSR-1", PortType = "DIGITAL_OUTPUT",
            Channel = 1, ConfigVersion = 4, IsPresent = true, CommissioningStatus = "Verified" };
        var bottom = new ControllerPort { DeviceId = board.Id, PortCode = "FLOAT-1", PortType = "DIGITAL_INPUT",
            Channel = 1, ConfigVersion = 4, IsPresent = true };
        var top = new ControllerPort { DeviceId = board.Id, PortCode = "FLOAT-2", PortType = "DIGITAL_INPUT",
            Channel = 2, ConfigVersion = 4, IsPresent = true };
        var catalog = new RasEquipmentCatalogItem { Code = "PHYSICAL-PUMP", Name = "Bơm nguồn",
            Type = "PUMP", IsActive = true };
        _db.Devices.Add(board);
        _db.ControllerPorts.AddRange(output, bottom, top);
        _db.RasEquipmentCatalog.Add(catalog);
        await _db.SaveChangesAsync();
        var diagram = (await Send(HttpMethod.Post, "/template"))!;
        var source = diagram.Nodes.Single(n => n.Type == "SOURCE_TANK");
        var pump = Assert.Single(source.Equipment);
        diagram = (await Send(HttpMethod.Put, $"/nodes/{source.Id}/equipment/{pump.Id}",
            new RasEquipmentSpec(pump.Code, pump.Name, pump.Type, CatalogItemId: catalog.Id)))!;
        source = diagram.Nodes.Single(n => n.Id == source.Id);
        var wiring = new SetRasWiringRequest(board.Id, null,
            diagram.Nodes.SelectMany(n => n.Equipment).Select(e =>
                new RasEquipmentWiring(e.Id, e.Id == pump.Id ? output.Id : null, null)).ToArray(),
            diagram.Nodes.Select(n => new RasTankFloatWiring(n.Id,
                    n.Id == source.Id ? bottom.Id : null, n.Id == source.Id ? top.Id : null,
                    null, null)).ToArray());
        using var denied = await _api.SendAsync(AppRoles.FarmAdministrator, _adminId,
            HttpMethod.Put, Path + "/wiring", JsonContent.Create(wiring));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var saved = (await Send(HttpMethod.Put, "/wiring", wiring))!;
        Assert.Equal(board.Id, saved.ControllerDeviceId);
        Assert.Equal(output.Id, saved.Nodes.SelectMany(n => n.Equipment).Single(e => e.Id == pump.Id).ControlPortId);
        Assert.Equal(bottom.Id, saved.Nodes.Single(n => n.Id == source.Id).BottomFloatPortId);
        Assert.Equal(top.Id, saved.Nodes.Single(n => n.Id == source.Id).TopFloatPortId);
        Assert.Equal("Pending", _db.ControllerPorts.Single(p => p.Id == output.Id).CommissioningStatus);
        using var picker = await _api.SendAsync(AppRoles.SystemAdministrator, _adminId,
            HttpMethod.Get, Path + "/controllers");
        var boards = (await picker.Content.ReadFromJsonAsync<ApiResponse<RasControllerDto[]>>())!.Data!;
        Assert.Equal(2, Assert.Single(boards).Inputs!.Count);
        var floatSensor = new Sensor { DeviceId = board.Id, ControllerPortId = bottom.Id,
            WaterSystemId = saved.WaterSystemId, RasComponentId = source.Id,
            SensorCode = "FLOAT-1", SensorType = "Float", IsActive = true };
        _db.Sensors.Add(floatSensor);
        // A stable float remains known even when its latest sample is older than
        // the live UI polling window; the timestamp still identifies its age.
        _db.WaterMeasurements.Add(new WaterMeasurement { SensorId = floatSensor.Id,
            WaterSystemId = saved.WaterSystemId, Value = 1, MeasuredAt = DateTime.UtcNow.AddMinutes(-2) });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        using var livePicker = await _api.SendAsync(AppRoles.SystemAdministrator, _adminId,
            HttpMethod.Get, Path + "/controllers");
        var liveBoard = Assert.Single((await livePicker.Content.ReadFromJsonAsync<ApiResponse<RasControllerDto[]>>())!.Data!);
        Assert.True(liveBoard.Inputs!.Single(i => i.Id == bottom.Id).ReportedOn);
        var stale = wiring with { ExpectedControllerDeviceId = null };
        await Send(HttpMethod.Put, "/wiring", stale, HttpStatusCode.Conflict);
        var duplicate = wiring with { ExpectedControllerDeviceId = board.Id,
            Equipment = wiring.Equipment.Select(e => e with { PortId = output.Id,
                ExpectedPortId = e.EquipmentId == pump.Id ? output.Id : null }).ToArray() };
        await Send(HttpMethod.Put, "/wiring", duplicate, HttpStatusCode.BadRequest);
        var duplicateFloats = wiring with { ExpectedControllerDeviceId = board.Id,
            Equipment = wiring.Equipment.Select(e => e with { ExpectedPortId = e.EquipmentId == pump.Id ? output.Id : null }).ToArray(),
            Tanks = wiring.Tanks.Select(t => t.ComponentId == source.Id ? t with {
                TopPortId = bottom.Id, ExpectedBottomPortId = bottom.Id, ExpectedTopPortId = top.Id
            } : t).ToArray() };
        await Send(HttpMethod.Put, "/wiring", duplicateFloats, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Controller_observations_are_scoped_current_and_shared_only_inside_one_drum()
    {
        const string testKey = "test-ras-observer";
        var board = new Device { DeviceCode = "RAS", FarmingAreaId = _areaId, EdgeState = "Online",
            Status = DeviceStatus.Online, CredentialHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(testKey))) };
        var other = new Device { DeviceCode = "OTHER", FarmingAreaId = _secondArea, CapabilityVersion = 7 };
        _db.Devices.AddRange(board, other);
        _db.ControllerPorts.Add(new ControllerPort { DeviceId = other.Id, Channel = 6, PortType = "DIGITAL_OUTPUT",
            PortCode = "OUT-6", IsPresent = true, ConfigVersion = 7 });
        await _db.SaveChangesAsync();

        // Use the same Edge V2 discovery and report handlers as the Kiosk. No relay bindings.
        var edge = new ControllerPortsController(new UnitOfWork(_db), new ConfigurationBuilder().Build(), Mock.Of<ICurrentUserService>())
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        edge.Request.Headers["X-Device-Key"] = testKey;
        edge.Request.Headers["X-Edge-Protocol"] = "2";
        var channels = Enumerable.Range(1, 5).ToArray();
        ControllerManifest Manifest(int revision) => new(board.DeviceCode, "ESP32-V1", "RC2", revision,
            channels.Select(ch => new PortManifestItem($"OUT_{ch}", "DIGITAL_OUTPUT", ch, ch + 10, ActiveLevel: "HIGH")).ToArray());
        Assert.IsType<OkObjectResult>(await edge.Discover(Manifest(7), default));
        var outputs = _db.ControllerPorts.OrderBy(p => p.Channel).ToArray();
        var diagram = (await Send(HttpMethod.Post, "/template"))!;
        var statusPath = Path + "/equipment-status?waterSystemId=" + diagram.WaterSystemId;
        async Task<Dictionary<Guid, RasMachineState>> Status()
        {
            _db.ChangeTracker.Clear();
            using var response = await _api.SendAsync(AppRoles.FarmAdministrator, _adminId, HttpMethod.Get, statusPath);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            var dto = (await response.Content.ReadFromJsonAsync<ApiResponse<RasEquipmentStatusDto>>())!.Data!;
            Assert.Equal(_areaId, dto.AreaId);
            Assert.Equal(diagram.WaterSystemId, dto.WaterSystemId);
            return dto.Equipment.ToDictionary(e => e.EquipmentId);
        }

        using var picker = await _api.SendAsync(AppRoles.SystemAdministrator, _adminId, HttpMethod.Get, Path + "/controllers");
        var boards = (await picker.Content.ReadFromJsonAsync<ApiResponse<RasControllerDto[]>>())!.Data!;
        Assert.Equal(5, Assert.Single(boards).Outputs!.Count);
        using var managerPicker = await _api.SendAsync(AppRoles.FarmManager, _managerId,
            HttpMethod.Get, Path + "/controllers");
        Assert.Equal(HttpStatusCode.OK, managerPicker.StatusCode);
        using var staffPicker = await _api.SendAsync(AppRoles.FarmStaff, _managerId,
            HttpMethod.Get, Path + "/controllers");
        Assert.Equal(HttpStatusCode.Forbidden, staffPicker.StatusCode);
        Assert.Empty(await Status());
        var linked = (await Send(HttpMethod.Put, "/controller", Binding(diagram, board.Id)))!;
        Assert.All((await Status()).Values, row => Assert.Equal("unmapped", row.State));
        var machines = linked.Nodes.SelectMany(n => n.Equipment).Where(e => e.ControllerGroup is not null).ToList();
        var groups = new[] { "SOURCE_PUMP", "SETTLING_PUMP", "AERATION", "SKIMMER", "DRUM" };
        var link = new SetRasControllerRequest(board.Id, machines.Select(e =>
            new RasEquipmentBinding(e.Id, board.Id, outputs[Array.IndexOf(groups, e.ControllerGroup!)].Id, 7)).ToArray());
        Guid Machine(string group) => machines.First(e => e.ControllerGroup == group).Id;
        SetRasControllerRequest Alter(string group, Guid port, int version = 7) => link with
        {
            Equipment = link.Equipment.Select(e => e.EquipmentId == Machine(group)
                ? e with { ObservationPortId = port, ObservationConfigVersion = version } : e).ToList()
        };
        await Send(HttpMethod.Put, "/controller", Alter("AERATION", outputs[0].Id), HttpStatusCode.BadRequest);
        await Send(HttpMethod.Put, "/controller", Alter("DRUM", outputs[2].Id), HttpStatusCode.BadRequest);
        await Send(HttpMethod.Put, "/controller", Alter("SKIMMER", outputs[5].Id), HttpStatusCode.Conflict);
        await Send(HttpMethod.Put, "/controller", Alter("SKIMMER", outputs[3].Id, 6), HttpStatusCode.Conflict);
        var saved = (await Send(HttpMethod.Put, "/controller", link))!;
        await Send(HttpMethod.Put, "/controller", link, HttpStatusCode.Conflict);
        Assert.All((await Status()).Values, row => Assert.Equal("unknown", row.State));
        var report = channels.Select(ch => new ControllerPortsController.RelayObservation(ch, ch % 2 == 1)).ToArray();
        Assert.IsType<OkObjectResult>(await edge.Observe(board.DeviceCode, new(7, report), default));
        var live = await Status();
        Assert.Equal(6, live.Count);
        Assert.All(live.Values, r => Assert.True(r.ValidForMs > 0));
        Assert.Equal("on", live[Machine("SOURCE_PUMP")].State);
        Assert.Equal("off", live[Machine("SETTLING_PUMP")].State);
        Assert.Equal("on", live[Machine("AERATION")].State);
        Assert.Equal("off", live[Machine("SKIMMER")].State);
        var drum = machines.Where(e => e.ControllerGroup == "DRUM").ToArray();
        Assert.Equal(2, drum.Length);
        Assert.All(drum, e => Assert.Equal("on", live[e.Id].State));

        var ports = _db.ControllerPorts.OrderBy(p => p.Channel).ToList();
        ports[0].LastReportedAt = DateTime.UtcNow.AddMinutes(-10);
        ports[1].ReportedOn = null;
        ports[2].LastReportedAt = DateTime.UtcNow.AddMinutes(10);
        ports[3].ConfigVersion++;
        ports[4].ReportedOn = false;
        await _db.SaveChangesAsync();
        live = await Status();
        Assert.Equal("stale", live[Machine("SOURCE_PUMP")].State);
        Assert.Equal("unknown", live[Machine("SETTLING_PUMP")].State);
        Assert.Equal("unknown", live[Machine("AERATION")].State);
        Assert.Equal("config_changed", live[Machine("SKIMMER")].State);
        Assert.All(drum, e => Assert.Equal("off", live[e.Id].State));
        _db.Devices.Single(d => d.Id == board.Id).Status = DeviceStatus.Offline;
        await _db.SaveChangesAsync();
        Assert.Equal("offline", (await Status())[Machine("DRUM")].State);
        Assert.IsType<OkObjectResult>(await edge.Discover(Manifest(8), default));
        Assert.IsType<OkObjectResult>(await edge.Observe(board.DeviceCode, new(8, report), default));
        Assert.All((await Status()).Values, row => Assert.Equal("config_changed", row.State));
        using var wrongArea = await _api.SendAsync(AppRoles.FarmAdministrator, _adminId, HttpMethod.Get,
            $"/api/areas/{_secondArea}/ras-flow/equipment-status?waterSystemId={diagram.WaterSystemId}");
        Assert.Equal(HttpStatusCode.NotFound, wrongArea.StatusCode);
        await Send(HttpMethod.Put, "/controller", Binding(saved, null));
        Assert.Empty(await Status());
        Assert.All(_db.RasEquipment, e => { Assert.Null(e.ObservationPortId); Assert.Null(e.ObservationConfigVersion); });
        Assert.All(_db.RasComponents, c => Assert.Null(c.ControllerPortId));
        Assert.Empty(_db.EdgeCommands);
    }

    [Fact]
    public async Task Board_and_water_system_cannot_be_separated_by_an_area_transfer_while_linked()
    {
        var board = new Device { FarmingAreaId = _areaId, DeviceCode = "RAS-A" };
        _db.Devices.Add(board);
        await _db.SaveChangesAsync();
        var diagram = (await Send(HttpMethod.Post, "/template"))!;
        var linked = (await Send(HttpMethod.Put, "/controller", Binding(diagram, board.Id)))!;

        var iot = new IotService(new UnitOfWork(_db), Mock.Of<IStorageService>(), Mock.Of<IAlertService>(),
            Mock.Of<IRasFlowService>(), Microsoft.Extensions.Logging.Abstractions.NullLogger<IotService>.Instance);
        var change = new UpdateDeviceRequest(null, null, null, null, null, null, FarmingAreaId: _secondArea);
        Assert.Equal(409, (await Assert.ThrowsAsync<AppException>(() => iot.UpdateDeviceAsync(board.Id, change))).StatusCode);
        Assert.Equal(409, (await Assert.ThrowsAsync<AppException>(() => iot.DeleteDeviceAsync(board.Id))).StatusCode);
        var route = $"/api/water-systems/{diagram.WaterSystemId}";
        using var blocked = await _api.SendAsync(AppRoles.FarmAdministrator, _adminId, HttpMethod.Put, route,
            JsonContent.Create(new { farmingAreaId = _secondArea }));
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        await Send(HttpMethod.Put, "/controller", Binding(linked, null));
        using var allowed = await _api.SendAsync(AppRoles.FarmAdministrator, _adminId, HttpMethod.Put, route,
            JsonContent.Create(new { farmingAreaId = _secondArea }));
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Equal(_secondArea, _db.WaterSystems.Single().FarmingAreaId);
        Assert.Equal(_areaId, _db.Devices.Single().FarmingAreaId);
    }

    [Fact]
    public async Task One_controller_covers_five_groups_and_both_drum_machines_without_actuating_or_binding_valves()
    {
        var first = new Device { FarmingAreaId = _areaId, DeviceCode = "RAS-01", EdgeState = "Offline" };
        var second = new Device { FarmingAreaId = _areaId, DeviceCode = "RAS-02", CapabilityVersion = 2 };
        _db.Devices.AddRange(first, second);
        _db.ControllerPorts.Add(new ControllerPort
        {
            DeviceId = second.Id, PortCode = "DO1", PortType = "DIGITAL_OUTPUT",
            ConfigVersion = 2, Channel = 1, IsPresent = true
        });
        await _db.SaveChangesAsync();

        var initial = (await Send(HttpMethod.Post, "/template"))!;
        var link = Binding(initial, first.Id);
        Assert.Equal(6, link.Equipment.Count);
        var saved = (await Send(HttpMethod.Put, "/controller", link))!;
        var machines = saved.Nodes.SelectMany(n => n.Equipment).Where(e => e.Controller != null).ToArray();
        Assert.Equal(5, machines.Select(e => e.ControllerGroup).Distinct().Count());
        Assert.Equal(2, machines.Count(e => e.ControllerGroup == "DRUM"));
        Assert.Equal(new[] { "AIR_PUMP", "DRUM_MOTOR", "PUMP", "PUMP", "SKIMMER_PUMP", "WASH_PUMP" },
            machines.Select(e => e.Type).OrderBy(t => t));
        Assert.All(machines, e => Assert.Equal(first.DeviceCode, e.Controller!.DeviceCode));
        Assert.Equal(7, _db.RasEquipment.Count(e => e.ControllerDeviceId == null));
        Assert.All(saved.Nodes, node => { Assert.False(node.HasRelay); Assert.Null(node.RelayDeviceId); });

        await Send(HttpMethod.Put, "/controller", Binding(initial, second.Id), HttpStatusCode.Conflict);
        var loaded = (await Send(HttpMethod.Get))!;
        var pump = loaded.Nodes.SelectMany(n => n.Equipment).Single(e => e.ControllerGroup == "SOURCE_PUMP");
        await Send(HttpMethod.Put, $"/nodes/{pump.RasComponentId}/equipment/{pump.Id}",
            new { pump.Code, pump.Type, name = "Bơm chính", speedLevels = 5 });
        Assert.Equal(6, _db.RasEquipment.Count(e => e.ControllerDeviceId == first.Id));
        var moved = (await Send(HttpMethod.Put, "/controller", Binding(loaded, second.Id)))!;
        Assert.Equal(6, _db.RasEquipment.Count(e => e.ControllerDeviceId == second.Id));
        Assert.Null(_db.ControllerPorts.Single().ReportedOn);
        await Send(HttpMethod.Put, "/controller", new { equipment = Binding(moved, null).Equipment }, HttpStatusCode.BadRequest);
        Assert.Equal(6, _db.RasEquipment.Count(e => e.ControllerDeviceId == second.Id));

        _db.Devices.Single(d => d.Id == second.Id).EdgeState = "Revoked";
        await _db.SaveChangesAsync();
        var revoked = (await Send(HttpMethod.Get))!;
        Assert.All(revoked.Nodes.SelectMany(n => n.Equipment), e => Assert.Null(e.Controller));
        await Send(HttpMethod.Put, "/controller", Binding(revoked, null));
        Assert.All(_db.RasEquipment, e => Assert.Null(e.ControllerDeviceId));
        Assert.Equal(3, _db.OperationLogs.Count(l => l.Action == "SetSharedRasController" && l.UserId == _adminId));
        Assert.Empty(_db.EdgeCommands);
    }

    [Fact]
    public async Task Reclassifying_a_machine_as_a_valve_does_not_unbind_the_rest_of_the_system()
    {
        var board = new Device { FarmingAreaId = _areaId, DeviceCode = "RAS-03" };
        _db.Devices.Add(board);
        await _db.SaveChangesAsync();
        var diagram = (await Send(HttpMethod.Post, "/template"))!;
        var linked = (await Send(HttpMethod.Put, "/controller", Binding(diagram, board.Id)))!;
        var pump = linked.Nodes.SelectMany(n => n.Equipment).Single(e => e.ControllerGroup == "SOURCE_PUMP");
        var route = $"/nodes/{pump.RasComponentId}/equipment/{pump.Id}";
        await Send(HttpMethod.Put, route, new { pump.Code, type = "VALVE", name = "Van" });
        Assert.Null(_db.RasEquipment.Single(e => e.Id == pump.Id).ControllerDeviceId);
        Assert.Equal(5, _db.RasEquipment.Count(e => e.ControllerDeviceId == board.Id));
        await Send(HttpMethod.Put, "/controller", Binding(linked, null), HttpStatusCode.Conflict);
        var edited = (await Send(HttpMethod.Put, route, new { pump.Code, pump.Type, pump.Name }))!;
        Assert.Equal(5, _db.RasEquipment.Count(e => e.ControllerDeviceId == board.Id));
        await Send(HttpMethod.Put, "/controller", Binding(edited, board.Id));
        Assert.Equal(6, _db.RasEquipment.Count(e => e.ControllerDeviceId == board.Id));
        Assert.Empty(_db.EdgeCommands);
    }

    [Fact]
    public async Task Shared_controller_is_scoped_to_approved_area_boards_and_exact_machine_list()
    {
        Device Board(string code) => new() { DeviceCode = code, FarmingAreaId = _areaId };
        var valid = Board("RAS-01");
        valid.ApiKey = "private-key";
        valid.PendingSecret = "private-secret";
        var foreign = Board("OTHER");
        foreign.FarmingAreaId = Guid.NewGuid();
        var camera = Board("CAM");
        camera.StreamUrl = "rtsp://camera.invalid";
        var revoked = Board("REVOKED");
        revoked.EdgeState = "Revoked";
        var pending = Board("PENDING");
        pending.EdgeState = "Pending";
        var sensor = Board("SENSOR");
        sensor.CapabilityVersion = 3;
        _db.ControllerPorts.Add(new ControllerPort
        {
            DeviceId = sensor.Id, PortCode = "DO1", PortType = "DIGITAL_OUTPUT",
            ConfigVersion = 2, Channel = 1, IsPresent = true
        });
        var rail = Board("RailCam-R1");
        var excluded = new[] { foreign, camera, revoked, pending, sensor, rail };
        _db.Devices.Add(valid);
        _db.Devices.AddRange(excluded);
        await _db.SaveChangesAsync();

        using var list = await _api.SendAsync(AppRoles.SystemAdministrator, _adminId, HttpMethod.Get, Path + "/controllers");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.DoesNotContain("private-", await list.Content.ReadAsStringAsync());
        var data = (await list.Content.ReadFromJsonAsync<ApiResponse<RasControllerDto[]>>())!.Data!;
        Assert.Equal(valid.Id, Assert.Single(data).Id);
        var diagram = (await Send(HttpMethod.Post, "/template"))!;
        foreach (var device in excluded)
            await Send(HttpMethod.Put, "/controller", Binding(diagram, device.Id), HttpStatusCode.Conflict);

        var link = Binding(diagram, valid.Id);
        await Send(HttpMethod.Put, "/controller", link with { Equipment = link.Equipment.Skip(1).ToList() }, HttpStatusCode.Conflict);
        var valve = diagram.Nodes.SelectMany(n => n.Equipment).First(e => e.Type == "VALVE");
        await Send(HttpMethod.Put, "/controller", link with
        {
            Equipment = [..link.Equipment.Skip(1), new RasEquipmentBinding(valve.Id, null)]
        }, HttpStatusCode.Conflict);
        using var outside = await _api.SendAsync(AppRoles.SystemAdministrator, _adminId, HttpMethod.Put,
            $"/api/areas/{Guid.NewGuid()}/ras-flow/controller", JsonContent.Create(link));
        Assert.Equal(HttpStatusCode.Forbidden, outside.StatusCode);
        Assert.All(_db.RasEquipment, e => Assert.Null(e.ControllerDeviceId));
        Assert.Empty(_db.EdgeCommands);
    }
}

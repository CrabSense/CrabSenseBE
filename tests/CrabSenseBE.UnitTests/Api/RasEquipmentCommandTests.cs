using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.IoT;
using CrabSenseBE.Domain;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.UnitTests.Api;

public sealed partial class RasInventoryTests
{
    private const string BoardCode = "RAS3D-TEST";
    private const string TestCredential = "in-memory-ras-controller";
    private static readonly string[] Groups = ["SOURCE_PUMP", "SETTLING_PUMP", "AERATION", "SKIMMER", "DRUM"];

    private async Task<(Guid SystemId, RasEquipmentDto[] Machines)> PrepareCircuit()
    {
        var initial = (await Send(HttpMethod.Post, "/template"))!;
        var board = new Device { DeviceCode = BoardCode, FarmingAreaId = _areaId, EdgeState = "Online",
            Status = DeviceStatus.Online, CapabilityVersion = 9, LastSeenAt = DateTime.UtcNow,
            CredentialHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(TestCredential))) };
        _db.Devices.Add(board);
        var machines = initial.Nodes.SelectMany(n => n.Equipment).Where(e => e.ControllerGroup != null).ToArray();
        var bindings = new List<RasEquipmentBinding>();
        foreach (var group in machines.GroupBy(e => e.ControllerGroup))
        {
            var channel = Array.IndexOf(Groups, group.Key) + 1;
            var port = new ControllerPort { DeviceId = board.Id, Channel = channel, PortType = "DIGITAL_OUTPUT",
                PortCode = $"OUT-{channel}", ConfigVersion = 9, IsPresent = true, CommissioningStatus = "Verified",
                ReportedOn = false, LastReportedAt = DateTime.UtcNow };
            _db.ControllerPorts.Add(port);
            var component = _db.RasComponents.Single(c => c.Id == group.First().RasComponentId);
            component.ControllerPortId = port.Id;
            component.RelayDeviceId = board.Id;
            component.HasRelay = true;
            component.ControlMode = "manual";
            component.RelayChannel = channel.ToString();
            bindings.AddRange(group.Select(m => new RasEquipmentBinding(m.Id, null, port.Id, 9)));
        }
        await _db.SaveChangesAsync();
        var saved = (await Send(HttpMethod.Put, "/controller", new SetRasControllerRequest(board.Id, bindings)))!;
        return (saved.WaterSystemId, saved.Nodes.SelectMany(n => n.Equipment).Where(e => e.ControllerGroup != null).ToArray());
    }

    private static RasEquipmentCommandRequest Request(Guid system, RasEquipmentDto machine, string action = "on") =>
        new(system, machine.ControllerDeviceId!.Value, machine.ObservationPortId!.Value, 9, action, Guid.NewGuid());

    private async Task<EdgeCommandDto?> Command(Guid equipmentId, RasEquipmentCommandRequest request,
        HttpStatusCode expected = HttpStatusCode.OK, Guid? area = null)
    {
        _db.ChangeTracker.Clear();
        using var response = await _api.SendAsync(AppRoles.FarmManager, _managerId, HttpMethod.Post,
            $"/api/areas/{area ?? _areaId}/ras-flow/equipment/{equipmentId}/command", JsonContent.Create(request));
        Assert.True(response.StatusCode == expected, $"{response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return response.IsSuccessStatusCode
            ? (await response.Content.ReadFromJsonAsync<ApiResponse<EdgeCommandDto>>())!.Data : null;
    }

    private async Task<RasMachineState[]> Outputs(Guid system)
    {
        _db.ChangeTracker.Clear();
        using var response = await _api.SendAsync(AppRoles.FarmAdministrator, _adminId, HttpMethod.Get,
            Path + "/equipment-status?waterSystemId=" + system);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ApiResponse<RasEquipmentStatusDto>>())!.Data!.Equipment.ToArray();
    }

    private async Task<T> Edge<T>(HttpMethod method, string path, object? body = null)
    {
        _db.ChangeTracker.Clear();
        using var req = new HttpRequestMessage(method, path);
        req.Headers.Add("X-Device-Key", TestCredential);
        req.Headers.Add("X-Edge-Protocol", "2");
        if (body != null) req.Content = JsonContent.Create(body);
        using var response = await _api.Client.SendAsync(req);
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<ApiResponse<T>>())!.Data!;
    }

    [Fact]
    public async Task Manager_can_command_an_individually_wired_equipment_without_legacy_node_relay()
    {
        var diagram = (await Send(HttpMethod.Post, "/template"))!;
        var tank = diagram.Nodes.Single(n => n.Type == "SOURCE_TANK");
        var pump = Assert.Single(tank.Equipment);
        var catalog = new RasEquipmentCatalogItem { Code = "RAS-PUMP-REAL", Name = "Bơm nguồn",
            Type = "PUMP", IsActive = true };
        var board = new Device { DeviceCode = BoardCode, FarmingAreaId = _areaId, EdgeState = "Online",
            Status = DeviceStatus.Online, CapabilityVersion = 5, LastSeenAt = DateTime.UtcNow,
            CredentialHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(TestCredential))) };
        var output = new ControllerPort { DeviceId = board.Id, PortCode = "SSR-1", PortType = "DIGITAL_OUTPUT",
            Channel = 1, ConfigVersion = 5, IsPresent = true, CommissioningStatus = "Pending",
            ReportedOn = false, LastReportedAt = DateTime.UtcNow };
        _db.RasEquipmentCatalog.Add(catalog);
        _db.Devices.Add(board);
        _db.ControllerPorts.Add(output);
        await _db.SaveChangesAsync();
        diagram = (await Send(HttpMethod.Put, $"/nodes/{tank.Id}/equipment/{pump.Id}",
            new RasEquipmentSpec(pump.Code, pump.Name, pump.Type, CatalogItemId: catalog.Id)))!;
        diagram = (await Send(HttpMethod.Put, "/wiring", new SetRasWiringRequest(board.Id, null,
            diagram.Nodes.SelectMany(n => n.Equipment).Select(e =>
                new RasEquipmentWiring(e.Id, e.Id == pump.Id ? output.Id : null, null)).ToArray(),
            diagram.Nodes.Where(n => n.Type is "SOURCE_TANK" or "SETTLING_TANK" or "BIOFILTER" or
                "CORAL_TANK" or "FILTER" or "DRAIN_TANK" or "SKIMMER")
                .Select(n => new RasTankFloatWiring(n.Id, null, null, null, null)).ToArray())))!;
        Assert.All(_db.RasComponents, n => Assert.False(n.HasRelay));
        _db.ControllerPorts.Single(p => p.Id == output.Id).CommissioningStatus = "Verified";
        await _db.SaveChangesAsync();
        _configuration["EdgeSync:ControlDisabled"] = "false";
        var state = (await Outputs(diagram.WaterSystemId)).Single(s => s.EquipmentId == pump.Id);
        Assert.Equal("ready", state.Control);
        var request = new RasEquipmentCommandRequest(diagram.WaterSystemId, board.Id, output.Id,
            5, "on", Guid.NewGuid());
        var queued = (await Command(pump.Id, request))!;
        Assert.Equal("1", queued.Channel);
        Assert.Equal(board.DeviceCode, queued.DeviceCode);
    }

    [Fact]
    public async Task Scene_uses_five_distinct_outputs_and_cannot_confirm_a_command_from_an_ack_alone()
    {
        var (system, machines) = await PrepareCircuit();
        _configuration["EdgeSync:ControlDisabled"] = "false";
        Assert.All(await Outputs(system), row => Assert.Equal("ready", row.Control));
        var drum = machines.Where(m => m.ControllerGroup == "DRUM").ToArray();
        foreach (var machine in machines.DistinctBy(m => m.ControllerGroup))
        {
            var request = Request(system, machine);
            var queued = (await Command(machine.Id, request))!;
            Assert.Equal((Array.IndexOf(Groups, machine.ControllerGroup) + 1).ToString(), queued.Channel);
            Assert.Equal(queued.Id, (await Command(machine.Id, request))!.Id);
            await Command(machine.Id, request with { Command = "off" }, HttpStatusCode.Conflict);
        }
        await Command(drum[1].Id, Request(system, drum[1]), HttpStatusCode.Conflict);
        Assert.Equal(5, _db.EdgeCommands.Count());
        Assert.Equal(5, _db.OperationLogs.Count(l => l.UserId == _managerId && l.Action == "edge_on"));
        var before = await Outputs(system);
        Assert.Equal(5, before.Select(r => r.LastCommand!.Id).Distinct().Count());
        Assert.All(before, row => { Assert.Equal("busy", row.Control); Assert.Equal("off", row.State); });
        var leased = await Edge<EdgeCommandDto[]>(HttpMethod.Get, "/api/edge/commands/pending?deviceCode=" + BoardCode);
        Assert.Equal(5, leased.Length);
        foreach (var cmd in leased)
        {
            Assert.Equal(9, cmd.InventoryRevision);
            await Edge<EdgeCommandDto>(HttpMethod.Post, $"/api/edge/commands/{cmd.Id}/ack",
                new EdgeCommandAckRequest(cmd.Channel == "4" ? "failed" : "acknowledged", DeliveryAttemptId: cmd.DeliveryAttemptId));
        }
        Assert.All((await Outputs(system)).Where(o => o.Channel != 4), row =>
        {
            Assert.Equal("awaiting_report", row.LastCommand!.Status);
            Assert.Equal("off", row.State);
        });
        await Edge<object>(HttpMethod.Put, $"/api/iot/controllers/{BoardCode}/ports/observations",
            new { configVersion = 9, outputs = Enumerable.Range(1, 5).Select(channel => new { channel, on = channel != 4 }) });
        var after = await Outputs(system);
        Assert.Equal("failed", after.Single(r => r.Channel == 4).LastCommand!.Status);
        Assert.All(after.Where(r => r.Channel != 4), r => Assert.Equal("confirmed", r.LastCommand!.Status));
        Assert.Equal(2, after.Count(r => r.Channel == 5 && r.State == "on"));
        var stop = await Command(drum[0].Id, Request(system, drum[0], "off"));
        Assert.Equal("5", stop!.Channel);
        Assert.Equal("off", stop.Command);
        Assert.All((await Outputs(system)).Where(r => r.Channel == 5), r => Assert.Equal("on", r.State));
        _db.ControllerPorts.Single(p => p.Channel == 5).CommissioningStatus = "Pending";
        await _db.SaveChangesAsync();
        Assert.Empty(await Edge<EdgeCommandDto[]>(HttpMethod.Get, "/api/edge/commands/pending?deviceCode=" + BoardCode));
        Assert.Equal("failed", _db.EdgeCommands.Single(c => c.Id == stop.Id).Status);
    }

    [Fact]
    public async Task Scene_rejects_unapproved_wiring_stale_observations_other_areas_and_non_explicit_commands()
    {
        var (system, machines) = await PrepareCircuit();
        var pump = machines.Single(m => m.ControllerGroup == "SOURCE_PUMP");
        var request = Request(system, pump);
        await Command(pump.Id, request, HttpStatusCode.ServiceUnavailable);
        _configuration["EdgeSync:ControlDisabled"] = "false";
        await Command(pump.Id, request, HttpStatusCode.Forbidden, Guid.NewGuid());
        await Command(pump.Id, request, HttpStatusCode.Forbidden, _secondArea);
        await Command(Guid.NewGuid(), request, HttpStatusCode.NotFound);
        await Command(pump.Id, request with { ConfigVersion = 8 }, HttpStatusCode.Conflict);
        await Command(pump.Id, request with { PortId = Guid.NewGuid() }, HttpStatusCode.Conflict);
        await Command(pump.Id, request with { ControllerDeviceId = Guid.NewGuid() }, HttpStatusCode.Conflict);
        foreach (var action in new[] { "alloff", "toggle", "auto" })
            await Command(pump.Id, request with { Command = action }, HttpStatusCode.BadRequest);
        await Command(pump.Id, request with { Command = "off" }, HttpStatusCode.Conflict);

        _db.ControllerPorts.Single(p => p.Channel == 1).CommissioningStatus = "Pending";
        _db.ControllerPorts.Single(p => p.Channel == 2).LastReportedAt = DateTime.UtcNow.AddMinutes(-10);
        _db.RasComponents.Single(c => c.RelayChannel == "3").ControlMode = "auto";
        _db.RasComponents.Single(c => c.RelayChannel == "4").ControllerPortId = null;
        await _db.SaveChangesAsync();
        var blocked = await Outputs(system);
        Assert.Equal("unverified", blocked.Single(r => r.Channel == 1).Control);
        Assert.Equal("stale", blocked.Single(r => r.Channel == 2).State);
        Assert.Equal("auto", blocked.Single(r => r.Channel == 3).Control);
        Assert.Equal("unbound", blocked.Single(r => r.Channel == 4).Control);
        foreach (var item in machines.Where(m => m.ControllerGroup != "DRUM"))
            await Command(item.Id, Request(system, item), HttpStatusCode.Conflict);
        _db.Devices.Single().Status = DeviceStatus.Offline;
        await _db.SaveChangesAsync();
        await Command(machines.First(m => m.ControllerGroup == "DRUM").Id,
            Request(system, machines.First(m => m.ControllerGroup == "DRUM")), HttpStatusCode.Conflict);
        Assert.Empty(_db.EdgeCommands);
    }
}

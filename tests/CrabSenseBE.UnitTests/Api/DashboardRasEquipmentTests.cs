using System.Net;
using System.Net.Http.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.UnitTests.Api;

public sealed partial class RasInventoryTests
{
    private const string DashboardPath = "/api/dashboard/ras-equipment?farmingAreaId=";

    private async Task<DashboardRasEquipmentDto> DashboardRas(Guid? area = null)
    {
        _db.ChangeTracker.Clear();
        using var response = await _api.SendAsync(AppRoles.FarmAdministrator, _adminId,
            HttpMethod.Get, DashboardPath + (area ?? _areaId));
        response.EnsureSuccessStatusCode();
        Assert.True(response.Headers.CacheControl?.NoStore);
        return (await response.Content.ReadFromJsonAsync<ApiResponse<DashboardRasEquipmentDto>>())!.Data!;
    }

    [Fact]
    public async Task DashboardRas_requires_an_explicit_assigned_area_and_farm_admin()
    {
        foreach (var role in new[] { AppRoles.SystemAdministrator, AppRoles.FarmManager, AppRoles.FarmStaff })
        {
            using var denied = await _api.SendAsync(role, _adminId, HttpMethod.Get, DashboardPath + _areaId);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }
        using var other = await _api.SendAsync(AppRoles.FarmAdministrator, _adminId, HttpMethod.Get,
            DashboardPath + Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Forbidden, other.StatusCode);
        using var empty = await _api.SendAsync(AppRoles.FarmAdministrator, _adminId, HttpMethod.Get,
            DashboardPath + Guid.Empty);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
    }

    [Fact]
    public async Task DashboardRas_distinguishes_missing_empty_and_unlinked_without_initializing_a_template()
    {
        Assert.False((await DashboardRas()).HasRasSystem);
        Assert.Empty(_db.WaterSystems);
        _db.WaterSystems.Add(new WaterSystem { FarmingAreaId = _secondArea, Type = "RAS" });
        await _db.SaveChangesAsync();
        await Send(HttpMethod.Post, "/template");
        var empty = await DashboardRas(_secondArea);
        Assert.True(empty.HasRasSystem);
        Assert.Empty(empty.Equipment);
        var overview = await DashboardRas();
        Assert.Equal(_areaId, overview.FarmingAreaId);
        Assert.Equal(new DashboardRasSummary(3, 3, 0, 0, 0, 0, 3), overview.Summary);
        Assert.Equal(["SKIMMER", "SOURCE_PUMP", "SETTLING_PUMP"], overview.Equipment.Select(e => e.Group));
        Assert.All(overview.Equipment, item =>
        {
            Assert.Equal("unlinked", item.State);
            Assert.Null(item.ControllerCode);
            Assert.Null(item.Channel);
            Assert.Equal("unknown", item.ConnectionStatus);
        });
        Assert.Equal(13, _db.RasEquipment.Count());
    }

    [Fact]
    public async Task DashboardRas_only_counts_pumps_and_exposes_their_observed_output()
    {
        await PrepareCircuit();
        _db.Devices.Single().Name = "ESP32 RAS";
        _db.ControllerPorts.Single(p => p.Channel == 4).ReportedOn = true;
        _db.ControllerPorts.Single(p => p.Channel == 5).ReportedOn = true;
        _db.ControllerPorts.Single(p => p.Channel == 2).LastReportedAt = DateTime.UtcNow.AddMinutes(-10);
        await _db.SaveChangesAsync();
        var overview = await DashboardRas();
        Assert.Equal(new DashboardRasSummary(3, 3, 3, 1, 1, 0, 1), overview.Summary);
        var skimmer = Assert.Single(overview.Equipment, item => item.Group == "SKIMMER");
        Assert.Equal("on", skimmer.State);
        Assert.Equal("Bơm tách bọt DC9", skimmer.Name);
        Assert.Equal("ESP32 RAS", skimmer.ControllerName);
        Assert.Equal(BoardCode, skimmer.ControllerCode);
        Assert.Equal("online", skimmer.ConnectionStatus);
        Assert.Equal("OUT-4", skimmer.PortCode);
        Assert.Equal(4, skimmer.Channel);
        Assert.True(skimmer.ValidForMs > 0);
        Assert.Contains(overview.Equipment, item => item.State == "stale" && item.ReportedAt.HasValue);
        Assert.Empty(_db.EdgeCommands);
    }

    [Fact]
    public async Task DashboardRas_expires_heartbeat_and_hides_cross_area_controller_details()
    {
        await PrepareCircuit();
        _db.Devices.Single().LastSeenAt = DateTime.UtcNow.AddHours(-1);
        await _db.SaveChangesAsync();
        var offline = await DashboardRas();
        Assert.Equal(3, offline.Summary.Offline);
        Assert.All(offline.Equipment, item =>
        {
            Assert.Equal("offline", item.State);
            Assert.Equal("offline", item.ConnectionStatus);
            Assert.NotNull(item.ReportedAt);
            Assert.Null(item.ValidForMs);
        });
        _db.Devices.Single().FarmingAreaId = _secondArea;
        await _db.SaveChangesAsync();
        var unavailable = await DashboardRas();
        Assert.Equal(3, unavailable.Summary.Unconfirmed);
        Assert.Equal(0, unavailable.Summary.ConfiguredGroups);
        Assert.All(unavailable.Equipment, item =>
        {
            Assert.Equal("unavailable", item.State);
            Assert.Null(item.ControllerCode);
            Assert.Null(item.PortCode);
            Assert.Null(item.ReportedAt);
        });
    }

    [Fact]
    public async Task DashboardRas_does_not_report_a_lost_connection_when_the_heartbeat_has_returned()
    {
        await PrepareCircuit();
        var device = _db.Devices.Single();
        device.Status = DeviceStatus.Offline;
        device.LastSeenAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        var result = await DashboardRas();
        Assert.Equal(new DashboardRasSummary(3, 3, 3, 0, 0, 0, 3), result.Summary);
        Assert.All(result.Equipment, item =>
        {
            Assert.Equal("online", item.ConnectionStatus);
            Assert.Equal("unknown", item.State);
            Assert.Null(item.ValidForMs);
        });
    }

    [Fact]
    public async Task DashboardRas_rejects_collisions_even_with_hidden_equipment_and_invalid_ports()
    {
        await PrepareCircuit();
        var pumps = _db.RasEquipment.Where(e => e.Type == "PUMP").ToArray();
        pumps[1].ObservationPortId = pumps[0].ObservationPortId;
        _db.RasEquipment.Single(e => e.Type == "AIR_PUMP").ObservationPortId =
            _db.RasEquipment.Single(e => e.Type == "SKIMMER_PUMP").ObservationPortId;
        await _db.SaveChangesAsync();
        var overview = await DashboardRas();
        Assert.Equal(new DashboardRasSummary(3, 3, 0, 0, 0, 0, 3), overview.Summary);
        Assert.All(overview.Equipment, item => Assert.Equal("config_changed", item.State));
        var skimmer = _db.RasEquipment.Single(e => e.Type == "SKIMMER_PUMP");
        skimmer.ObservationPortId = null;
        skimmer.ObservationConfigVersion = null;
        await _db.SaveChangesAsync();
        Assert.Equal("unmapped", (await DashboardRas()).Equipment.Single(item => item.Group == "SKIMMER").State);
    }

    [Fact]
    public async Task DashboardRas_filters_related_alerts_by_area_source_and_open_state()
    {
        await PrepareCircuit();
        var board = _db.Devices.Single().Id;
        var tank = _db.RasEquipment.Single(e => e.Type == "SKIMMER_PUMP").RasComponentId;
        var deviceAlert = new Alert { FarmingAreaId = _areaId, SourceType = "Device",
            IncidentType = "device_disconnect", SourceId = board.ToString("N"), Status = AlertStatus.Acknowledged };
        var tankAlert = new Alert { FarmingAreaId = _areaId, SourceType = "RasComponent",
            IncidentType = "tank_empty", SourceId = tank.ToString(), Status = AlertStatus.InProgress };
        _db.Alerts.AddRange(deviceAlert, tankAlert,
            new Alert { FarmingAreaId = _secondArea, SourceType = "Device", IncidentType = "device_disconnect", SourceId = board.ToString() },
            new Alert { FarmingAreaId = _areaId, SourceType = "Device", IncidentType = "device_disconnect", SourceId = Guid.NewGuid().ToString() },
            new Alert { FarmingAreaId = _areaId, SourceType = "RasComponent", IncidentType = "tank_empty",
                SourceId = tank.ToString(), Status = AlertStatus.Resolved });
        await _db.SaveChangesAsync();
        var overview = await DashboardRas();
        Assert.Equal([tankAlert.Id, deviceAlert.Id], overview.Equipment.Single(e => e.Group == "SKIMMER").RelatedAlertIds);
        Assert.Equal([deviceAlert.Id], overview.Equipment.Single(e => e.Group == "SOURCE_PUMP").RelatedAlertIds);
    }

    [Fact]
    public async Task DashboardRas_never_promotes_invalid_or_future_readings_to_on_or_off()
    {
        await PrepareCircuit();
        _db.ControllerPorts.Single(p => p.Channel == 1).LastReportedAt = DateTime.UtcNow.AddMinutes(1);
        _db.ControllerPorts.Single(p => p.Channel == 2).CommissioningStatus = "Disabled";
        await _db.SaveChangesAsync();
        var result = await DashboardRas();
        Assert.Equal(new DashboardRasSummary(3, 3, 2, 0, 1, 0, 2), result.Summary);
        Assert.Contains(result.Equipment, e => e.State == "config_changed" && e.Channel == null);
        Assert.Contains(result.Equipment, e => e.State == "unknown" && e.ReportedAt == null);
    }
}

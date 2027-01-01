using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabSenseBE.Api.Controllers;

[ApiController]
[Route("api/monitoring")]
[Authorize(Roles = AppRoles.FarmAdministrator)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class FarmMonitoringController(FarmMonitoringService service) : ControllerBase
{
    [HttpGet("overview")]
    public async Task<ApiResponse<MonitoringOverview>> Overview(Guid? farmingAreaId, CancellationToken ct)
        => ApiResponse<MonitoringOverview>.Ok(await service.OverviewAsync(farmingAreaId, ct));

    [HttpGet("devices")]
    public async Task<ApiResponse<DashboardCardPageDto>> Devices(Guid? farmingAreaId, CancellationToken ct, int page = 1)
        => ApiResponse<DashboardCardPageDto>.Ok(await service.DevicesAsync(farmingAreaId, page, ct));

    [HttpGet("devices/{deviceId:guid}")]
    public async Task<ApiResponse<MonitoringDeviceDetail>> Device(Guid deviceId, Guid? farmingAreaId, CancellationToken ct)
        => ApiResponse<MonitoringDeviceDetail>.Ok(await service.DeviceAsync(farmingAreaId, deviceId, ct));

    [HttpGet("boxes")]
    public async Task<ApiResponse<DashboardCardPageDto>> Boxes(Guid? farmingAreaId, Guid? rowId,
        string? state, string? search, CancellationToken ct, int page = 1)
        => ApiResponse<DashboardCardPageDto>.Ok(await service.BoxesAsync(farmingAreaId, page, rowId, state, search, ct));

    [HttpGet("boxes/{boxId:guid}")]
    public async Task<ApiResponse<MonitoringBoxDetail>> Box(Guid boxId, Guid? farmingAreaId, CancellationToken ct)
        => ApiResponse<MonitoringBoxDetail>.Ok(await service.BoxAsync(farmingAreaId, boxId, ct));
}

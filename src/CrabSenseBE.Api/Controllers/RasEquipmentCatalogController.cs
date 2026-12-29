using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Api.Controllers;

public record RasCatalogItemRequest(string Code, string Name, string Type, string? Model,
    decimal? VoltageV, decimal? RatedPowerW, decimal? RatedFlowLph, int? SpeedLevels, bool IsActive = true);

[ApiController]
[Route("api/ras/equipment-catalog")]
[Authorize]
public sealed class RasEquipmentCatalogController(AppDbContext db) : ControllerBase
{
    private static readonly HashSet<string> Types =
    ["PUMP", "AIR_PUMP", "WASH_PUMP", "SKIMMER_PUMP", "DRUM_MOTOR",
     "INLET_VALVE", "DRAIN_VALVE", "VALVE", "UV", "OZONE", "HEATER", "OTHER"];

    [HttpGet]
    [Authorize(Roles = AppRoles.FarmManageWithPlatform)]
    public async Task<IActionResult> List(CancellationToken ct) => Ok(ApiResponse<object>.Ok(
        await db.RasEquipmentCatalog.AsNoTracking().OrderBy(x => x.Code)
            .Select(x => new { x.Id, x.Code, x.Name, x.Type, x.Model, x.VoltageV,
                x.RatedPowerW, x.RatedFlowLph, x.SpeedLevels, x.IsActive,
                IsAssigned = db.RasEquipment.Any(e => e.CatalogItemId == x.Id) })
            .ToListAsync(ct)));

    [HttpPost]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> Create(RasCatalogItemRequest request, CancellationToken ct)
    {
        var item = new RasEquipmentCatalogItem();
        Apply(item, request);
        if (await db.RasEquipmentCatalog.AnyAsync(x => x.Code == item.Code, ct))
            throw AppException.Conflict("Mã thiết bị RAS đã tồn tại.");
        db.RasEquipmentCatalog.Add(item);
        await db.SaveChangesAsync(ct);
        return Ok(ApiResponse<object>.Ok(item));
    }

    [HttpPut("{id:guid}")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> Update(Guid id, RasCatalogItemRequest request, CancellationToken ct)
    {
        var item = await db.RasEquipmentCatalog.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw AppException.NotFound("Thiết bị RAS");
        Apply(item, request);
        if (await db.RasEquipmentCatalog.AnyAsync(x => x.Id != id && x.Code == item.Code, ct))
            throw AppException.Conflict("Mã thiết bị RAS đã tồn tại.");
        await db.SaveChangesAsync(ct);
        return Ok(ApiResponse<object>.Ok(item));
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var item = await db.RasEquipmentCatalog.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw AppException.NotFound("Thiết bị RAS");
        if (await db.RasEquipment.AnyAsync(x => x.CatalogItemId == id, ct))
            throw AppException.Conflict("Thiết bị đang được dùng trong hệ RAS; hãy ngừng sử dụng trước khi xóa.");
        db.RasEquipmentCatalog.Remove(item);
        await db.SaveChangesAsync(ct);
        return Ok(ApiResponse<object>.Ok(new { item.Id }));
    }

    private static void Apply(RasEquipmentCatalogItem item, RasCatalogItemRequest request)
    {
        var code = request.Code?.Trim().ToUpperInvariant();
        var name = request.Name?.Trim();
        var type = request.Type?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(code) || code.Length > 64 || string.IsNullOrEmpty(name) || name.Length > 128 ||
            type is null || !Types.Contains(type) || request.Model?.Length > 128 ||
            request.VoltageV is < 0 or > 100000 || request.RatedPowerW is < 0 or > 9999999999 ||
            request.RatedFlowLph is < 0 or > 9999999999 || request.SpeedLevels is <= 0 or > 1000)
            throw AppException.BadRequest("Thông tin thiết bị RAS không hợp lệ.");
        item.Code = code;
        item.Name = name;
        item.Type = type;
        item.Model = request.Model?.Trim();
        item.VoltageV = request.VoltageV;
        item.RatedPowerW = request.RatedPowerW;
        item.RatedFlowLph = request.RatedFlowLph;
        item.SpeedLevels = request.SpeedLevels;
        item.IsActive = request.IsActive;
    }
}

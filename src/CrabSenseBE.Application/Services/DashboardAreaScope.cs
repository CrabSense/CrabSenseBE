using System.Security.Cryptography;
using System.Text;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Services;

public partial class DashboardService
{
    // Identifies the actual query scope, never a substitute for a permission check.
    // Even when the request has no area parameter the assignment set can change.
    private static string ScopeVersion(Guid? areaId, IEnumerable<Guid>? ids)
    {
        if (areaId.HasValue) return $"area:{areaId:D}";
        var ordered = string.Join(",", (ids ?? []).Order());
        return "all:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ordered)));
    }

    private async Task<HashSet<Guid>> AdminSelectionAsync(Guid? areaId, CancellationToken ct)
    {
        if ((await _areas.CurrentUserAsync(ct))?.Role != UserRole.FarmAdministrator)
            throw AppException.Forbidden();
        return await _areas.SelectionAsync(areaId, ct) ?? throw AppException.Forbidden();
    }

    public async Task<ApiResponse<DashboardAreaScopeDto>> GetAreaScopeAsync(CancellationToken ct = default)
    {
        var allowed = await AdminSelectionAsync(null, ct);
        var now = DateTime.UtcNow;
        var ids = allowed.ToArray();
        // Count the same physical boxes as the cards, including maintenance and empty rows.
        var boxes = new DashboardCards(_uow, allowed, now).Boxes();
        var rows = await _uow.FarmingAreas.Query()
            .Where(a => ids.Contains(a.Id))
            .OrderBy(a => a.Code).ThenBy(a => a.Id)
            .Select(a => new { a.Id, a.Code, a.Name, a.Status, a.IsActive,
                Count = boxes.Count(b => b.AreaId == a.Id) })
            .ReadListAsync(ct);
        var options = rows.Select(a => new DashboardAreaOptionDto(a.Id, a.Code, a.Name,
            a.Status == FarmStatus.Active && !a.IsActive ? nameof(FarmStatus.Closed) : a.Status.ToString(),
            a.Count)).ToArray();
        return ApiResponse<DashboardAreaScopeDto>.Ok(
            new(now, ScopeVersion(null, options.Select(a => a.Id)), options));
    }

    public async Task<ApiResponse<DashboardLotOptionsDto>> GetLotOptionsAsync(
        Guid? farmingAreaId, CancellationToken ct = default)
    {
        var allowed = await AdminSelectionAsync(farmingAreaId, ct);
        var ids = allowed.ToArray();
        // A lot can span several areas. Only return links in the requested scope.
        var links = await (from link in _uow.CrabLotAreas.Query()
                           join lot in _uow.CrabLots.Query() on link.CrabLotId equals lot.Id
                           where ids.Contains(link.FarmingAreaId)
                           orderby lot.ImportDate descending, lot.LotCode, lot.Id
                           select new { lot.Id, lot.LotCode, lot.Name, link.FarmingAreaId })
            .ReadListAsync(ct);
        var items = links.GroupBy(x => new { x.Id, x.LotCode, x.Name })
            .Select(g => new DashboardLotOptionDto(g.Key.Id, g.Key.LotCode, g.Key.Name,
                g.Select(x => x.FarmingAreaId).Distinct().Order().ToArray())).ToArray();
        return ApiResponse<DashboardLotOptionsDto>.Ok(
            new(DateTime.UtcNow, farmingAreaId, ScopeVersion(farmingAreaId, allowed), items));
    }
}

using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using CrabSenseBE.Application.DTOs.Reports;

namespace CrabSenseBE.Api.Controllers;

[ApiController]
[Route("api/reports")]
[Authorize(Roles = AppRoles.FarmManage + "," + AppRoles.FarmManager)]
public class ReportsController : ControllerBase
{
    private readonly ICrabLotComparisonReportService _crabLotComparison;
    private readonly IHarvestReportService _harvestReportService;
    private readonly IInventoryReportService _inventoryReportService;
    private readonly ISurvivalRateReportService _survivalRateReportService;
    private readonly IMoltingReportService _moltingReportService;
    private readonly IOperationalEfficiencyReportService _operationalEfficiencyReportService;

    public ReportsController(
        ICrabLotComparisonReportService crabLotComparison,
        IHarvestReportService harvestReportService,
        IInventoryReportService inventoryReportService,
        ISurvivalRateReportService survivalRateReportService,
        IMoltingReportService moltingReportService,
        IOperationalEfficiencyReportService operationalEfficiencyReportService)
    {
        _crabLotComparison = crabLotComparison;
        _harvestReportService = harvestReportService;
        _inventoryReportService = inventoryReportService;
        _survivalRateReportService = survivalRateReportService;
        _moltingReportService = moltingReportService;
        _operationalEfficiencyReportService = operationalEfficiencyReportService;
    }

    /// <summary>
    /// So sánh các Lô cua (Crab Lot): số con, còn sống, đã thu hoạch, khối lượng thu hoạch.
    /// </summary>
    [HttpGet("crab-lots/compare")]
    [Authorize(Roles = AppRoles.FarmAdministrator + "," + AppRoles.FarmManager)]
    public async Task<IActionResult> CompareCrabLots(
        [FromQuery] Guid? farmingAreaId,
        CancellationToken cancellationToken)
    {
        var rows = await _crabLotComparison.CompareAsync(
            farmingAreaId, cancellationToken);
        return Ok(new { success = true, data = rows });
    }

    /// <summary>
    /// Báo cáo tỉ lệ thu hoạch.
    /// </summary>
    [HttpGet("harvest")]
    public async Task<IActionResult> GetHarvestReport(
        [FromQuery] HarvestReportFilterDto filter,
        CancellationToken cancellationToken)
    {
        var result =
            await _harvestReportService.GetHarvestReportAsync(filter,
                cancellationToken);

        return Ok(result);
    }

    /// <summary>
    /// Báo cáo sản lượng theo ngày, tuần hoặc tháng.
    ///
    /// Ví dụ:
    /// GET /api/reports/harvest/period?period=Day
    /// GET /api/reports/harvest/period?period=Week
    /// GET /api/reports/harvest/period?period=Month
    /// </summary>
    [HttpGet("harvest/period")]
    public async Task<IActionResult> GetHarvestReportByPeriod(
        [FromQuery] HarvestReportFilterDto filter,
        CancellationToken cancellationToken)
    {
        var result =
            await _harvestReportService
                .GetHarvestReportByPeriodAsync(
                    filter,
                    cancellationToken);

        return Ok(new
        {
            success = true,
            message = (string?)null,
            data = result
        });
    }

    /// <summary>
    /// Báo cáo tồn kho cua đông lạnh.
    /// </summary>
    [HttpGet("inventory")]
    public async Task<IActionResult> Inventory(
        [FromQuery] InventoryReportFilterDto filter,
        CancellationToken cancellationToken)
    {
        var result = await _inventoryReportService
            .GetInventoryReportAsync(filter, cancellationToken);

        return Ok(new
        {
            success = true,
            data = result
        });
    }

    /// <summary>
    /// Báo cáo tồn kho với filter thời gian + cảnh báo hết hạn.
    /// </summary>
    [HttpGet("inventory/filtered")]
    public async Task<IActionResult> InventoryFiltered(
        [FromQuery] InventoryReportFilterDto filter,
        CancellationToken cancellationToken)
    {
        var result = await _inventoryReportService
            .GetInventoryReportAsync(filter, cancellationToken);
        return Ok(new { success = true, data = result });
    }

    /// <summary>
    /// Báo cáo tỷ lệ sống tổng quan.
    /// Có thể lọc theo:
    /// - Thời điểm thả cua
    /// - Khu vực
    /// </summary>
    [HttpGet("survival-rate")]
    public async Task<IActionResult> GetSurvivalRate(
        [FromQuery] SurvivalRateFilterDto filter,
        CancellationToken cancellationToken)
    {
        var result = await _survivalRateReportService
            .GetSurvivalRateReportAsync(
                filter,
                cancellationToken);

        return Ok(new
        {
            success = true,
            data = result
        });
    }
    /// <summary>
    /// Báo cáo tỉ lệ lột cua.
    /// </summary>
    [HttpGet("molting")]
    public async Task<IActionResult> GetMoltingReport(
        [FromQuery] MoltingReportFilterDto filter,
        CancellationToken cancellationToken)
    {
        var result = await _moltingReportService
            .GetMoltingReportAsync(filter, cancellationToken);

        return Ok(new
        {
            success = true,
            data = result
        });
    }

    /// <summary>
    /// Báo cáo molting với filter thời gian + trend.
    /// </summary>
    [HttpGet("molting/filtered")]
    public async Task<IActionResult> GetMoltingReportFiltered(
        [FromQuery] MoltingReportFilterDto filter,
        CancellationToken cancellationToken)
    {
        var result = await _moltingReportService
            .GetMoltingReportAsync(filter, cancellationToken);
        return Ok(new { success = true, data = result });
    }

    /// <summary>
    /// Thống kê hiệu quả vận hành.
    /// </summary>
    [HttpGet("operational-efficiency")]
    public async Task<IActionResult> GetOperationalEfficiency(
    [FromQuery] OperationalEfficiencyFilterDto filter,
    CancellationToken cancellationToken)
    {
        var result = await _operationalEfficiencyReportService
            .GetOperationalEfficiencyReportAsync(filter, cancellationToken);

        return Ok(new
        {
            success = true,
            data = result
        });
    }

}
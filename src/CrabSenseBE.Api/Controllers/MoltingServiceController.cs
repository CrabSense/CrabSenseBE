using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabSenseBE.Api.Controllers;

// 2026-12-04 13:50 (+07): trang "Thiết lập AI cua lột" của quản trị hệ thống kiểm tra BE đã nối được dịch vụ AI chưa.
[ApiController]
[Authorize(Roles = AppRoles.SystemAdministrator)]
[Route("api/ai/molting-service")]
public sealed class MoltingServiceController(ICrabMoltingDetectionClient client) : ControllerBase
{
    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(ApiResponse<CrabMoltingServiceStatus>.Ok(await client.CheckAsync(ct)));
    }
}

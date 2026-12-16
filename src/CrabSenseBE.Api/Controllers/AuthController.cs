using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Auth;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;

namespace CrabSenseBE.Api.Controllers;

[ApiController]
[Route("api/auth")]
[Tags("00. Auth")]
[Produces("application/json")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;
    private readonly ICurrentUserService _currentUser;

    public AuthController(IAuthService authService, ICurrentUserService currentUser)
    {
        _authService = authService;
        _currentUser = currentUser;
    }

    /// <summary>[AUTH] Login — get JWT accessToken</summary>
    [HttpPost("login")]
    [EnableRateLimiting("login")]
    [ProducesResponseType(typeof(ApiResponse<LoginResponse>), 200)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
        => Ok(await _authService.LoginAsync(
            request,
            ct,
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            Request.Headers.UserAgent.ToString()));

    /// <summary>
    /// [CREATE] Register user — FarmAdministrator tạo FarmManager/FarmStaff,
    /// SystemAdministrator tạo được cả FarmAdministrator.
    /// </summary>
    [HttpPost("register")]
    [Authorize]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request, CancellationToken ct)
    {
        var raw = User.FindFirstValue(ClaimTypes.Role);
        if (!UserRoleParsing.TryParse(raw, out var callerRole))
            throw AppException.Forbidden("Không xác định được role của người tạo tài khoản.");
        // Truyền cả role và ID người gọi để service kiểm tra quyền cùng phạm vi khu được quản lý.
        return Ok(await _authService.RegisterAsync(request, callerRole, _currentUser.UserId, ct));
    }

    /// <summary>[AUTH] Refresh token</summary>
    [HttpPost("refresh")]
    [EnableRateLimiting("refresh")]
    public async Task<IActionResult> Refresh([FromBody] RefreshTokenRequest request, CancellationToken ct)
        => Ok(await _authService.RefreshTokenAsync(request, ct));

    /// <summary>[AUTH] Logout</summary>
    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout(CancellationToken ct)
        => Ok(await _authService.LogoutAsync(_currentUser.UserId, ct));

    /// <summary>[READ] Current logged-in user</summary>
    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> Me(CancellationToken ct)
        => Ok(await _authService.GetMeAsync(_currentUser.UserId, ct));

    [HttpPost("me/avatar")]
    [Authorize]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> UploadAvatar([FromForm] IFormFile file, CancellationToken ct)
    {
        if (file.Length is <= 0 or > 5 * 1024 * 1024)
            throw AppException.BadRequest("Select an image up to 5 MB.");
        await using var stream = file.OpenReadStream();
        return Ok(await _authService.UploadAvatarAsync(_currentUser.UserId, stream, ct));
    }

    [HttpGet("me/avatar")]
    [Authorize]
    [Produces("image/jpeg")]
    public async Task<IActionResult> GetAvatar(CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        return File(await _authService.GetAvatarAsync(_currentUser.UserId, ct), "image/jpeg");
    }

    /// <summary>[UPDATE] Update current user profile</summary>
    [HttpPut("me")]
    [Authorize]
    public async Task<IActionResult> UpdateMe([FromBody] UpdateProfileRequest request, CancellationToken ct)
        => Ok(await _authService.UpdateProfileAsync(_currentUser.UserId, request, ct));

    /// <summary>[UPDATE] Change password</summary>
    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request, CancellationToken ct)
        => Ok(await _authService.ChangePasswordAsync(_currentUser.UserId, request, ct));

    /// <summary>[READ] Per-user notification preferences (Account tab)</summary>
    [HttpGet("me/notification-preferences")]
    [Authorize]
    public async Task<IActionResult> GetNotificationPreferences(CancellationToken ct)
        => Ok(await _authService.GetNotificationPreferencesAsync(_currentUser.UserId, ct));

    /// <summary>[UPDATE] Per-user notification preferences (Account tab)</summary>
    [HttpPut("me/notification-preferences")]
    [Authorize]
    public async Task<IActionResult> UpdateNotificationPreferences(
        [FromBody] NotificationPreferencesDto request, CancellationToken ct)
        => Ok(await _authService.UpdateNotificationPreferencesAsync(_currentUser.UserId, request, ct));
}

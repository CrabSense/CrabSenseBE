using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Auth;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CrabSenseBE.Api.Controllers;

[ApiController]
[Route("api/auth/web")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class WebSessionController(IAuthService auth, ICurrentUserService current,
    IConfiguration configuration) : ControllerBase
{
    private const string CookieName = "__Host-CrabSenseRefresh";

    private CookieOptions Options()
    {
        var origin = Request.Headers.Origin.ToString();
        var origins = configuration.GetSection("AllowedOrigins").Get<string[]>() ?? [];
        if (!Request.IsHttps || Request.Headers["X-CrabSense-Web"] != "1" ||
            !Uri.TryCreate(origin, UriKind.Absolute, out var source) ||
            (source.Scheme != "https" && !(source.Scheme == "http" && source.IsLoopback)) ||
            !(origins.Contains(origin, StringComparer.OrdinalIgnoreCase) ||
              string.Equals(origin, $"{Request.Scheme}://{Request.Host}", StringComparison.OrdinalIgnoreCase)))
            throw AppException.Forbidden("Untrusted web origin.");
        return new CookieOptions
        {
            HttpOnly = true, Secure = true, Path = "/",
            SameSite = configuration.GetValue<bool>("WebSession:CrossSite")
                ? SameSiteMode.None : SameSiteMode.Lax
        };
    }

    private IActionResult Issue(ApiResponse<LoginResponse> result, CookieOptions options)
    {
        var session = result.Data;
        if (!result.Success || session is null || !session.User.IsActive ||
            session.User.Role is not (AppRoles.SystemAdministrator or AppRoles.FarmAdministrator))
            throw AppException.Forbidden("Administrator account required.");
        Response.Cookies.Append(CookieName, session.RefreshToken, options);
        return Ok(ApiResponse<object>.Ok(new { session.AccessToken, session.ExpiresAt, session.User }));
    }

    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken ct)
    {
        var options = Options();
        return Issue(await auth.LoginAsync(request, ct, HttpContext.Connection.RemoteIpAddress?.ToString(),
            Request.Headers.UserAgent.ToString()), options);
    }

    [HttpPost("refresh")]
    [EnableRateLimiting("refresh")]
    public async Task<IActionResult> Refresh(CancellationToken ct)
    {
        var options = Options();
        if (!Request.Cookies.TryGetValue(CookieName, out var token) || string.IsNullOrWhiteSpace(token))
            return Unauthorized();
        return Issue(await auth.RefreshTokenAsync(new RefreshTokenRequest(token), ct), options);
    }

    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        Response.Cookies.Delete(CookieName, Options());
        return Ok(await auth.LogoutAsync(current.UserId, ct));
    }
}

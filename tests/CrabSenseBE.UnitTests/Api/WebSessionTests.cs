using CrabSenseBE.Api.Controllers;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Auth;
using CrabSenseBE.Application.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Moq;
using Xunit;

namespace CrabSenseBE.UnitTests.Api;

public class WebSessionTests
{
    private readonly Mock<IAuthService> auth = new();
    private readonly DefaultHttpContext context = new();
    private readonly WebSessionController controller;
    public WebSessionTests()
    {
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("api.example.org");
        context.Request.Headers.Origin = "https://admin.example.org";
        context.Request.Headers["X-CrabSense-Web"] = "1";
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        { ["AllowedOrigins:0"] = "https://admin.example.org" }).Build();
        controller = new(auth.Object, Mock.Of<ICurrentUserService>(), config)
            { ControllerContext = new() { HttpContext = context } };
    }

    [Fact]
    public async Task LoginAndRefreshUseHttpOnlyCookie()
    {
        var dto = new UserDto(Guid.NewGuid(), "a", "a@example.org", "Admin", "FarmAdministrator", true, null);
        var result = ApiResponse<LoginResponse>.Ok(new("access", "secret-test", DateTime.UtcNow, dto));
        auth.Setup(a => a.LoginAsync(It.IsAny<LoginRequest>(), default, null, It.IsAny<string>())).ReturnsAsync(result);
        var response = Assert.IsType<OkObjectResult>(await controller.Login(new("a","b"), default));
        Assert.DoesNotContain("secret-test", System.Text.Json.JsonSerializer.Serialize(response.Value));
        var cookie = context.Response.Headers.SetCookie.ToString();
        Assert.Contains("httponly", cookie.ToLowerInvariant());
        Assert.Contains("secure", cookie.ToLowerInvariant());
        Assert.Contains("samesite=lax", cookie.ToLowerInvariant());
        context.Request.Headers.Cookie = cookie.Split(';')[0];
        auth.Setup(a => a.RefreshTokenAsync(new RefreshTokenRequest("secret-test"), default)).ReturnsAsync(result);
        Assert.IsType<OkObjectResult>(await controller.Refresh(default));
    }

    [Theory]
    [InlineData("https", "https://unknown.example", "1")]
    [InlineData("https", "https://admin.example.org", "")]
    [InlineData("http", "https://admin.example.org", "1")]
    public async Task RejectUntrustedRequest(string scheme, string origin, string marker)
    {
        context.Request.Scheme = scheme;
        context.Request.Headers.Origin = origin;
        context.Request.Headers["X-CrabSense-Web"] = marker;
        await Assert.ThrowsAsync<AppException>(() => controller.Refresh(default));
        auth.VerifyNoOtherCalls();
    }
}

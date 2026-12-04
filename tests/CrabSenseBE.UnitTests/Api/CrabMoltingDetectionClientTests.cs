using System.Net;
using System.Text;
using System.Text.Json;
using CrabSenseBE.Api.Services;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace CrabSenseBE.UnitTests.Api;

public sealed class CrabMoltingDetectionClientTests
{
    private const string ApiKey = "test-key-not-production-01234567890123456789";

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => send(request);
    }

    private static IConfiguration Configuration(string baseUrl = "https://crab-ai.internal")
        => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["CrabMoltingDetection:BaseUrl"] = baseUrl,
            ["CrabMoltingDetection:ApiKey"] = ApiKey
        }).Build();

    private static HttpResponseMessage JsonResponse(object body)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };

    [Fact]
    public async Task DetectSendsImageWithServerCredentialAndReturnsAnnotationUrl()
    {
        using var http = new HttpClient(new Handler(async request =>
        {
            Assert.Equal("https://crab-ai.internal/api/v1/detections", request.RequestUri!.AbsoluteUri);
            Assert.Equal(ApiKey, request.Headers.GetValues("X-API-Key").Single());
            Assert.Equal("1", request.Headers.GetValues("ngrok-skip-browser-warning").Single());
            Assert.Equal("multipart/form-data", request.Content!.Headers.ContentType!.MediaType);
            var body = await request.Content.ReadAsStringAsync();
            Assert.Contains("name=image", body);
            Assert.Contains("filename=", body);
            Assert.Contains("crab.jpg", body);
            Assert.Contains("model input", body);
            return JsonResponse(new
            {
                label = "molt",
                predictedLabel = "molt",
                confidence = 0.93m,
                modelVersion = "crab-molt-v1",
                annotatedImageUrl = "/api/v1/annotations/00000000-0000-0000-0000-000000000000?expires=123&token=sig"
            });
        }));
        var client = new CrabMoltingDetectionClient(http, Configuration());

        var result = await client.DetectAsync(
            new MemoryStream(Encoding.UTF8.GetBytes("model input")),
            @"C:\upload\crab.jpg",
            "image/jpeg");

        Assert.Equal("molt", result.Label);
        Assert.Equal(0.93m, result.Confidence);
        Assert.Equal("crab-molt-v1", result.ModelVersion);
        Assert.Equal(
            "https://crab-ai.internal/api/v1/annotations/00000000-0000-0000-0000-000000000000?expires=123&token=sig",
            result.AnnotatedImageUrl);
    }

    [Fact]
    public async Task DetectRejectsAnnotationUrlFromAnotherHost()
    {
        using var http = new HttpClient(new Handler(_ => Task.FromResult(JsonResponse(new
        {
            label = "normal",
            predictedLabel = "normal",
            confidence = 0.91m,
            modelVersion = "crab-molt-v1",
            annotatedImageUrl = "https://unexpected.example/api/v1/annotations/image"
        }))));
        var client = new CrabMoltingDetectionClient(http, Configuration());

        var error = await Assert.ThrowsAsync<AppException>(() => client.DetectAsync(
            new MemoryStream(Encoding.UTF8.GetBytes("image")),
            "crab.jpg",
            "image/jpeg"));

        Assert.Equal(502, error.StatusCode);
    }

    [Fact]
    public async Task GetAnnotationUsesServerCredentialAndStreamsImageBytes()
    {
        var imageBytes = new byte[] { 0xff, 0xd8, 0xff, 0xd9 };
        using var http = new HttpClient(new Handler(request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("/api/v1/annotations/00000000-0000-0000-0000-000000000000", request.RequestUri!.AbsolutePath);
            Assert.Equal(ApiKey, request.Headers.GetValues("X-API-Key").Single());
            var content = new ByteArrayContent(imageBytes);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }));
        var client = new CrabMoltingDetectionClient(http, Configuration());

        var result = await client.GetAnnotationAsync(
            "/api/v1/annotations/00000000-0000-0000-0000-000000000000");

        Assert.Equal(imageBytes, result);
    }

    // 2026-12-04 13:50 (+07): kiểm tra kết nối cho trang thiết lập.
    [Fact]
    public async Task CheckReportsReadyWhenTheServiceAnswersReady()
    {
        using var http = new HttpClient(new Handler(request =>
        {
            Assert.Equal("https://crab-ai.internal/health/ready", request.RequestUri!.AbsoluteUri);
            return Task.FromResult(JsonResponse(new { ready = true }));
        }));
        var status = await new CrabMoltingDetectionClient(http, Configuration()).CheckAsync();
        Assert.True(status.Configured && status.Reachable && status.Ready);
        Assert.Equal("https://crab-ai.internal", status.Endpoint);
    }

    [Fact]
    public async Task CheckSeparatesNotConfiguredNotReachableAndNotReady()
    {
        using var down = new HttpClient(new Handler(_ => throw new HttpRequestException("refused")));
        var offline = await new CrabMoltingDetectionClient(down, Configuration()).CheckAsync();
        Assert.True(offline.Configured);
        Assert.False(offline.Reachable);

        using var notReady = new HttpClient(new Handler(_ => Task.FromResult(JsonResponse(new { ready = false }))));
        var waiting = await new CrabMoltingDetectionClient(notReady, Configuration()).CheckAsync();
        Assert.True(waiting.Reachable);
        Assert.False(waiting.Ready);

        using var unused = new HttpClient(new Handler(_ => throw new InvalidOperationException("no call expected")));
        var empty = new ConfigurationBuilder().Build();
        var missing = await new CrabMoltingDetectionClient(unused, empty).CheckAsync();
        Assert.False(missing.Configured);
        Assert.Null(missing.Endpoint);
    }

    // 2026-12-04 14:05 (+07): test cho cấu hình lưu từ FE — DB được ưu tiên hơn biến môi trường.
    private sealed class FakeSettingsStore(MoltingServiceConnection? value) : IMoltingServiceSettingsStore
    {
        public Task<MoltingServiceConnection?> GetAsync(CancellationToken ct = default) => Task.FromResult(value);
        public Task SaveAsync(string baseUrl, string apiKey, Guid? userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task ClearAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task CheckUsesStoredSettingsBeforeEnvironmentAndReportsSource()
    {
        using var http = new HttpClient(new Handler(request =>
        {
            Assert.Equal("https://stored.example/health/ready", request.RequestUri!.AbsoluteUri);
            return Task.FromResult(JsonResponse(new { ready = true }));
        }));
        var stored = new FakeSettingsStore(new MoltingServiceConnection("https://stored.example", ApiKey, DateTime.UtcNow));

        var status = await new CrabMoltingDetectionClient(http, Configuration(), stored).CheckAsync();

        Assert.True(status.Ready);
        Assert.Equal("database", status.Source);
        Assert.Equal("https://stored.example", status.Endpoint);
    }

    [Fact]
    public async Task CheckFallsBackToEnvironmentWhenNothingIsStored()
    {
        using var http = new HttpClient(new Handler(_ => Task.FromResult(JsonResponse(new { ready = true }))));

        var status = await new CrabMoltingDetectionClient(http, Configuration(), new FakeSettingsStore(null)).CheckAsync();

        Assert.True(status.Ready);
        Assert.Equal("config", status.Source);
    }

    [Theory]
    [InlineData("https://crab-ai.example", true)]
    [InlineData("http://127.0.0.1:8000", true)]
    [InlineData("http://crab-ai.example", false)]
    [InlineData("https://user:pass@crab-ai.example", false)]
    [InlineData("https://crab-ai.example/path?x=1", false)]
    [InlineData("ftp://crab-ai.example", false)]
    [InlineData("", false)]
    public void BaseUrlRulesMatchTheSettingsPage(string value, bool expected)
    {
        Assert.Equal(expected, MoltingServiceEndpoint.TryParseBaseUrl(value, out _));
    }
}

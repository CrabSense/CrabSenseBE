using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;

namespace CrabSenseBE.Api.Services;

public sealed class CrabMoltingDetectionClient(
    HttpClient httpClient,
    IConfiguration configuration,
    IMoltingServiceSettingsStore? settings = null,
    IHostEnvironment? environment = null) : ICrabMoltingDetectionClient
{
    private sealed record Resolved(string? BaseUrl, string? ApiKey, string Source);

    private sealed record BoxResponse(string ClassName, decimal Confidence, double[] Xyxy);

    // 2026-12-04 13:40 (+07): các trường hybrid là tùy chọn để vẫn đọc được bản classifier cũ.
    private sealed record DetectionResponse(
        string Label,
        string PredictedLabel,
        decimal Confidence,
        string ModelVersion,
        string AnnotatedImageUrl,
        int? ObjectCount,
        decimal? ClassifierMoltProbability,
        decimal? FusedMoltProbability,
        BoxResponse[]? Detections);

    public async Task<CrabMoltingDetectionResult> DetectAsync(
        Stream image,
        string fileName,
        string contentType,
        CancellationToken ct = default)
    {
        var resolved = await ResolveAsync(ct);
        var serviceUri = GetServiceUri(resolved.BaseUrl);
        var apiKey = resolved.ApiKey;
        if (!MoltingServiceEndpoint.IsValidApiKey(apiKey))
            throw new AppException("Dịch vụ nhận diện cua lột chưa được cấu hình.", 503);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(serviceUri, "api/v1/detections"));
        request.Headers.Add("X-API-Key", apiKey);
        AttachTunnelHeaders(request);
        using var content = new MultipartFormDataContent();
        var imageContent = new StreamContent(image);
        imageContent.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        var safeFileName = Path.GetFileName(fileName.Replace('\\', '/'));
        content.Add(imageContent, "image", string.IsNullOrWhiteSpace(safeFileName) ? "image.jpg" : safeFileName);
        request.Content = content;

        HttpResponseMessage response;
        try
        {
            response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (HttpRequestException)
        {
            throw new AppException("Không thể kết nối dịch vụ nhận diện cua lột.", 503);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new AppException("Dịch vụ nhận diện cua lột hết thời gian chờ.", 503);
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
                throw new AppException("Dịch vụ nhận diện cua lột chưa sẵn sàng hoặc chưa có model.", 503);
            if (!response.IsSuccessStatusCode)
                throw new AppException($"Dịch vụ nhận diện cua lột trả về HTTP {(int)response.StatusCode}.", 502);

            DetectionResponse? result;
            try
            {
                result = await response.Content.ReadFromJsonAsync<DetectionResponse>(cancellationToken: ct);
            }
            catch (JsonException)
            {
                throw new AppException("Dịch vụ nhận diện cua lột trả về dữ liệu không hợp lệ.", 502);
            }

            if (result is null ||
                result.Label is not ("molt" or "normal" or "uncertain") ||
                result.PredictedLabel is not ("molt" or "normal") ||
                result.Confidence is < 0 or > 1 ||
                string.IsNullOrWhiteSpace(result.ModelVersion) ||
                result.ModelVersion.Length > 80 ||
                !Uri.TryCreate(serviceUri, result.AnnotatedImageUrl, out var annotatedUri) ||
                annotatedUri.Scheme != serviceUri.Scheme ||
                annotatedUri.Authority != serviceUri.Authority ||
                !annotatedUri.AbsolutePath.StartsWith("/api/v1/annotations/", StringComparison.Ordinal))
                throw new AppException("Dịch vụ nhận diện cua lột trả về kết quả không hợp lệ.", 502);

            var boxes = (result.Detections ?? []).Select(box => new CrabMoltingBox(box.ClassName, box.Confidence, box.Xyxy)).ToList();
            if (result.ObjectCount is < 0 ||
                result.ClassifierMoltProbability is < 0 or > 1 ||
                result.FusedMoltProbability is < 0 or > 1 ||
                boxes.Any(box => box.Xyxy is not { Length: 4 } || box.Confidence is < 0 or > 1))
                throw new AppException("Dịch vụ nhận diện cua lột trả về kết quả không hợp lệ.", 502);

            return new CrabMoltingDetectionResult(
                result.Label,
                result.PredictedLabel,
                result.Confidence,
                result.ModelVersion,
                annotatedUri.AbsoluteUri,
                result.ObjectCount ?? boxes.Count,
                result.ClassifierMoltProbability,
                result.FusedMoltProbability,
                boxes);
        }
    }

    // Preview does not create MediaAssets or annotations. Never fall back to /detections.
    public async Task<PreviewMoltResult> ComparePreviewAsync(byte[] previous, byte[] current, CancellationToken ct = default)
    {
        var resolved = await ResolveAsync(ct);
        if (!MoltingServiceEndpoint.IsValidApiKey(resolved.ApiKey))
            throw new AppException("Chưa cấu hình dịch vụ AI cua lột.", 503);
        using var request = new HttpRequestMessage(HttpMethod.Post,
            new Uri(GetServiceUri(resolved.BaseUrl), "api/v1/preview/compare"));
        request.Headers.Add("X-API-Key", resolved.ApiKey);
        AttachTunnelHeaders(request);
        request.Content = JsonContent.Create(new { previous, current });
        try
        {
            using var response = await httpClient.SendAsync(request, ct);
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge
                or HttpStatusCode.UnsupportedMediaType or HttpStatusCode.UnprocessableEntity)
                throw AppException.BadRequest("AI không đọc được cặp ảnh. Kiểm tra ảnh của hộp này.");
            if (!response.IsSuccessStatusCode)
                throw new AppException("Dịch vụ AI chưa sẵn sàng để so sánh ảnh tạm.", 503);
            var result = await response.Content.ReadFromJsonAsync<PreviewMoltResult>(cancellationToken: ct);
            static bool Valid(PreviewPrediction? p) => p is
                { Label: "normal" or "molt" or "uncertain", Confidence: >= 0 and <= 1, ObjectCount: >= 0 };
            if (result == null || string.IsNullOrWhiteSpace(result.ModelVersion) || result.ModelVersion.Length > 80
                || !Valid(result.Previous) || !Valid(result.Current)
                || result.Decision is not ("normal" or "review" or "newMolt" or "stillMolt"))
                throw new AppException("AI trả kết quả không hợp lệ.", 502);

            // A missing detection, uncertain result or contradictory verdict must never trigger a harvest.
            var supported = (result.Previous.Label, result.Current.Label, result.Decision) is
                ("normal", "molt", "newMolt") or ("molt", "molt", "stillMolt") or ("normal", "normal", "normal");
            return supported && result.Previous.ObjectCount > 0 && result.Current.ObjectCount > 0
                && result.Previous.Confidence >= 0.65m && result.Current.Confidence >= 0.65m
                ? result : result with { Decision = "review" };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new AppException("Dịch vụ AI hết thời gian chờ.", 503);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException)
        {
            throw new AppException("Chưa nhận được kết quả hợp lệ từ AI.", 502);
        }
    }

    public async Task<byte[]> GetAnnotationAsync(string annotatedImageUrl, CancellationToken ct = default)
    {
        var resolved = await ResolveAsync(ct);
        var serviceUri = GetServiceUri(resolved.BaseUrl);
        var apiKey = resolved.ApiKey;
        if (!MoltingServiceEndpoint.IsValidApiKey(apiKey))
            throw new AppException("Dịch vụ nhận diện cua lột chưa được cấu hình.", 503);
        if (!Uri.TryCreate(serviceUri, annotatedImageUrl, out var imageUri) ||
            imageUri.Scheme != serviceUri.Scheme ||
            imageUri.Authority != serviceUri.Authority ||
            !string.IsNullOrEmpty(imageUri.Query) ||
            !string.IsNullOrEmpty(imageUri.Fragment) ||
            !imageUri.AbsolutePath.StartsWith("/api/v1/annotations/", StringComparison.Ordinal) ||
            !Guid.TryParse(Path.GetFileName(imageUri.AbsolutePath), out _))
            throw new AppException("Dịch vụ nhận diện cua lột trả về URL ảnh không hợp lệ.", 502);

        using var request = new HttpRequestMessage(HttpMethod.Get, imageUri);
        request.Headers.Add("X-API-Key", apiKey);
        AttachTunnelHeaders(request);

        HttpResponseMessage response;
        try
        {
            response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (HttpRequestException)
        {
            throw new AppException("Không thể tải ảnh annotate từ dịch vụ nhận diện cua lột.", 503);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new AppException("Tải ảnh annotate từ dịch vụ nhận diện cua lột hết thời gian chờ.", 503);
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
                throw new AppException("Dịch vụ nhận diện cua lột chưa sẵn sàng.", 503);
            if (!response.IsSuccessStatusCode)
                throw new AppException($"Dịch vụ ảnh annotate trả về HTTP {(int)response.StatusCode}.", 502);
            if (!string.Equals(response.Content.Headers.ContentType?.MediaType, "image/jpeg", StringComparison.OrdinalIgnoreCase) ||
                response.Content.Headers.ContentLength is > 10 * 1024 * 1024)
                throw new AppException("Dịch vụ ảnh annotate trả về nội dung không hợp lệ.", 502);

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var output = new MemoryStream();
            var buffer = new byte[81920];
            var totalBytes = 0;
            while (true)
            {
                var read = await stream.ReadAsync(buffer, ct);
                if (read == 0) break;
                totalBytes += read;
                if (totalBytes > 10 * 1024 * 1024)
                    throw new AppException("Ảnh annotate vượt quá giới hạn 10 MB.", 502);
                await output.WriteAsync(buffer.AsMemory(0, read), ct);
            }
            if (totalBytes == 0)
                throw new AppException("Dịch vụ ảnh annotate trả về tệp rỗng.", 502);
            return output.ToArray();
        }
    }

    // 2026-12-04 13:50 (+07): kiểm tra cấu hình + /health/ready (không cần khóa); trả mô tả tiếng Việt chỉ ra chỗ nghẽn.
    public async Task<CrabMoltingServiceStatus> CheckAsync(CancellationToken ct = default)
    {
        var resolved = await ResolveAsync(ct);
        Uri serviceUri;
        try { serviceUri = GetServiceUri(resolved.BaseUrl); }
        catch (AppException)
        {
            return new(false, false, false, null,
                "Chưa có địa chỉ dịch vụ AI hợp lệ: nhập ở trang Thiết lập AI cua lột (cần https://, hoặc http://127.0.0.1 khi chạy local).",
                resolved.Source);
        }
        var endpoint = serviceUri.GetLeftPart(UriPartial.Authority);
        if (!MoltingServiceEndpoint.IsValidApiKey(resolved.ApiKey))
            return new(false, false, false, endpoint, "Chưa có khóa API hợp lệ (32–128 ký tự): nhập ở trang Thiết lập AI cua lột.", resolved.Source);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(serviceUri, "health/ready"));
            AttachTunnelHeaders(request);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
                return new(true, true, false, endpoint, $"Dịch vụ AI trả HTTP {(int)response.StatusCode} ở /health/ready.", resolved.Source);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
            var ready = json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("ready", out var flag) && flag.ValueKind == JsonValueKind.True;
            return ready
                ? new(true, true, true, endpoint, "Dịch vụ AI sẵn sàng.", resolved.Source,
                    json.RootElement.TryGetProperty("previewComparison", out var preview) && preview.ValueKind == JsonValueKind.True)
                : new(true, true, false, endpoint, "Dịch vụ AI chạy nhưng chưa sẵn sàng: thiếu model, sai SHA-256 hoặc khóa API ngắn hơn 32 ký tự.", resolved.Source);
        }
        catch (JsonException)
        {
            return new(true, true, false, endpoint, "Địa chỉ trả về nội dung không phải dịch vụ AI cua lột.", resolved.Source);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return new(true, false, false, endpoint, "BE không kết nối được tới dịch vụ AI. Kiểm tra dịch vụ đang chạy và địa chỉ (tunnel) truy cập được từ máy chủ BE.", resolved.Source);
        }
    }

    private async Task<Resolved> ResolveAsync(CancellationToken ct)
    {
        // A developer can run the model on this PC without replacing the shared farm endpoint.
        // Fail closed on a bad local URL so preview frames and the local key stay on this machine.
        var localUrl = configuration["CrabMoltingDetection:LocalBaseUrl"];
        if (environment?.IsDevelopment() == true && !string.IsNullOrWhiteSpace(localUrl))
            return MoltingServiceEndpoint.TryParseBaseUrl(localUrl, out var local) && local.IsLoopback
                ? new Resolved(localUrl, configuration["CrabMoltingDetection:LocalApiKey"], "local")
                : new Resolved(null, null, "local");

        var stored = settings is null ? null : await settings.GetAsync(ct);
        if (stored is not null)
            return new Resolved(stored.BaseUrl, stored.ApiKey, "database");
        var baseUrl = configuration["CrabMoltingDetection:BaseUrl"];
        var apiKey = configuration["CrabMoltingDetection:ApiKey"];
        var source = string.IsNullOrWhiteSpace(baseUrl) && string.IsNullOrWhiteSpace(apiKey) ? "none" : "config";
        return new Resolved(baseUrl, apiKey, source);
    }

    private static Uri GetServiceUri(string? configuredUri)
    {
        if (!MoltingServiceEndpoint.TryParseBaseUrl(configuredUri, out var uri))
            throw new AppException("Base URL của dịch vụ nhận diện cua lột chưa được cấu hình hợp lệ.", 503);

        return new Uri(uri.AbsoluteUri.TrimEnd('/') + "/", UriKind.Absolute);
    }

    private static void AttachTunnelHeaders(HttpRequestMessage request)
        => request.Headers.TryAddWithoutValidation("ngrok-skip-browser-warning", "1");
}

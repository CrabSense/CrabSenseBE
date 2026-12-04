using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;

namespace CrabSenseBE.Api.Services;

public sealed class CrabMoltingDetectionClient(
    HttpClient httpClient,
    IConfiguration configuration) : ICrabMoltingDetectionClient
{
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
        var serviceUri = GetServiceUri();
        var apiKey = configuration["CrabMoltingDetection:ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey) || apiKey.Length < 32)
            throw new AppException("Dịch vụ nhận diện cua lột chưa được cấu hình.", 503);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(serviceUri, "api/v1/detections"));
        request.Headers.Add("X-API-Key", apiKey);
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

    public async Task<byte[]> GetAnnotationAsync(string annotatedImageUrl, CancellationToken ct = default)
    {
        var serviceUri = GetServiceUri();
        var apiKey = configuration["CrabMoltingDetection:ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey) || apiKey.Length < 32)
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
        Uri serviceUri;
        try { serviceUri = GetServiceUri(); }
        catch (AppException)
        {
            return new(false, false, false, null,
                "Chưa cấu hình CrabMoltingDetection__BaseUrl trên máy chủ BE (cần https://, hoặc http://127.0.0.1 khi chạy local).");
        }
        var endpoint = serviceUri.GetLeftPart(UriPartial.Authority);
        var apiKey = configuration["CrabMoltingDetection:ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey) || apiKey.Length < 32)
            return new(false, false, false, endpoint, "Chưa cấu hình CrabMoltingDetection__ApiKey (tối thiểu 32 ký tự) trên máy chủ BE.");

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(serviceUri, "health/ready"));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
                return new(true, true, false, endpoint, $"Dịch vụ AI trả HTTP {(int)response.StatusCode} ở /health/ready.");
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
            var ready = json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("ready", out var flag) && flag.ValueKind == JsonValueKind.True;
            return ready
                ? new(true, true, true, endpoint, "Dịch vụ AI sẵn sàng.")
                : new(true, true, false, endpoint, "Dịch vụ AI chạy nhưng chưa sẵn sàng: thiếu model, sai SHA-256 hoặc khóa API ngắn hơn 32 ký tự.");
        }
        catch (JsonException)
        {
            return new(true, true, false, endpoint, "Địa chỉ trả về nội dung không phải dịch vụ AI cua lột.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return new(true, false, false, endpoint, "BE không kết nối được tới dịch vụ AI. Kiểm tra dịch vụ đang chạy và địa chỉ (tunnel) truy cập được từ máy chủ BE.");
        }
    }

    private Uri GetServiceUri()
    {
        var configuredUri = configuration["CrabMoltingDetection:BaseUrl"];
        if (string.IsNullOrWhiteSpace(configuredUri) ||
            !Uri.TryCreate(configuredUri, UriKind.Absolute, out var uri) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment) ||
            (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
            throw new AppException("Base URL của dịch vụ nhận diện cua lột chưa được cấu hình hợp lệ.", 503);

        return new Uri(uri.AbsoluteUri.TrimEnd('/') + "/", UriKind.Absolute);
    }
}

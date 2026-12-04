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
    private sealed record DetectionResponse(
        string Label,
        string PredictedLabel,
        decimal Confidence,
        string ModelVersion,
        string AnnotatedImageUrl,
        int ObjectCount,
        decimal? ClassifierMoltProbability,
        decimal? FusedMoltProbability,
        IReadOnlyList<CrabMoltingObjectDetection>? Detections);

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
                result.ObjectCount is < 0 or > 100 ||
                result.Detections is null ||
                result.Detections.Count != result.ObjectCount ||
                (result.ObjectCount == 0
                    ? result.ClassifierMoltProbability is not null || result.FusedMoltProbability is not null
                    : result.ClassifierMoltProbability is null or < 0 or > 1 ||
                      result.FusedMoltProbability is null or < 0 or > 1) ||
                result.Detections.Any(detection =>
                    detection is null ||
                    detection.ClassName != "object" ||
                    detection.Confidence is < 0 or > 1 ||
                    detection.Xyxy is not { Length: 4 } ||
                    detection.Xyxy.Any(value => !double.IsFinite(value)) ||
                    detection.Xyxy[2] <= detection.Xyxy[0] ||
                    detection.Xyxy[3] <= detection.Xyxy[1]) ||
                !Uri.TryCreate(serviceUri, result.AnnotatedImageUrl, out var annotatedUri) ||
                annotatedUri.Scheme != serviceUri.Scheme ||
                annotatedUri.Authority != serviceUri.Authority ||
                !annotatedUri.AbsolutePath.StartsWith("/api/v1/annotations/", StringComparison.Ordinal))
                throw new AppException("Dịch vụ nhận diện cua lột trả về kết quả không hợp lệ.", 502);

            return new CrabMoltingDetectionResult(
                result.Label,
                result.PredictedLabel,
                result.Confidence,
                result.ModelVersion,
                annotatedUri.AbsoluteUri,
                result.ObjectCount,
                result.ClassifierMoltProbability,
                result.FusedMoltProbability,
                result.Detections);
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

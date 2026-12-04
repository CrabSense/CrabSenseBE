namespace CrabSenseBE.Application.Interfaces;

public sealed record CrabMoltingDetectionResult(
    string Label,
    string PredictedLabel,
    decimal Confidence,
    string ModelVersion,
    string AnnotatedImageUrl);

// 2026-12-04 13:50 (+07): kết quả kiểm tra kết nối dịch vụ AI cua lột cho trang thiết lập của quản trị hệ thống.
public sealed record CrabMoltingServiceStatus(bool Configured, bool Reachable, bool Ready, string? Endpoint, string Message);

public interface ICrabMoltingDetectionClient
{
    /// <summary>Kiểm tra cấu hình và gọi /health/ready của dịch vụ AI; không ném lỗi khi dịch vụ tắt.</summary>
    Task<CrabMoltingServiceStatus> CheckAsync(CancellationToken ct = default);

    Task<CrabMoltingDetectionResult> DetectAsync(
        Stream image,
        string fileName,
        string contentType,
        CancellationToken ct = default);

    Task<byte[]> GetAnnotationAsync(
        string annotatedImageUrl,
        CancellationToken ct = default);
}

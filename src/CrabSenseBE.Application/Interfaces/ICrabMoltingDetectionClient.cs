namespace CrabSenseBE.Application.Interfaces;

// 2026-12-04 13:40 (+07): bản hybrid trả thêm số object, xác suất classifier/fusion và khung detector (mặc định rỗng với bản cũ).
public sealed record CrabMoltingBox(string ClassName, decimal Confidence, double[] Xyxy);

public sealed record CrabMoltingDetectionResult(
    string Label,
    string PredictedLabel,
    decimal Confidence,
    string ModelVersion,
    string AnnotatedImageUrl,
    int ObjectCount = 0,
    decimal? ClassifierMoltProbability = null,
    decimal? FusedMoltProbability = null,
    IReadOnlyList<CrabMoltingBox>? Detections = null);

// 2026-12-04 13:50 (+07): kết quả kiểm tra kết nối dịch vụ AI cua lột cho trang thiết lập của quản trị hệ thống.
// 2026-12-04 13:52 (+07): thêm Source ("database" | "config" | "none") để FE biết cấu hình đang lấy từ đâu.
public sealed record CrabMoltingServiceStatus(bool Configured, bool Reachable, bool Ready, string? Endpoint,
    string Message, string Source = "none", bool PreviewComparison = false);

public sealed record PreviewPrediction(string Label, decimal Confidence, int ObjectCount);
public sealed record PreviewMoltResult(string Decision, PreviewPrediction Previous, PreviewPrediction Current, string ModelVersion);

public interface ICrabMoltingDetectionClient
{
    /// <summary>Kiểm tra cấu hình và gọi /health/ready của dịch vụ AI; không ném lỗi khi dịch vụ tắt.</summary>
    Task<CrabMoltingServiceStatus> CheckAsync(CancellationToken ct = default);

    Task<PreviewMoltResult> ComparePreviewAsync(byte[] previous, byte[] current, CancellationToken ct = default);

    Task<CrabMoltingDetectionResult> DetectAsync(
        Stream image,
        string fileName,
        string contentType,
        CancellationToken ct = default);

    Task<byte[]> GetAnnotationAsync(
        string annotatedImageUrl,
        CancellationToken ct = default);
}

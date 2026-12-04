namespace CrabSenseBE.Application.Interfaces;

// 2026-12-04 13:52 (+07): cấu hình dịch vụ AI cua lột lưu từ trang FE (ưu tiên hơn biến môi trường khi có).
public sealed record MoltingServiceConnection(string BaseUrl, string ApiKey, DateTime UpdatedAt);

public interface IMoltingServiceSettingsStore
{
    /// <summary>Trả cấu hình đã lưu, hoặc null nếu chưa lưu (khi đó dùng biến môi trường).</summary>
    Task<MoltingServiceConnection?> GetAsync(CancellationToken ct = default);

    Task SaveAsync(string baseUrl, string apiKey, Guid? userId, CancellationToken ct = default);

    Task ClearAsync(CancellationToken ct = default);
}

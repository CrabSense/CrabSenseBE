namespace CrabSenseBE.Application.Common;

// 2026-12-04 13:50 (+07): tách quy tắc kiểm tra địa chỉ dịch vụ AI cua lột để dùng chung cho cấu hình env và cấu hình lưu từ FE.
public static class MoltingServiceEndpoint
{
    public const int MinApiKeyLength = 32;
    public const int MaxApiKeyLength = 128;
    public const int MaxBaseUrlLength = 300;

    /// <summary>Chỉ chấp nhận https, hoặc http tới loopback; không userinfo/query/fragment.</summary>
    public static bool TryParseBaseUrl(string? value, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaxBaseUrlLength) return false;
        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var parsed)) return false;
        if (!string.IsNullOrEmpty(parsed.UserInfo) ||
            !string.IsNullOrEmpty(parsed.Query) ||
            !string.IsNullOrEmpty(parsed.Fragment) ||
            (parsed.Scheme != Uri.UriSchemeHttps && !(parsed.Scheme == Uri.UriSchemeHttp && parsed.IsLoopback)))
            return false;
        uri = parsed;
        return true;
    }

    public static bool IsValidApiKey(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length is >= MinApiKeyLength and <= MaxApiKeyLength;
}

namespace CrabSenseBE.Domain.Entities;

// 2026-12-04 13:53 (+07): bảng một dòng (Id = 1) lưu địa chỉ và khóa API (đã mã hóa) của dịch vụ AI cua lột.
public class MoltingServiceSetting
{
    public int Id { get; set; } = 1;
    public string BaseUrl { get; set; } = string.Empty;
    public byte[] ApiKeyCipher { get; set; } = [];
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
}

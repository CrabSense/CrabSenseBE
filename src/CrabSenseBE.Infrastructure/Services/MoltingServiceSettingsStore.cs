using Microsoft.Extensions.Configuration;
using System.Security.Cryptography;
using System.Text;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Infrastructure.Services;

// 2026-12-04 13:54 (+07): lưu cấu hình dịch vụ AI cua lột vào DB; khóa API được mã hóa AES-GCM bằng khóa dẫn xuất từ Jwt:Secret.
// Đổi Jwt:Secret làm khóa cũ không giải mã được: quản trị nhập lại khóa trên trang Thiết lập.
public sealed class MoltingServiceSettingsStore(AppDbContext db, IConfiguration configuration) : IMoltingServiceSettingsStore
{
    private const int SettingId = 1;
    private static readonly byte[] KeyInfo = Encoding.UTF8.GetBytes("crabsense.molting-service.api-key.v1");

    public async Task<MoltingServiceConnection?> GetAsync(CancellationToken ct = default)
    {
        var row = await db.MoltingServiceSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == SettingId, ct);
        if (row is null || row.ApiKeyCipher.Length == 0 || string.IsNullOrWhiteSpace(row.BaseUrl))
            return null;
        var plaintext = BackupOffsiteEncryption.Decrypt(row.ApiKeyCipher, DeriveKey());
        try
        {
            return new MoltingServiceConnection(row.BaseUrl, Encoding.UTF8.GetString(plaintext), row.UpdatedAt);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public async Task SaveAsync(string baseUrl, string apiKey, Guid? userId, CancellationToken ct = default)
    {
        var cipher = BackupOffsiteEncryption.Encrypt(Encoding.UTF8.GetBytes(apiKey), DeriveKey());
        var row = await db.MoltingServiceSettings.FirstOrDefaultAsync(x => x.Id == SettingId, ct);
        if (row is null)
        {
            row = new MoltingServiceSetting { Id = SettingId };
            db.MoltingServiceSettings.Add(row);
        }
        row.BaseUrl = baseUrl;
        row.ApiKeyCipher = cipher;
        row.UpdatedAt = DateTime.UtcNow;
        row.UpdatedByUserId = userId;
        await db.SaveChangesAsync(ct);
    }

    public async Task ClearAsync(CancellationToken ct = default)
    {
        await db.MoltingServiceSettings.Where(x => x.Id == SettingId).ExecuteDeleteAsync(ct);
    }

    private byte[] DeriveKey()
    {
        var secret = configuration["Jwt:Secret"]
            ?? throw new InvalidOperationException("Jwt:Secret not configured");
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(secret), 32, info: KeyInfo);
    }
}

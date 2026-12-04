using System.Text;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

// 2026-12-03 19:30 (+07): thêm nhãn thứ 3 "none" (không thấy cua); chỉ còn 3 lớp: none / normal / molt.
// 2026-12-03 18:45 (+07): lưu ảnh huấn luyện (bình thường / lột) lên Drive, thư mục 11_DuLieuHuanLuyen.
// Ảnh không gắn hộp hay cua nên không ai mở được qua /api/media; xem trực tiếp trong Drive.
public sealed record TrainingImageDto(Guid Id, string Label, string FileName, long SizeBytes, DateTime CreatedAt = default, string? Note = null);
public sealed record TrainingSummaryDto(int Normal, int Molt, int None = 0);
// 2026-12-04 13:40 (+07): kết quả thử model trên một ảnh huấn luyện (không ghi vào lịch sử AI).
public sealed record TrainingPredictionDto(
    string Label, string PredictedLabel, decimal Confidence, string ModelVersion,
    int ObjectCount, decimal? ClassifierMoltProbability, decimal? FusedMoltProbability);

public sealed class TrainingImageService(
    IUnitOfWork uow, IMediaStorageService storage, ICurrentUserService currentUser)
{
    public const int MaxBytes = 3 * 1024 * 1024;
    public const string NotesPrefix = "training:";

    public static string? NormalizeLabel(string? label) => label?.Trim().ToLowerInvariant() switch
    {
        "normal" => "normal",
        "molt" => "molt",
        "none" => "none",
        _ => null
    };

    /// <summary>Ghi chú vào tên file: chỉ chữ, số, gạch; tối đa 24 ký tự.</summary>
    public static string CleanNote(string? note)
    {
        var builder = new StringBuilder();
        foreach (var ch in (note ?? string.Empty).Trim())
            builder.Append(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' ? ch : '-');
        var text = builder.ToString().Trim('-');
        return text.Length > 24 ? text[..24].Trim('-') : text;
    }

    public async Task<TrainingImageDto> UploadAsync(
        string? labelText, string? note, Stream data, CancellationToken ct = default)
    {
        var label = NormalizeLabel(labelText)
            ?? throw AppException.BadRequest("Nhãn phải là normal, molt hoặc none.");
        using var buffer = new MemoryStream();
        await data.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();
        if (bytes.Length == 0 || bytes.Length > MaxBytes)
            throw AppException.BadRequest("Ảnh phải có nội dung và không quá 3 MB.");
        if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8 || bytes[2] != 0xFF)
            throw AppException.BadRequest("Chỉ nhận ảnh JPEG.");

        var tail = CleanNote(note);
        var stamp = DateTime.UtcNow.AddHours(7).ToString("yyyyMMdd-HHmmss-fff");
        var name = FilePrefix(label) + stamp + "_" + Guid.NewGuid().ToString("N")[..4]
            + (tail.Length > 0 ? "_" + tail : "") + ".jpg";
        buffer.Position = 0;
        // Thư mục công khai, file nhỏ qua Apps Script: cùng đường với ảnh khung ray (VPS chưa có Shared Drive).
        var stored = await storage.UploadAsync(
            buffer, name, "image/jpeg", MediaStorageLayout.TrainingImages(label), ct, publicRead: true);
        try
        {
            var asset = new MediaAsset
            {
                Category = "image",
                FileName = name,
                ContentType = "image/jpeg",
                SizeBytes = stored.SizeBytes,
                Provider = storage.ProviderName,
                StorageKey = stored.StorageKey,
                WebViewLink = stored.WebViewLink,
                Notes = NotesPrefix + label + (tail.Length > 0 ? ":" + tail : ""),
                UploadedBy = currentUser.UserId
            };
            await uow.MediaAssets.AddAsync(asset, ct);
            await uow.SaveChangesAsync(ct);
            return Map(asset);
        }
        catch
        {
            await storage.DeleteAsync(stored.StorageKey, CancellationToken.None);
            throw;
        }
    }

    public async Task<TrainingSummaryDto> SummaryAsync(CancellationToken ct = default)
    {
        var normal = await uow.MediaAssets.CountAsync(
            x => x.Notes != null && x.Notes.StartsWith(NotesPrefix + "normal"), ct);
        var molt = await uow.MediaAssets.CountAsync(
            x => x.Notes != null && x.Notes.StartsWith(NotesPrefix + "molt"), ct);
        var none = await uow.MediaAssets.CountAsync(
            x => x.Notes != null && x.Notes.StartsWith(NotesPrefix + "none"), ct);
        return new TrainingSummaryDto(normal, molt, none);
    }

    private static string LabelOf(MediaAsset asset) =>
        asset.Notes!.StartsWith(NotesPrefix + "molt", StringComparison.Ordinal) ? "molt"
        : asset.Notes.StartsWith(NotesPrefix + "none", StringComparison.Ordinal) ? "none" : "normal";

    public static string FilePrefix(string label) => label switch
    {
        "molt" => "lot_",
        "none" => "khong_cua_",
        _ => "binh_thuong_"
    };

    private static string StripPrefix(string fileName)
    {
        foreach (var prefix in new[] { "lot_", "binh_thuong_", "khong_cua_" })
            if (fileName.StartsWith(prefix, StringComparison.Ordinal)) return fileName[prefix.Length..];
        return fileName;
    }

    private static string? NoteOf(MediaAsset asset)
    {
        var parts = asset.Notes!.Split(':', 3);
        return parts.Length == 3 && parts[2].Length > 0 ? parts[2] : null;
    }

    private static TrainingImageDto Map(MediaAsset asset)
        => new(asset.Id, LabelOf(asset), asset.FileName, asset.SizeBytes, asset.CreatedAt, NoteOf(asset));

    private async Task<MediaAsset> FindAsync(Guid id, CancellationToken ct)
    {
        var asset = await uow.MediaAssets.GetByIdAsync(id, ct);
        if (asset?.Notes is null || !asset.Notes.StartsWith(NotesPrefix, StringComparison.Ordinal))
            throw AppException.NotFound("TrainingImage");
        return asset;
    }

    /// <summary>Danh sách mới nhất trước; lọc theo nhãn nếu có.</summary>
    public async Task<IReadOnlyList<TrainingImageDto>> ListAsync(
        string? labelText, int skip = 0, int take = 60, CancellationToken ct = default)
    {
        var label = string.IsNullOrWhiteSpace(labelText) ? null
            : NormalizeLabel(labelText) ?? throw AppException.BadRequest("Nhãn phải là normal, molt hoặc none.");
        var prefix = NotesPrefix + (label ?? "");
        var rows = await uow.MediaAssets.Query().AsNoTracking()
            .Where(x => x.Notes != null && x.Notes.StartsWith(prefix))
            .OrderByDescending(x => x.CreatedAt)
            .Skip(Math.Max(0, skip)).Take(Math.Clamp(take, 1, 200))
            .ToListAsync(ct);
        return rows.Select(Map).ToList();
    }

    /// <summary>Tải ảnh về để xem (qua BE, vì thư mục Drive có thể không công khai với trình duyệt).</summary>
    public async Task<Stream> OpenAsync(Guid id, CancellationToken ct = default)
        => await storage.DownloadAsync((await FindAsync(id, ct)).StorageKey, ct);

    /// <summary>Đổi nhãn: kho Drive không có thao tác di chuyển nên tải ảnh, lưu sang thư mục nhãn mới rồi xóa bản cũ.</summary>
    public async Task<TrainingImageDto> RelabelAsync(Guid id, string? labelText, CancellationToken ct = default)
    {
        var label = NormalizeLabel(labelText)
            ?? throw AppException.BadRequest("Nhãn phải là normal, molt hoặc none.");
        var asset = await FindAsync(id, ct);
        if (LabelOf(asset) == label)
            return Map(asset);
        await using var source = await storage.DownloadAsync(asset.StorageKey, ct);
        using var buffer = new MemoryStream();
        await source.CopyToAsync(buffer, ct);
        buffer.Position = 0;
        var tail = NoteOf(asset);
        var name = FilePrefix(label) + StripPrefix(asset.FileName);
        var stored = await storage.UploadAsync(
            buffer, name, "image/jpeg", MediaStorageLayout.TrainingImages(label), ct, publicRead: true);
        var oldKey = asset.StorageKey;
        try
        {
            asset.StorageKey = stored.StorageKey;
            asset.WebViewLink = stored.WebViewLink;
            asset.FileName = name;
            asset.SizeBytes = stored.SizeBytes;
            asset.Notes = NotesPrefix + label + (tail is null ? "" : ":" + tail);
            uow.MediaAssets.Update(asset);
            await uow.SaveChangesAsync(ct);
        }
        catch
        {
            await storage.DeleteAsync(stored.StorageKey, CancellationToken.None);
            throw;
        }
        // Bản cũ không xóa được thì chỉ còn thừa một file trong Drive; bản ghi đã đúng nhãn.
        try { await storage.DeleteAsync(oldKey, ct); } catch (Exception) { /* để người quản lý dọn trong Drive */ }
        return Map(asset);
    }

    public async Task<TrainingPredictionDto> PredictAsync(
        Guid id, ICrabMoltingDetectionClient detector, CancellationToken ct = default)
    {
        var asset = await FindAsync(id, ct);
        await using var image = await storage.DownloadAsync(asset.StorageKey, ct);
        var result = await detector.DetectAsync(image, asset.FileName, "image/jpeg", ct);
        return new TrainingPredictionDto(LabelOf(asset), result.PredictedLabel, result.Confidence, result.ModelVersion,
            result.ObjectCount, result.ClassifierMoltProbability, result.FusedMoltProbability);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var asset = await FindAsync(id, ct);
        // 2026-12-03 19:25 (+07): Drive trả 403 (file do Apps Script tạo, service account không có quyền xóa)
        // thì vẫn gỡ ảnh khỏi danh sách; file thừa trong Drive để quản lý dọn tay. Trước đây lỗi 403 làm không xóa được.
        try { await storage.DeleteAsync(asset.StorageKey, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { /* file còn lại trong Drive */ }
        uow.MediaAssets.Remove(asset);
        await uow.SaveChangesAsync(ct);
    }
}

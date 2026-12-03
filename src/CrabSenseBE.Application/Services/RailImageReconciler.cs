using System.Text.RegularExpressions;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Services;

// 2026-11-29 23:04 (+07): đối soát ảnh khung ray: tệp có trong kho (Google Drive hoặc máy) nhưng cơ sở dữ liệu
// chưa có bản ghi. Mặc định chỉ liệt kê. Khi áp dụng chỉ gắn lại ảnh cho lượt đang thiếu ảnh.
// Không bao giờ xóa tệp: thư mục có thể dùng chung với cơ sở dữ liệu khác.

/// <summary>
/// State: recoverable (gắn lại được), recovered (vừa gắn), waiting (lượt còn mở, kiosk sẽ gửi lại),
/// too_new (mới lưu, có thể đang xử lý), duplicate (lượt đã có ảnh), closed (lượt không nhận ảnh bù),
/// unknown_run (không có lượt này trong cơ sở dữ liệu), broken (tệp hỏng hoặc không đọc được).
/// </summary>
public sealed record RailOrphanFile(
    string StorageKey, string FileName, long SizeBytes, DateTime StoredAtUtc,
    Guid RunId, Guid? RailId, Guid? BoxId, string State, Guid? MediaAssetId = null);

public sealed record RailReconcileReport(
    bool Applied, int FilesChecked, int WithoutRecord, int Recoverable, int Recovered,
    IReadOnlyList<RailOrphanFile> Items);

public sealed class RailImageReconciler
{
    /// <summary>Tệp mới hơn mốc này có thể đang được lưu bản ghi, chưa xét.</summary>
    public static readonly TimeSpan MinimumAge = TimeSpan.FromMinutes(10);

    private const int MaxImageBytes = 20 * 1024 * 1024;

    private static readonly Regex RailName = new(
        @"(?:^|_)rail-([0-9a-fA-F]{32})\.(jpg|png|webp)$", RegexOptions.CultureInvariant);

    private readonly IUnitOfWork _uow;
    private readonly IMediaStorageService _storage;
    private readonly RailDesk _desk;

    public RailImageReconciler(IUnitOfWork uow, IMediaStorageService storage, RailDesk desk)
    {
        _uow = uow;
        _storage = storage;
        _desk = desk;
    }

    public async Task<RailReconcileReport> RunAsync(
        bool apply, CancellationToken ct = default, DateTime? now = null)
    {
        if (_storage is not IMediaStorageInventory inventory)
            throw AppException.BadRequest(
                $"Kho lưu {_storage.ProviderName} chưa hỗ trợ liệt kê tệp để đối soát.");
        var files = await inventory.ListFilesAsync(name => RailName.IsMatch(name), ct);
        var keys = files.Select(f => f.StorageKey).ToList();
        var recorded = (await _uow.MediaAssets.FindAsync(x => keys.Contains(x.StorageKey), ct))
            .Select(x => x.StorageKey)
            .ToHashSet(StringComparer.Ordinal);

        var limit = (now ?? DateTime.UtcNow) - MinimumAge;
        var items = new List<RailOrphanFile>();
        var taken = new HashSet<Guid>();
        // Một lượt có nhiều tệp thì lấy tệp mới nhất còn nguyên vẹn.
        foreach (var file in files.Where(f => !recorded.Contains(f.StorageKey))
                     .OrderByDescending(f => f.StoredAtUtc))
        {
            var name = RailName.Match(file.FileName);
            var runId = Guid.ParseExact(name.Groups[1].Value, "N");
            var run = await _uow.RailCaptureRuns.GetByIdAsync(runId, ct);
            var item = new RailOrphanFile(
                file.StorageKey, file.FileName, file.SizeBytes, file.StoredAtUtc,
                runId, run?.CameraRailId, run?.BoxId, "unknown_run");
            if (run is null)
                items.Add(item);
            else if (taken.Contains(runId) || run.MediaAssetId != null)
                items.Add(item with { State = "duplicate" });
            else if (file.StoredAtUtc > limit)
                items.Add(item with { State = "too_new" });
            else if (run.FinishedAt == null)
                items.Add(item with { State = "waiting" });
            else if (!RailDesk.CanRecover(run))
                items.Add(item with { State = "closed" });
            else if (await ReadPictureAsync(file, ct) is not { } picture)
                items.Add(item with { State = "broken" });
            else
            {
                taken.Add(runId);
                if (!apply)
                {
                    items.Add(item with { State = "recoverable" });
                    continue;
                }
                var asset = new MediaAsset
                {
                    Category = "image",
                    FileName = $"rail-{runId:N}.{name.Groups[2].Value}",
                    ContentType = picture.ContentType,
                    SizeBytes = picture.Size,
                    Provider = _storage.ProviderName,
                    StorageKey = file.StorageKey,
                    Notes = RailDesk.RunMark(runId)
                };
                items.Add(await _desk.RecoverImageAsync(runId, asset, ct)
                    ? item with { State = "recovered", MediaAssetId = asset.Id }
                    : item with { State = "closed" });
            }
        }
        return new RailReconcileReport(
            apply, files.Count, items.Count,
            items.Count(i => i.State == "recoverable"),
            items.Count(i => i.State == "recovered"),
            items);
    }

    // Tải thử tệp: chỉ gắn lại ảnh đọc được và còn đủ nội dung.
    private async Task<(string ContentType, long Size)?> ReadPictureAsync(
        StoredMediaFile file, CancellationToken ct)
    {
        if (file.SizeBytes > MaxImageBytes)
            return null;
        try
        {
            await using var source = await _storage.DownloadAsync(file.StorageKey, ct);
            using var buffer = new MemoryStream();
            await source.CopyToAsync(buffer, ct);
            var bytes = buffer.ToArray();
            if (bytes.Length is 0 or > MaxImageBytes)
                return null;
            var type = TypeOf(bytes);
            return type is null ? null : (type, bytes.Length);
        }
        catch (Exception ex) when (ex is IOException or AppException or HttpRequestException)
        {
            return null;
        }
    }

    private static string? TypeOf(byte[] b)
    {
        if (b.Length > 4 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF && b[^2] == 0xFF && b[^1] == 0xD9)
            return "image/jpeg";
        if (b.AsSpan().StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
            return "image/png";
        if (b.Length >= 12 && b.AsSpan(0, 4).SequenceEqual("RIFF"u8) && b.AsSpan(8, 4).SequenceEqual("WEBP"u8))
            return "image/webp";
        return null;
    }
}

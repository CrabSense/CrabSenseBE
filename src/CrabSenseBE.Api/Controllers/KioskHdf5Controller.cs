using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using CrabSenseBE.Api.Services;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Api.Controllers;

[ApiController]
[Authorize(Roles = AppRoles.FarmManageWithPlatform)]
[Route("api/kiosk-archives")]
public sealed class KioskHdf5Controller(
    AppDbContext db, IStorageService storage, IKioskProvisioningService kiosks,
    IUnitOfWork uow, ICurrentUserService currentUser, IConfiguration configuration) : ControllerBase
{
    private const string Bucket = "crabsense-hdf5";
    private const int MaxBytes = 32 * 1024 * 1024;
    private const int MaxSamplesBytes = 12 * 1024 * 1024;
    private const int MaxCompressedSamplesBytes = MaxSamplesBytes + 65536;
    private static readonly JsonSerializerOptions SampleJson = new(JsonSerializerDefaults.Web) { MaxDepth = 8 };
    private readonly FarmAreaScope _scope = new(uow, currentUser);

    public sealed record PolicyRequest(bool Enabled, bool IncludeSensors, bool IncludeUps,
        int IntervalMinutes, int MaxFileMiB, int KeepLocalDays, Guid ExpectedVersion, bool IncludeWaterBench = false);
    public sealed record AppliedRequest(Guid Version, int PendingFiles, long QueuedSamples,
        long? LocalFreeBytes, DateTimeOffset? OldestSampleAt, DateTimeOffset? LastUploadAt);
    public sealed record ApplyFailure(Guid Version, string Code);

    [HttpGet("policies/{kioskId:guid}")]
    public async Task<IActionResult> Policy(Guid kioskId, CancellationToken ct)
    {
        var kiosk = await FindKioskAsync(kioskId, ct);
        await _scope.EnsureReadAsync(kiosk.FarmingAreaId, ct);
        return Ok(ApiResponse<object>.Ok(await PolicyViewAsync(kiosk, await FindPolicyAsync(kiosk.Id, ct), ct)));
    }

    [HttpPut("policies/{kioskId:guid}")]
    public async Task<IActionResult> SavePolicy(Guid kioskId, PolicyRequest request, CancellationToken ct)
    {
        var kiosk = await FindKioskAsync(kioskId, ct);
        await RequireArchiveManagementAsync(kiosk.FarmingAreaId, ct);
        if (request.IntervalMinutes is not (5 or 15 or 30 or 60 or 120 or 360 or 720 or 1440)
            || request.MaxFileMiB is < 1 or > 32 || request.KeepLocalDays is < 1 or > 90
            || request.Enabled && !request.IncludeSensors && !request.IncludeUps && !request.IncludeWaterBench)
            throw AppException.BadRequest("Kiểm tra nguồn dữ liệu, chu kỳ đóng file, dung lượng và thời hạn giữ.");

        var policy = await FindPolicyAsync(kiosk.Id, ct);
        if ((policy?.Version ?? Guid.Empty) != request.ExpectedVersion)
            throw AppException.Conflict("Cấu hình đã thay đổi. Tải lại rồi lưu lại.");
        if (policy is null)
        {
            policy = new KioskArchivePolicy { Id = kiosk.Id };
            db.KioskArchivePolicies.Add(policy);
        }
        policy.Enabled = request.Enabled;
        policy.IncludeSensors = request.IncludeSensors;
        policy.IncludeUps = request.IncludeUps;
        policy.IncludeWaterBench = request.IncludeWaterBench;
        policy.IntervalMinutes = request.IntervalMinutes;
        policy.MaxFileMiB = request.MaxFileMiB;
        policy.KeepLocalDays = request.KeepLocalDays;
        policy.Version = Guid.NewGuid();
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            throw AppException.Conflict("Cấu hình đã thay đổi. Tải lại rồi lưu lại.");
        }
        return Ok(ApiResponse<object>.Ok(await PolicyViewAsync(kiosk, policy, ct)));
    }

    [HttpPost("policies/{kioskId:guid}/test-file")]
    public async Task<IActionResult> RequestTestFile(Guid kioskId, CancellationToken ct)
    {
        var kiosk = await FindKioskAsync(kioskId, ct);
        await RequireArchiveManagementAsync(kiosk.FarmingAreaId, ct);
        var policy = await FindPolicyAsync(kiosk.Id, ct);
        if (policy is not { Enabled: true })
            throw AppException.Conflict("Bật và lưu cấu hình HDF5 trước khi yêu cầu file thử.");
        if (policy.RequestedSealId is null || await TestFileReceivedAsync(kiosk.Id, policy.RequestedSealId.Value, ct))
        {
            policy.RequestedSealId = Guid.NewGuid();
            await db.SaveChangesAsync(ct);
        }
        return Ok(ApiResponse<object>.Ok(await PolicyViewAsync(kiosk, policy, ct)));
    }

    [AllowAnonymous]
    [HttpGet("edge/policy")]
    public async Task<IActionResult> EdgePolicy(CancellationToken ct)
    {
        var kiosk = await AuthenticatedKioskAsync(ct);
        return Ok(ApiResponse<object>.Ok(await PolicyViewAsync(kiosk, await FindPolicyAsync(kiosk.Id, ct), ct)));
    }

    [AllowAnonymous]
    [HttpPost("edge/applied")]
    public async Task<IActionResult> Applied(AppliedRequest request, CancellationToken ct)
    {
        var kiosk = await AuthenticatedKioskAsync(ct);
        var policy = await FindPolicyAsync(kiosk.Id, ct);
        if (policy is null || policy.Version != request.Version)
            throw AppException.Conflict("Cấu hình đã đổi. Kiosk cần lấy lại cấu hình.");
        if (request.PendingFiles < 0 || request.QueuedSamples < 0 || request.LocalFreeBytes < 0)
            throw AppException.BadRequest("Số liệu hàng đợi HDF5 không hợp lệ.");
        if (policy.AppliedVersion != policy.Version)
        {
            policy.AppliedVersion = policy.Version;
            policy.AppliedAt = DateTime.UtcNow;
        }
        policy.PendingFiles = request.PendingFiles;
        policy.QueuedSamples = request.QueuedSamples;
        policy.LocalFreeBytes = request.LocalFreeBytes;
        policy.OldestSampleAt = request.OldestSampleAt?.UtcDateTime;
        policy.LastUploadAt = request.LastUploadAt?.UtcDateTime;
        policy.LastReportAt = DateTime.UtcNow;
        policy.FailedVersion = null;
        await db.SaveChangesAsync(ct);
        return Ok(ApiResponse.Ok("Kiosk đã áp dụng cấu hình."));
    }

    [AllowAnonymous]
    [HttpPost("edge/apply-failure")]
    public async Task<IActionResult> ReportApplyFailure(ApplyFailure request, CancellationToken ct)
    {
        var kiosk = await AuthenticatedKioskAsync(ct);
        var policy = await FindPolicyAsync(kiosk.Id, ct);
        if (policy is null || policy.Version != request.Version)
            throw AppException.Conflict("Cấu hình đã đổi. Kiosk cần lấy lại cấu hình.");
        policy.LastApplyError = request.Code switch
        {
            "invalid-policy" => "Kiosk nhận cấu hình HDF5 không hợp lệ.",
            "archive-directory" => "Kiosk không mở hoặc ghi được thư mục HDF5.",
            "local-database" => "Kiosk không lưu được cấu hình vào SQLite.",
            _ => throw AppException.BadRequest("Mã lỗi HDF5 không hợp lệ.")
        };
        policy.FailedVersion = policy.Version;
        policy.LastReportAt = policy.LastApplyErrorAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return Ok(ApiResponse.Ok("Đã ghi nhận lỗi áp dụng HDF5."));
    }

    [AllowAnonymous]
    [HttpPost("edge/files/{fileId:guid}")]
    [RequestSizeLimit(MaxBytes + MaxSamplesBytes + 65536)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxBytes + MaxSamplesBytes + 65536)]
    public async Task<IActionResult> Upload(Guid fileId, [FromForm] string sha256, IFormFile file,
        IFormFile samples, CancellationToken ct)
    {
        var kiosk = await AuthenticatedKioskAsync(ct);
        if (fileId == Guid.Empty || file.Length is <= 0 or > MaxBytes || samples.Length is <= 0 or > MaxSamplesBytes
            || !ValidChecksum(sha256))
            throw AppException.BadRequest("ID, kích thước hoặc SHA-256 của file không hợp lệ.");

        await using var stream = new MemoryStream((int)file.Length);
        await file.CopyToAsync(stream, ct);
        var digest = Checksum(stream);
        if (!string.Equals(sha256, digest, StringComparison.OrdinalIgnoreCase))
            throw AppException.BadRequest("SHA-256 của file không khớp.");
        var existing = await FindArchiveAsync(kiosk.Id, fileId, ct);
        if (existing is not null)
            return Receipt(existing, digest);

        await using var rawSamples = samples.OpenReadStream();
        var rows = await ReadSamplesAsync(rawSamples, ct);
        using var canonical = new MemoryStream();
        KioskHdf5Reader.WriteCanonical(canonical, rows);
        if (canonical.Length != stream.Length || Checksum(canonical) != digest)
            throw AppException.BadRequest("File HDF5 không khớp mẫu Kiosk khai báo.");
        return await StoreArchiveAsync(kiosk, fileId, digest, rows, canonical, ct);
    }

    [AllowAnonymous]
    [HttpPost("edge/files/{fileId:guid}/samples")]
    [Consumes("application/gzip")]
    [RequestSizeLimit(MaxCompressedSamplesBytes)]
    public async Task<IActionResult> UploadCompressed(Guid fileId,
        [FromHeader(Name = "X-Hdf5-Sha256")] string sha256, CancellationToken ct)
    {
        var kiosk = await AuthenticatedKioskAsync(ct);
        if (fileId == Guid.Empty || !ValidChecksum(sha256) || Request.ContentLength is <= 0 or > MaxCompressedSamplesBytes)
            throw AppException.BadRequest("ID, kích thước hoặc SHA-256 của gói mẫu không hợp lệ.");

        using var raw = new MemoryStream();
        try
        {
            await using var gzip = new GZipStream(Request.Body, CompressionMode.Decompress, leaveOpen: true);
            var buffer = new byte[65536];
            int count;
            while ((count = await gzip.ReadAsync(buffer, ct)) > 0)
            {
                if (raw.Length + count > MaxSamplesBytes)
                    throw new AppException("Gói mẫu HDF5 vượt giới hạn sau khi giải nén.", 413);
                raw.Write(buffer, 0, count);
            }
        }
        catch (InvalidDataException) { throw AppException.BadRequest("Gói mẫu HDF5 không phải gzip hợp lệ."); }

        raw.Position = 0;
        var rows = await ReadSamplesAsync(raw, ct);
        using var canonical = new MemoryStream();
        KioskHdf5Reader.WriteCanonical(canonical, rows);
        var digest = Checksum(canonical);
        if (!string.Equals(sha256, digest, StringComparison.OrdinalIgnoreCase))
            throw AppException.BadRequest("SHA-256 file HDF5 do BE tạo không khớp file trên Kiosk.");

        var existing = await FindArchiveAsync(kiosk.Id, fileId, ct);
        if (existing is not null)
            return Receipt(existing, digest);
        return await StoreArchiveAsync(kiosk, fileId, digest, rows, canonical, ct);
    }

    private static bool ValidChecksum(string? digest) => digest is { Length: 64 } && digest.All(Uri.IsHexDigit);

    private static string Checksum(MemoryStream data) =>
        Convert.ToHexString(SHA256.HashData(data.GetBuffer().AsSpan(0, (int)data.Length))).ToLowerInvariant();

    private static async Task<List<KioskHdf5Reader.Sample>> ReadSamplesAsync(Stream rawSamples, CancellationToken ct)
    {
        var rows = new List<KioskHdf5Reader.Sample>();
        try
        {
            await foreach (var row in JsonSerializer.DeserializeAsyncEnumerable<KioskHdf5Reader.Sample>(
                rawSamples, SampleJson, ct))
            {
                if (row is null || rows.Count == KioskHdf5Reader.MaxRows)
                    throw AppException.BadRequest("Số mẫu HDF5 vượt giới hạn hoặc có mẫu trống.");
                rows.Add(row);
            }
        }
        catch (JsonException) { throw AppException.BadRequest("JSON mẫu HDF5 không hợp lệ."); }
        return rows;
    }

    private Task<KioskHdf5File?> FindArchiveAsync(Guid kioskId, Guid fileId, CancellationToken ct) =>
        db.KioskHdf5Files.AsNoTracking().SingleOrDefaultAsync(x => x.KioskId == kioskId && x.FileId == fileId, ct);

    private async Task<IActionResult> StoreArchiveAsync(FarmKiosk kiosk, Guid fileId, string digest,
        IReadOnlyList<KioskHdf5Reader.Sample> rows, Stream stream, CancellationToken ct)
    {
        stream.Position = 0;
        var archive = new KioskHdf5File
        {
            FileId = fileId,
            KioskId = kiosk.Id,
            KioskCode = kiosk.Code,
            FarmingAreaId = kiosk.FarmingAreaId,
            Sha256 = digest,
            FileSizeBytes = stream.Length,
            FromUtc = DateTimeOffset.FromUnixTimeMilliseconds(rows.Min(x => x.TimeMs)).UtcDateTime,
            ToUtc = DateTimeOffset.FromUnixTimeMilliseconds(rows.Max(x => x.TimeMs)).UtcDateTime,
            SampleCount = rows.Count,
            SourceMask = KioskHdf5Reader.SourceMask(rows.Select(row => row.Source)),
            ObjectName = $"kiosks/{kiosk.Id:N}/{fileId:N}/{digest}.h5"
        };
        await storage.UploadAsync(Bucket, archive.ObjectName, stream, "application/x-hdf5", ct);
        db.KioskHdf5Files.Add(archive);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            db.Entry(archive).State = EntityState.Detached;
            var existing = await FindArchiveAsync(kiosk.Id, fileId, ct);
            if (existing is null) throw;
            return Receipt(existing, digest);
        }
        return Receipt(archive, digest);
    }

    [HttpGet("files")]
    public async Task<IActionResult> List(Guid farmingAreaId, Guid? kioskId, DateTimeOffset? from, DateTimeOffset? to,
        CancellationToken ct, int page = 1, string? source = null,
        DateTimeOffset? receivedFrom = null, DateTimeOffset? receivedTo = null)
    {
        if (farmingAreaId == Guid.Empty) throw AppException.BadRequest("Chọn khu nuôi.");
        await _scope.EnsureReadAsync(farmingAreaId, ct);
        if (page is < 1 or > 100000 || from > to || receivedFrom > receivedTo)
            throw AppException.BadRequest("Khoảng thời gian hoặc trang không hợp lệ.");
        var query = db.KioskHdf5Files.AsNoTracking().Where(x => x.FarmingAreaId == farmingAreaId);
        if (kioskId.HasValue) query = query.Where(x => x.KioskId == kioskId);
        if (from.HasValue) query = query.Where(x => x.ToUtc >= from.Value.UtcDateTime);
        if (to.HasValue) query = query.Where(x => x.FromUtc <= to.Value.UtcDateTime);
        if (receivedFrom.HasValue) query = query.Where(x => x.CreatedAt >= receivedFrom.Value.UtcDateTime);
        if (receivedTo.HasValue) query = query.Where(x => x.CreatedAt <= receivedTo.Value.UtcDateTime);
        var hasUnindexedFiles = await query.AnyAsync(x => x.SourceMask == null, ct);
        if (!string.IsNullOrEmpty(source))
        {
            var flag = KioskHdf5Reader.SourceFlag(source);
            if (flag == 0) throw AppException.BadRequest("Nguồn dữ liệu không hợp lệ.");
            query = query.Where(x => (x.SourceMask & flag) != 0 && x.SourceMask != null);
        }
        var count = await query.CountAsync(ct);
        var pageRows = await query.OrderByDescending(x => x.FromUtc).ThenByDescending(x => x.Id)
            .Skip((page - 1) * 25).Take(25).ToListAsync(ct);
        return Ok(ApiResponse<object>.Ok(new { items = pageRows.Select(FileView), count, page, pageSize = 25, hasUnindexedFiles }));
    }

    [HttpGet("files/{id:guid}/preview")]
    public async Task<IActionResult> Preview(Guid id, string? deviceCode, string? sensorCode, CancellationToken ct,
        int offset = 0, string? source = null, DateTimeOffset? from = null, DateTimeOffset? to = null,
        string? column = null, string? match = null, string? unit = null, bool unitless = false)
    {
        if (offset < 0 || from > to) throw AppException.BadRequest("Khoảng thời gian hoặc vị trí trang không hợp lệ.");
        if (!string.IsNullOrEmpty(source) && !KioskHdf5Reader.IsSource(source))
            throw AppException.BadRequest("Nguồn dữ liệu không hợp lệ.");
        var file = await ScopedFileAsync(id, ct);
        await using var stream = await storage.DownloadAsync(Bucket, file.ObjectName, ct);
        await KioskHdf5BackupWorker.VerifyAsync(stream, file, ct);
        stream.Position = 0;
        var all = KioskHdf5Reader.Read(stream, out var structure);
        var columnFilter = PreviewColumnFilter(column, match);
        var available = all.Select(r => new { r.Source, r.DeviceCode, r.SensorCode, r.Unit }).Distinct().ToArray();
        var selected = all.Where(r => (unitless ? r.Unit.Length == 0 : unit == null || r.Unit == unit)
            && (string.IsNullOrEmpty(source) || r.Source == source)
            && (string.IsNullOrEmpty(deviceCode) || r.DeviceCode == deviceCode)
            && (string.IsNullOrEmpty(sensorCode) || r.SensorCode == sensorCode)
            && (!from.HasValue || r.MeasuredAt >= from.Value)
            && (!to.HasValue || r.MeasuredAt <= to.Value)
            && columnFilter(r)).OrderBy(r => r.MeasuredAt).ToArray();
        const int pageSize = 100;
        var series = selected.Where(r => r.Unit != "text")
            .GroupBy(r => new { r.Source, r.DeviceCode, r.SensorCode, r.Unit }).Take(12).Select(group =>
        {
            var points = group.ToArray();
            var step = Math.Max(1, (int)Math.Ceiling(points.Length / 300d));
            return new { group.Key.Source, group.Key.DeviceCode, group.Key.SensorCode, group.Key.Unit, sampled = step > 1,
                points = points.Where((_, i) => i % step == 0 || i == points.Length - 1)
                    .Select(r => new { r.MeasuredAt, r.Value }) };
        });
        return Ok(ApiResponse<object>.Ok(new { file = FileView(file), structure, available, count = selected.Length,
            pageSize, rows = selected.Skip(offset).Take(pageSize), series }));
    }

    private static Func<KioskHdf5Reader.Row, bool> PreviewColumnFilter(string? column, string? match)
    {
        if (string.IsNullOrWhiteSpace(match)) return _ => true;
        var term = match.Trim();
        if (term.Length > KioskHdf5Reader.MaxTextBytes)
            throw AppException.BadRequest("Giá trị lọc quá dài.");
        bool Contains(string value) => value.Contains(term, StringComparison.OrdinalIgnoreCase);
        return column switch
        {
            "deviceCode" => row => Contains(row.DeviceCode),
            "sensorCode" => row => Contains(row.SensorCode),
            "source" => row => Contains(row.Source),
            "unit" => row => Contains(row.Unit),
            "eventId" => row => Contains(row.EventId),
            "detail" => row => row.Detail is { } detail && Contains(detail),
            "pin" when int.TryParse(term, out var pin) => row => row.Pin == pin,
            "value" when double.TryParse(term.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) => row => row.Value == value,
            _ => throw AppException.BadRequest("Kiểm tra cột và giá trị lọc.")
        };
    }

    [HttpGet("files/{id:guid}/download")]
    public async Task<IActionResult> Download(Guid id, CancellationToken ct)
    {
        var file = await ScopedFileAsync(id, ct);
        var stream = await storage.DownloadAsync(Bucket, file.ObjectName, ct);
        try
        {
            await KioskHdf5BackupWorker.VerifyAsync(stream, file, ct);
            stream.Position = 0;
            return File(stream, "application/octet-stream", FileName(file));
        }
        catch
        {
            await stream.DisposeAsync();
            throw;
        }
    }

    [HttpGet("files/{id:guid}/backup")]
    public async Task<IActionResult> DownloadBackup(Guid id, [FromServices] IMediaStorageService drive,
        CancellationToken ct)
    {
        var file = await ScopedFileAsync(id, ct);
        return File(await ReadVerifiedBackupAsync(file, drive, ct), "application/octet-stream", FileName(file));
    }

    [HttpPost("files/{id:guid}/backup/retry")]
    public async Task<IActionResult> RetryBackup(Guid id, [FromServices] IMediaStorageService drive, CancellationToken ct)
    {
        var file = await ScopedFileAsync(id, ct);
        await RequireArchiveManagementAsync(file.FarmingAreaId, ct);
        if (!configuration.GetValue<bool>("Hdf5Archive:EnableDriveBackup") || drive.ProviderName != "GoogleDrive")
            throw AppException.Conflict("Sao lưu Google Drive chưa bật.");
        var queued = await db.KioskHdf5Files.Where(x => x.Id == id && x.BackupFailed && x.BackedUpAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.BackupAttemptedAt, (DateTime?)null)
                .SetProperty(x => x.BackupFailed, false), ct);
        if (queued != 1) throw AppException.Conflict("File không có lượt sao lưu lỗi đang chờ xử lý.");
        return Ok(ApiResponse.Ok("Đã đưa file vào hàng đợi sao lưu Drive."));
    }

    [HttpPost("files/{id:guid}/backup/restore")]
    public async Task<IActionResult> RestoreBackup(Guid id, [FromServices] IMediaStorageService drive, CancellationToken ct)
    {
        var file = await ScopedFileAsync(id, ct);
        await RequireArchiveManagementAsync(file.FarmingAreaId, ct);
        await using var source = await ReadVerifiedBackupAsync(file, drive, ct);
        await storage.UploadAsync(Bucket, file.ObjectName, source, "application/x-hdf5", ct);
        await using var restored = await storage.DownloadAsync(Bucket, file.ObjectName, ct);
        try { await KioskHdf5BackupWorker.VerifyAsync(restored, file, ct); }
        catch (InvalidDataException)
        {
            throw new AppException("File đã ghi lên MinIO nhưng kết quả đọc lại không khớp SHA-256 hoặc kích thước.", 502);
        }
        return Ok(ApiResponse.Ok("Đã khôi phục và xác minh file HDF5 trên MinIO."));
    }

    private static async Task<Stream> ReadVerifiedBackupAsync(KioskHdf5File file, IMediaStorageService drive,
        CancellationToken ct)
    {
        if (drive.ProviderName != "GoogleDrive" || file.BackedUpAt is null
            || string.IsNullOrWhiteSpace(file.DriveStorageKey))
            throw AppException.NotFound("Bản sao Drive đã xác minh");
        await drive.EnsurePrivateAccessAsync(file.DriveStorageKey, ct);
        var copy = await drive.DownloadAsync(file.DriveStorageKey, ct);
        try
        {
            await KioskHdf5BackupWorker.VerifyAsync(copy, file, ct);
            copy.Position = 0;
            return copy;
        }
        catch (InvalidDataException)
        {
            await copy.DisposeAsync();
            throw AppException.Conflict("Bản sao Drive không khớp SHA-256 hoặc kích thước gốc.");
        }
        catch
        {
            await copy.DisposeAsync();
            throw;
        }
    }

    private async Task<KioskHdf5File> ScopedFileAsync(Guid id, CancellationToken ct)
    {
        var file = await db.KioskHdf5Files.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw AppException.NotFound("File HDF5");
        await _scope.EnsureReadAsync(file.FarmingAreaId, ct);
        return file;
    }

    private async Task RequireArchiveManagementAsync(Guid areaId, CancellationToken ct)
    {
        // Platform operators administer technical storage. Farm administrators still need
        // the existing write permission for the Kiosk's assigned area.
        if (currentUser.IsAuthenticated && User.IsInRole(AppRoles.Platform))
        {
            var account = await uow.Users.GetByIdAsync(currentUser.UserId, ct);
            if (account is not { IsActive: true, Role: UserRole.SystemAdministrator })
                throw AppException.Forbidden("Cần quyền quản trị hệ thống đang hoạt động.");
            return;
        }
        await _scope.EnsureAsync(areaId, manage: true, ct);
    }

    private Task<KioskArchivePolicy?> FindPolicyAsync(Guid id, CancellationToken ct) =>
        db.KioskArchivePolicies.SingleOrDefaultAsync(x => x.Id == id, ct);

    private async Task<FarmKiosk> FindKioskAsync(Guid id, CancellationToken ct) =>
        await db.FarmKiosks.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
        ?? throw AppException.NotFound("Kiosk");

    private async Task<FarmKiosk> AuthenticatedKioskAsync(CancellationToken ct)
    {
        var session = await kiosks.GetSessionAsync(Request.Headers["X-Kiosk-Key"].FirstOrDefault() ?? "", ct);
        return await FindKioskAsync(session.Data?.KioskId ?? throw AppException.Unauthorized(), ct);
    }

    private IActionResult Receipt(KioskHdf5File file, string digest)
    {
        if (file.Sha256 != digest)
            throw AppException.Conflict("ID file đã được dùng cho nội dung khác.");
        return Ok(ApiResponse<object>.Ok(new { file.FileId, file.Sha256 }));
    }

    private static string FileName(KioskHdf5File file) => $"{file.KioskCode}_{file.FromUtc:yyyyMMdd_HHmmss}_{file.FileId:N}.h5";
    private object FileView(KioskHdf5File file) => new
    {
        file.Id, file.KioskId, file.KioskCode, file.FarmingAreaId, file.FromUtc, file.ToUtc,
        file.FileSizeBytes, file.SampleCount, file.Sha256, file.CreatedAt, fileName = FileName(file),
        file.BackedUpAt, sources = KioskHdf5Reader.Sources(file.SourceMask), sourceIndexed = file.SourceMask.HasValue,
        backupStatus = file.BackedUpAt.HasValue ? "verified" :
            !configuration.GetValue<bool>("Hdf5Archive:EnableDriveBackup") ? "disabled" :
            file.BackupFailed ? "failed" : "pending"
    };

    private Task<bool> TestFileReceivedAsync(Guid kioskId, Guid fileId, CancellationToken ct) =>
        db.KioskHdf5Files.AnyAsync(x => x.KioskId == kioskId && x.FileId == fileId, ct);

    private async Task<object> PolicyViewAsync(FarmKiosk kiosk, KioskArchivePolicy? policy, CancellationToken ct)
    {
        policy ??= new KioskArchivePolicy();
        var testFileReceived = policy.RequestedSealId is Guid fileId && await TestFileReceivedAsync(kiosk.Id, fileId, ct);
        return new { kioskId = kiosk.Id, kioskCode = kiosk.Code, policy.Enabled, policy.IncludeSensors, policy.IncludeUps, policy.IncludeWaterBench,
            policy.IntervalMinutes, policy.MaxFileMiB, policy.KeepLocalDays, policy.Version,
            policy.AppliedVersion, policy.AppliedAt, policy.FailedVersion, policy.LastApplyError, policy.LastApplyErrorAt,
            policy.RequestedSealId, testFileReceived,
            policy.PendingFiles, policy.QueuedSamples, policy.LocalFreeBytes, policy.OldestSampleAt, policy.LastUploadAt, policy.LastReportAt };
    }
}

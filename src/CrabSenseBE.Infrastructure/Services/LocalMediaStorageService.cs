using CrabSenseBE.Domain.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace CrabSenseBE.Infrastructure.Services;

/// <summary>
/// Fallback khi chưa cấu hình Google Drive — lưu local ./media-storage.
/// Dùng cho dev/test; production nên Provider=GoogleDrive.
/// </summary>
public class LocalMediaStorageService : IInboundMediaStorage, IMediaStorageInventory
{
    private readonly string _root;
    private readonly string _project;
    private readonly ILogger<LocalMediaStorageService> _logger;

    public string ProviderName => "Local";

    public LocalMediaStorageService(IConfiguration config, ILogger<LocalMediaStorageService> logger)
    {
        _logger = logger;
        _root = config["MediaStorage:LocalRoot"]
            ?? Path.Combine(Directory.GetCurrentDirectory(), "media-storage");
        Directory.CreateDirectory(_root);
        _project = config["MediaStorage:ProjectFolder"] ?? "CrabSense";
    }

    public async Task<MediaUploadResult> UploadAsync(
        Stream data, string fileName, string contentType, string category,
        CancellationToken ct = default, bool publicRead = false)
    {
        var folder = string.IsNullOrWhiteSpace(category)
            ? "Media/image"
            : category.Trim().Trim('/');
        if (!folder.Contains('/', StringComparison.Ordinal))
            folder = folder.Trim().ToLowerInvariant() switch
            {
                "image" or "images" or "photo" or "photos" => "Media/image",
                "video" or "videos" => "Media/video",
                "log" or "logs" => "Media/log",
                _ => folder
            };

        var now = DateTime.UtcNow;
        var relative = Path.Combine(
            _project,
            folder.Replace('/', Path.DirectorySeparatorChar),
            $"{now:yyyyMMddHHmmss}_{Guid.NewGuid():N}_{Sanitize(fileName)}");
        var full = ResolveInsideRoot(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);

        long size;
        var created = false;
        try
        {
            await using var fs = new FileStream(
                full, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous);
            created = true;
            await data.CopyToAsync(fs, ct);
            size = fs.Length;
        }
        catch
        {
            // A cancelled or failed copy must not leave a partial private object.
            if (created)
            {
                try { System.IO.File.Delete(full); }
                catch (Exception cleanupError)
                {
                    _logger.LogWarning(cleanupError, "Could not remove incomplete local media {Key}", relative);
                }
            }
            throw;
        }

        var key = relative.Replace('\\', '/');
        var link = publicRead ? $"file:///{full.Replace('\\', '/')}" : null;
        _logger.LogInformation("Local media saved {Key}", key);
        return new MediaUploadResult(key, link, link, link, size);
    }

    public Task<Stream> DownloadAsync(string storageKey, CancellationToken ct = default)
    {
        var full = ResolveInsideRoot(storageKey);
        Stream stream = System.IO.File.OpenRead(full);
        return Task.FromResult(stream);
    }

    public Task<string> EnsureShareLinkAsync(string storageKey, CancellationToken ct = default)
    {
        var full = ResolveInsideRoot(storageKey);
        return Task.FromResult($"file:///{full.Replace('\\', '/')}");
    }

    public Task DeleteAsync(string storageKey, CancellationToken ct = default)
    {
        var full = ResolveInsideRoot(storageKey);
        if (System.IO.File.Exists(full))
            System.IO.File.Delete(full);
        return Task.CompletedTask;
    }

    // 2026-11-29 23:04 (+07): liệt kê tệp theo tên để đối soát với cơ sở dữ liệu.
    public Task<IReadOnlyList<StoredMediaFile>> ListFilesAsync(
        Func<string, bool> fileNameMatches, CancellationToken ct = default)
    {
        var folder = ResolveInsideRoot(_project);
        var root = Path.GetFullPath(_root);
        var found = new List<StoredMediaFile>();
        if (Directory.Exists(folder))
        {
            foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                var file = new FileInfo(path);
                if (!fileNameMatches(file.Name))
                    continue;
                found.Add(new StoredMediaFile(
                    Path.GetRelativePath(root, path).Replace('\\', '/'),
                    file.Name, file.Length, file.LastWriteTimeUtc));
            }
        }
        return Task.FromResult<IReadOnlyList<StoredMediaFile>>(found);
    }

    private string ResolveInsideRoot(string relative)
    {
        var root = Path.GetFullPath(_root)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(
            root,
            relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException(
                "Media storage key escapes the configured local root.");
        return full;
    }

    private static string Sanitize(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name.Trim();
    }
}

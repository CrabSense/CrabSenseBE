using Google.Apis.Drive.v3;
using DriveFile = Google.Apis.Drive.v3.Data.File;

namespace CrabSenseBE.Infrastructure.Services;

// Dedicated backup root; no public-sharing or webhook capability.
internal sealed class GoogleDriveBackupStore : IBackupOffsiteStore
{
    private readonly DriveService _drive;
    private readonly string _root;
    internal GoogleDriveBackupStore(DriveService drive, string root, string? publicMediaRoot, string? privateMediaRoot)
    {
        if (string.IsNullOrWhiteSpace(root) || root == publicMediaRoot || root == privateMediaRoot)
            throw new InvalidOperationException("A distinct backup folder is required.");
        _drive = drive;
        _root = root;
    }

    internal static void ValidatePermissionType(string? type)
    {
        if (type is not ("user" or "group"))
            throw new InvalidOperationException("Backup folder contains broad or unknown access.");
    }

    private async Task CheckAclAsync(string id, CancellationToken ct)
    {
        string? token = null;
        do
        {
            var request = _drive.Permissions.List(id);
            request.SupportsAllDrives = true;
            request.PageSize = 100;
            request.PageToken = token;
            request.Fields = "nextPageToken,permissions(type)";
            var result = await request.ExecuteAsync(ct);
            if (result.Permissions is null || result.Permissions.Count == 0)
                throw new InvalidOperationException("Backup permissions cannot be verified.");
            foreach (var permission in result.Permissions) ValidatePermissionType(permission.Type);
            token = result.NextPageToken;
        } while (!string.IsNullOrEmpty(token));
    }

    public async Task EnsureRootAsync(CancellationToken ct)
    {
        var request = _drive.Files.Get(_root);
        request.SupportsAllDrives = true;
        request.Fields = "id,trashed,mimeType,capabilities(canAddChildren)";
        var folder = await request.ExecuteAsync(ct);
        if (folder.Trashed == true || folder.MimeType != "application/vnd.google-apps.folder" ||
            folder.Capabilities?.CanAddChildren != true)
            throw new InvalidOperationException("Backup root is not a writable folder.");
        await CheckAclAsync(_root, ct);
    }

    public async Task<string> UploadAsync(string name, Stream encrypted, CancellationToken ct)
    {
        await EnsureRootAsync(ct);
        var request = _drive.Files.Create(new DriveFile { Name = name, Parents = [_root] }, encrypted, "application/octet-stream");
        request.SupportsAllDrives = true;
        request.Fields = "id";
        var progress = await request.UploadAsync(ct);
        var id = request.ResponseBody?.Id;
        if (progress.Status != Google.Apis.Upload.UploadStatus.Completed || string.IsNullOrWhiteSpace(id))
            throw new IOException("Encrypted backup upload failed.");
        return id;
    }

    public async Task EnsurePrivateAsync(string id, CancellationToken ct)
    {
        await EnsureRootAsync(ct);
        var request = _drive.Files.Get(id);
        request.SupportsAllDrives = true;
        request.Fields = "id,parents,trashed,mimeType";
        var file = await request.ExecuteAsync(ct);
        if (file.Trashed == true || file.MimeType != "application/octet-stream" ||
            file.Parents?.Count != 1 || file.Parents[0] != _root)
            throw new InvalidOperationException("Backup object is outside dedicated root.");
        await CheckAclAsync(id, ct);
    }

    public async Task DownloadAsync(string id, Stream destination, CancellationToken ct)
    {
        await EnsurePrivateAsync(id, ct);
        var request = _drive.Files.Get(id);
        request.SupportsAllDrives = true;
        var progress = await request.DownloadAsync(destination, ct);
        if (progress.Status != Google.Apis.Download.DownloadStatus.Completed)
            throw new IOException("Encrypted backup download failed.");
    }
}

using System.Security.Cryptography;

namespace CrabSenseBE.Infrastructure.Services;

internal interface IBackupOffsiteStore
{
    Task EnsureRootAsync(CancellationToken ct);
    Task<string> UploadAsync(string name, Stream encrypted, CancellationToken ct);
    Task EnsurePrivateAsync(string id, CancellationToken ct);
    Task DownloadAsync(string id, Stream destination, CancellationToken ct);
}

internal sealed record BackupOffsiteReceipt(string StorageId, string CiphertextSha256, long SizeBytes);

internal sealed class BackupOffsiteService(IBackupOffsiteStore store)
{
    internal async Task<BackupOffsiteReceipt> CopyAsync(string path, byte[] key, CancellationToken ct)
    {
        var manifest = path + ".sha256";
        if (!File.Exists(manifest)) throw new InvalidOperationException("Backup manifest required.");
        var expected = (await File.ReadAllTextAsync(manifest, ct)).Trim();
        await using var source = File.OpenRead(path);
        if (source.Length is <= 0 or > BackupOffsiteEncryption.MaxBytes)
            throw new InvalidOperationException("Backup size outside supported offsite limits.");
        var plaintext = new byte[(int)source.Length];
        byte[] encrypted;
        try
        {
            await source.ReadExactlyAsync(plaintext, ct);
            if (source.ReadByte() != -1 || !string.Equals(expected, Convert.ToHexString(SHA256.HashData(plaintext)), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Local backup checksum mismatch.");
            encrypted = BackupOffsiteEncryption.Encrypt(plaintext, key);
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }

        await store.EnsureRootAsync(ct);
        using var upload = new MemoryStream(encrypted, writable: false);
        var digest = SHA256.HashData(encrypted);
        var id = await store.UploadAsync(Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".enc", upload, ct);
        await store.EnsurePrivateAsync(id, ct);
        using var download = new BoundedVerificationStream(encrypted.Length);
        await store.DownloadAsync(id, download, ct);
        if (download.Length != encrypted.Length ||
            !CryptographicOperations.FixedTimeEquals(digest, SHA256.HashData(download.GetBuffer().AsSpan(0, (int)download.Length))))
            throw new InvalidOperationException("Offsite checksum mismatch.");
        await store.EnsurePrivateAsync(id, ct);
        return new(id, Convert.ToHexString(digest).ToLowerInvariant(), encrypted.Length);
    }

    private sealed class BoundedVerificationStream(int limit) : MemoryStream
    {
        private void Check(int count)
        {
            if (Position > limit - (long)count) throw new IOException("Offsite response exceeds expected size.");
        }
        public override void Write(byte[] buffer, int offset, int count) { Check(count); base.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { Check(buffer.Length); base.Write(buffer); }
        public override void WriteByte(byte value) { Check(1); base.WriteByte(value); }
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        { Check(count); return base.WriteAsync(buffer, offset, count, cancellationToken); }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        { Check(buffer.Length); return base.WriteAsync(buffer, cancellationToken); }
        public override void SetLength(long value)
        { if (value > limit) throw new IOException("Offsite response exceeds expected size."); base.SetLength(value); }
    }
}

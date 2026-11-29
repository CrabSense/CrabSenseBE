using System.Security.Cryptography;
using CrabSenseBE.Infrastructure.Services;

namespace CrabSenseBE.UnitTests.Infrastructure;

public sealed class BackupOffsiteTests
{
    [Fact]
    public void EncryptionAuthenticatesKeyAndBytes()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        byte[] plain = [1, 2, 3, 4];
        var encrypted = BackupOffsiteEncryption.Encrypt(plain, key);
        Assert.Equal(plain, BackupOffsiteEncryption.Decrypt(encrypted, key));
        Assert.False(encrypted.SequenceEqual(BackupOffsiteEncryption.Encrypt(plain, key)));
        Assert.ThrowsAny<CryptographicException>(() => BackupOffsiteEncryption.Decrypt(encrypted, RandomNumberGenerator.GetBytes(32)));
        encrypted[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => BackupOffsiteEncryption.Decrypt(encrypted, key));
    }

    [Theory]
    [InlineData("anyone")]
    [InlineData("domain")]
    [InlineData(null)]
    public void BroadOrUnknownAclRejected(string? type)
        => Assert.Throws<InvalidOperationException>(() => GoogleDriveBackupStore.ValidatePermissionType(type));

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public async Task OffsiteRequiresManifestAclAndExactReadback(bool badRoot, bool badBytes, bool badFileAcl)
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "test.dump");
            byte[] plain = [1, 2, 3, 4];
            await File.WriteAllBytesAsync(path, plain);
            var store = new FakeStore(badRoot, badBytes, badFileAcl);
            var key = RandomNumberGenerator.GetBytes(32);
            var service = new BackupOffsiteService(store);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.CopyAsync(path, key, default));
            Assert.Equal(0, store.Uploads);
            await File.WriteAllTextAsync(path + ".sha256", Convert.ToHexString(SHA256.HashData(plain)));
            if (badRoot || badBytes || badFileAcl)
                await Assert.ThrowsAsync<InvalidOperationException>(() => service.CopyAsync(path, key, default));
            else
            {
                var receipt = await service.CopyAsync(path, key, default);
                Assert.Equal("synthetic", receipt.StorageId);
                Assert.Equal(plain, BackupOffsiteEncryption.Decrypt(store.Bytes, key));
                Assert.Equal(Convert.ToHexString(SHA256.HashData(store.Bytes)).ToLowerInvariant(), receipt.CiphertextSha256);
            }
            Assert.True(File.Exists(path));
        }
        finally { Directory.Delete(directory, true); }
    }

    private sealed class FakeStore(bool badRoot, bool badBytes, bool badFileAcl) : IBackupOffsiteStore
    {
        public int Uploads { get; private set; }
        public byte[] Bytes { get; private set; } = [];
        public Task EnsureRootAsync(CancellationToken ct) => badRoot ? Task.FromException(new InvalidOperationException("ACL")) : Task.CompletedTask;
        public async Task<string> UploadAsync(string name, Stream encrypted, CancellationToken ct)
        {
            Uploads++;
            using var copy = new MemoryStream();
            await encrypted.CopyToAsync(copy, ct);
            Bytes = copy.ToArray();
            return "synthetic";
        }
        public Task EnsurePrivateAsync(string id, CancellationToken ct) => badFileAcl ? Task.FromException(new InvalidOperationException("ACL")) : Task.CompletedTask;
        public async Task DownloadAsync(string id, Stream destination, CancellationToken ct)
        {
            var copy = Bytes.ToArray();
            if (badBytes) copy[^1] ^= 1;
            await destination.WriteAsync(copy, ct);
        }
    }
}

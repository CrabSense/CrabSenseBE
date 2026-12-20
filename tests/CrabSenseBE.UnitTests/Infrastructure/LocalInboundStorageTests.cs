using CrabSenseBE.Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CrabSenseBE.UnitTests.Infrastructure;

public sealed class LocalInboundStorageTests
{
    private sealed class FailingStream : MemoryStream
    {
        public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
            => FailAfterWrite(destination, cancellationToken);

        private static async Task FailAfterWrite(Stream destination, CancellationToken ct)
        {
            await destination.WriteAsync(new byte[] { 1, 2, 3 }, ct);
            throw new IOException("Simulated upload interruption");
        }
    }

    [Fact]
    public async Task Failed_upload_removes_partial_file()
    {
        var root = Path.Combine(Path.GetTempPath(), "crabsense-storage-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["MediaStorage:LocalRoot"] = root })
                .Build();
            var storage = new LocalMediaStorageService(config, NullLogger<LocalMediaStorageService>.Instance);
            using var input = new FailingStream();
            await Assert.ThrowsAsync<IOException>(() => storage.UploadAsync(input, "lot.png", "image/png", "CrabLots/temporary"));
            Assert.Empty(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }
}

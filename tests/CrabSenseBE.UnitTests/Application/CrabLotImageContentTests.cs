using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using Xunit;

namespace CrabSenseBE.UnitTests.Application;

public class CrabLotImageContentTests
{
    [Fact]
    public async Task PngSignatureMatchesAndStreamIsRestored()
    {
        using var bitmap = new SkiaSharp.SKBitmap(1, 1);
        using var png = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        using var stream = new MemoryStream(png.ToArray());
        await CrabLotImageContentRules.ValidateAsync(new CrabImageFile(stream, "a.png", "image/png"), default);
        Assert.Equal(0, stream.Position);
    }

    [Theory]
    [InlineData("a.jpg", "image/jpeg")]
    [InlineData("a.png", "image/jpeg")]
    public async Task RejectsMismatchedContent(string name, string mime)
    {
        using var stream = new MemoryStream(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a });
        await Assert.ThrowsAsync<AppException>(() =>
            CrabLotImageContentRules.ValidateAsync(new CrabImageFile(stream, name, mime), default));
        Assert.Equal(0, stream.Position);
    }

    [Fact]
    public async Task RejectsCorruptPngWithValidSignature()
    {
        using var stream = new MemoryStream(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        await Assert.ThrowsAsync<AppException>(() =>
            CrabLotImageContentRules.ValidateAsync(new CrabImageFile(stream, "a.png", "image/png"), default));
        Assert.Equal(0, stream.Position);
    }

    [Fact]
    public async Task RejectsEmptyImage()
    {
        using var stream = new MemoryStream();
        await Assert.ThrowsAsync<AppException>(() =>
            CrabLotImageContentRules.ValidateAsync(new CrabImageFile(stream, "a.jpg", "image/jpeg"), default));
    }
}

using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Services;
using SkiaSharp;
using Xunit;

namespace CrabSenseBE.UnitTests.Application;

public class ProfileInputTests
{
    [Theory]
    [InlineData("0912 345 678", "0912345678")]
    [InlineData("+84 912-345-678", "+84912345678")]
    [InlineData("+1 202 555 0110", "+12025550110")]
    [InlineData(" ", null)]
    public void Normalize(string raw, string? expected) =>
        Assert.Equal(expected, AccountIdentityGuard.NormalizePhone(raw));

    [Theory]
    [InlineData("+840912345678")]
    [InlineData("0123")]
    [InlineData("abc0900123456")]
    [InlineData("12345678901234567")]
    public void Invalid(string raw) =>
        Assert.Throws<AppException>(() => AccountIdentityGuard.NormalizePhone(raw));

    [Fact]
    public void Avatar_DecodesAndReencodes()
    {
        using var bitmap = new SKBitmap(480, 120);
        bitmap.Erase(SKColors.Blue);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var file = new MemoryStream(png.ToArray());
        var bytes = AuthService.EncodeAvatar(file);
        using var result = SKBitmap.Decode(bytes);
        Assert.Equal(320, result.Width);
        Assert.Equal(320, result.Height);
        Assert.True(result.GetPixel(160,160).Blue > 220);
        Assert.Equal(0xff, bytes[0]);
    }

    [Fact]
    public void Avatar_BadContentAndOversizeRejected()
    {
        Assert.Throws<AppException>(() => AuthService.EncodeAvatar(new MemoryStream("not an image"u8.ToArray())));
        Assert.Throws<AppException>(() => AuthService.EncodeAvatar(new MemoryStream(new byte[5*1024*1024+1])));
    }
}

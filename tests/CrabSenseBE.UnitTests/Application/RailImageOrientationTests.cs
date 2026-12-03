using CrabSenseBE.Application.Common;
using FluentAssertions;
using SkiaSharp;
using Xunit;

namespace CrabSenseBE.UnitTests.Application;

// 2026-12-03 18:20 (+07): kiểm xoay ảnh khung ray bằng điểm ảnh thật.
public class RailImageOrientationTests
{
    // Ảnh 40x20: nửa trái đỏ, nửa phải xanh lá. Dùng màu đậm để JPEG nén không làm lệch.
    private static byte[] Sample()
    {
        using var bitmap = new SKBitmap(40, 20);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.DrawRect(0, 0, 20, 20, new SKPaint { Color = SKColors.Red });
            canvas.DrawRect(20, 0, 20, 20, new SKPaint { Color = SKColors.Lime });
        }
        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Jpeg, 95).ToArray();
    }

    private static SKColor At(byte[] jpeg, int x, int y)
    {
        using var bitmap = SKBitmap.Decode(jpeg);
        return bitmap.GetPixel(x, y);
    }

    [Fact]
    public void Turning_180_swaps_left_and_right_and_keeps_the_size()
    {
        var turned = RailImageOrientation.RotateJpeg(Sample(), 180);
        using var bitmap = SKBitmap.Decode(turned);
        (bitmap.Width, bitmap.Height).Should().Be((40, 20));
        At(turned, 5, 10).Green.Should().BeGreaterThan(150);
        At(turned, 35, 10).Red.Should().BeGreaterThan(150);
    }

    [Fact]
    public void Turning_90_swaps_the_sides_of_the_picture_and_puts_red_on_top()
    {
        var turned = RailImageOrientation.RotateJpeg(Sample(), 90);
        using var bitmap = SKBitmap.Decode(turned);
        (bitmap.Width, bitmap.Height).Should().Be((20, 40));
        At(turned, 10, 5).Red.Should().BeGreaterThan(150);
        At(turned, 10, 35).Green.Should().BeGreaterThan(150);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(45)]
    [InlineData(360)]
    public void Other_angles_leave_the_picture_untouched(int degrees)
    {
        var source = Sample();
        RailImageOrientation.RotateJpeg(source, degrees).Should().BeSameAs(source);
    }

    [Fact]
    public void A_file_that_is_not_a_picture_is_returned_as_it_is()
    {
        var junk = new byte[] { 1, 2, 3, 4 };
        RailImageOrientation.RotateJpeg(junk, 180).Should().BeSameAs(junk);
    }

    [Theory]
    [InlineData(-90, 270)]
    [InlineData(450, 90)]
    [InlineData(180, 180)]
    [InlineData(10, 0)]
    public void Angles_are_normalised(int input, int expected)
        => RailImageOrientation.Normalize(input).Should().Be(expected);
}

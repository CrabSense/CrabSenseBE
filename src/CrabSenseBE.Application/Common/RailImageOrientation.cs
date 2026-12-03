using SkiaSharp;

namespace CrabSenseBE.Application.Common;

// 2026-12-03 18:20 (+07): camera khung ray lắp bị lật nên xoay ảnh trước khi lưu lên Drive.
// Xoay lại bằng cách vẽ lại điểm ảnh (không chỉ ghi cờ EXIF) để mọi chỗ đọc ảnh đều thấy đúng chiều.
public static class RailImageOrientation
{
    /// <summary>Chỉ nhận 0, 90, 180, 270 (chiều kim đồng hồ). Giá trị khác coi như 0 (không xoay).</summary>
    public static int Normalize(int degrees)
    {
        var d = ((degrees % 360) + 360) % 360;
        return d is 90 or 180 or 270 ? d : 0;
    }

    /// <summary>
    /// Trả ảnh JPEG đã xoay. Không xoay được (không đọc được ảnh) thì giữ nguyên ảnh gốc để không mất ảnh.
    /// </summary>
    public static byte[] RotateJpeg(byte[] jpeg, int degrees, int quality = 92)
    {
        var turn = Normalize(degrees);
        if (turn == 0 || jpeg.Length == 0)
            return jpeg;
        try
        {
            using var source = SKBitmap.Decode(jpeg);
            if (source is null)
                return jpeg;
            var swap = turn is 90 or 270;
            using var target = new SKBitmap(swap ? source.Height : source.Width, swap ? source.Width : source.Height);
            using (var canvas = new SKCanvas(target))
            {
                canvas.Translate(
                    turn == 90 || turn == 180 ? target.Width : 0,
                    turn == 180 || turn == 270 ? target.Height : 0);
                canvas.RotateDegrees(turn);
                canvas.DrawBitmap(source, 0, 0);
            }
            using var image = SKImage.FromBitmap(target);
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, Math.Clamp(quality, 50, 100));
            return data is null ? jpeg : data.ToArray();
        }
        catch (Exception)
        {
            return jpeg;
        }
    }
}

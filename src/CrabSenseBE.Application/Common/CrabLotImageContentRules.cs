using CrabSenseBE.Application.Interfaces;
using SkiaSharp;

namespace CrabSenseBE.Application.Common;

/// <summary>Checks lot image signatures before any storage writes.</summary>
internal static class CrabLotImageContentRules
{
    internal static async Task ValidateAsync(CrabImageFile file, CancellationToken ct)
    {
        var stream = file.Data;
        if (!stream.CanSeek)
            throw AppException.BadRequest("Không thể kiểm tra dữ liệu ảnh.");
        var position = stream.Position;
        var header = new byte[32];
        var length = 0;
        try
        {
            while (length < header.Length)
            {
                var read = await stream.ReadAsync(header.AsMemory(length), ct);
                if (read == 0) break;
                length += read;
            }
        }
        finally { stream.Position = position; }

        var data = header.AsSpan(0, length).ToArray();
        bool Starts(params byte[] signature) => data.AsSpan().StartsWith(signature);
        bool Ascii(int offset, string value) => data.Length >= offset + value.Length &&
            System.Text.Encoding.ASCII.GetString(data, offset, value.Length) == value;
        var format = Starts(0xff, 0xd8, 0xff) ? "jpeg" :
            Starts(0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a) ? "png" :
            Ascii(0, "GIF87a") || Ascii(0, "GIF89a") ? "gif" :
            Ascii(0, "RIFF") && Ascii(8, "WEBP") ? "webp" :
            Ascii(4, "ftyp") && Enumerable.Range(0, Math.Max(0, (length - 8) / 4))
                .Select(i => 8 + i * 4).Any(i =>
                    new[] { "heic", "heix", "hevc", "hevx", "mif1", "msf1" }.Any(b => Ascii(i, b)))
                ? "heif" : null;
        var extension = Path.GetExtension(file.FileName).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "jpeg", ".png" => "png", ".gif" => "gif",
            ".webp" => "webp", ".heic" or ".heif" => "heif", _ => null
        };
        var mime = file.ContentType?.Trim().ToLowerInvariant() switch
        {
            null or "" or "application/octet-stream" => extension,
            "image/jpeg" or "image/jpg" => "jpeg", "image/png" => "png",
            "image/gif" => "gif", "image/webp" => "webp",
            "image/heic" or "image/heif" => "heif", _ => null
        };
        if (format is null || format != extension || format != mime)
            throw AppException.BadRequest("Nội dung ảnh không khớp định dạng tệp.");

        // HEIF decoding is platform dependent. Preserve the existing signature
        // contract until a portable HEIF decoder is selected.
        if (format == "heif") return;
        try
        {
            stream.Position = position;
            if (stream.Length - position > 10 * 1024 * 1024)
                throw AppException.BadRequest("Ảnh không được vượt 10 MiB.");
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            using var codecData = SKData.CreateCopy(buffer.ToArray());
            using var codec = SKCodec.Create(codecData);
            if (codec is null || codec.Info.Width is <= 0 or > 8192 ||
                codec.Info.Height is <= 0 or > 8192 ||
                (long)codec.Info.Width * codec.Info.Height > 16_777_216)
                throw AppException.BadRequest("Ảnh hỏng hoặc vượt giới hạn 16 megapixel.");
            using var bitmap = new SKBitmap(codec.Info.Width, codec.Info.Height);
            if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
                throw AppException.BadRequest("Không giải mã được ảnh.");
        }
        finally { stream.Position = position; }
    }
}

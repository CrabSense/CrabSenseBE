using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Auth;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Interfaces;
using SkiaSharp;

namespace CrabSenseBE.Application.Services;

public partial class AuthService
{
    private const string AvatarPrefix = "/api/auth/me/avatar?v=";
    private readonly IMediaStorageService? _media;

    private async Task<AppUser> AvatarOwnerAsync(Guid userId, CancellationToken ct)
    {
        var user = await _uow.Users.GetByIdAsync(userId, ct);
        if (user is null || !user.IsActive || user.Id != userId)
            throw AppException.Unauthorized("Inactive account.");
        return user;
    }

    internal static byte[] EncodeAvatar(Stream file)
    {
        if (!file.CanSeek || file.Length is <= 0 or > 5 * 1024 * 1024)
            throw AppException.BadRequest("Select an image up to 5 MB.");
        using var codec = SKCodec.Create(file);
        if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp)
            || codec.Info.Width is <= 0 or > 8192 || codec.Info.Height is <= 0 or > 8192
            || (long)codec.Info.Width * codec.Info.Height > 16_777_216)
            throw AppException.BadRequest("Select a valid JPEG, PNG or WebP photo up to 16 megapixels.");
        using var source = new SKBitmap(codec.Info.Width, codec.Info.Height);
        if (codec.GetPixels(source.Info, source.GetPixels()) != SKCodecResult.Success)
            throw AppException.BadRequest("Unable to decode photo.");

        // Re-encode only the cropped pixels. Do not retain location or other EXIF data.
        var side = Math.Min(source.Width, source.Height);
        var x = (source.Width - side) / 2f;
        var y = (source.Height - side) / 2f;
        using var thumbnail = new SKBitmap(320, 320);
        using var canvas = new SKCanvas(thumbnail);
        canvas.Clear(SKColors.White);
        canvas.Translate(160, 160);
        var origin = codec.EncodedOrigin;
        if (origin is SKEncodedOrigin.RightTop or SKEncodedOrigin.LeftTop) canvas.RotateDegrees(90);
        if (origin is SKEncodedOrigin.BottomRight or SKEncodedOrigin.BottomLeft) canvas.RotateDegrees(180);
        if (origin is SKEncodedOrigin.LeftBottom or SKEncodedOrigin.RightBottom) canvas.RotateDegrees(270);
        if (origin is SKEncodedOrigin.TopRight or SKEncodedOrigin.BottomLeft or SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightBottom)
            canvas.Scale(-1, 1);
        canvas.DrawBitmap(source, new SKRect(x, y, x + side, y + side), new SKRect(-160, -160, 160, 160));
        canvas.Flush();
        using var jpeg = thumbnail.Encode(SKEncodedImageFormat.Jpeg, 88);
        return jpeg.ToArray();
    }

    public async Task<ApiResponse<UserDto>> UploadAvatarAsync(Guid userId, Stream file, CancellationToken ct = default)
    {
        var owner = await AvatarOwnerAsync(userId, ct);
        var media = _media ?? throw new InvalidOperationException("Media storage unavailable.");
        using var photo = new MemoryStream(EncodeAvatar(file));
        var name = $"{Guid.NewGuid():N}.jpg";
        var upload = await media.UploadAsync(photo, name, "image/jpeg", "profiles/avatars", ct, publicRead: false);
        var asset = new MediaAsset
        {
            Category = "image", FileName = name, ContentType = "image/jpeg",
            Provider = media.ProviderName, StorageKey = upload.StorageKey, SizeBytes = upload.SizeBytes,
            IsShared = false, UploadedBy = userId, RelatedEntityType = "profile-avatar", RelatedEntityId = userId
        };
        await _uow.MediaAssets.AddAsync(asset, ct);
        owner.AvatarUrl = AvatarPrefix + asset.Id;
        owner.UpdatedAt = DateTime.UtcNow;
        _uow.Users.Update(owner);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<UserDto>.Ok(await ToDtoAsync(owner, ct));
    }

    public async Task<Stream> GetAvatarAsync(Guid userId, CancellationToken ct = default)
    {
        var owner = await AvatarOwnerAsync(userId, ct);
        if (owner.AvatarUrl?.StartsWith(AvatarPrefix, StringComparison.Ordinal) != true ||
            !Guid.TryParse(owner.AvatarUrl[AvatarPrefix.Length..], out var id))
            throw AppException.NotFound("Avatar");
        var asset = await _uow.MediaAssets.GetByIdAsync(id, ct);
        var media = _media ?? throw new InvalidOperationException("Media storage unavailable.");
        if (asset is null || asset.UploadedBy != userId || asset.RelatedEntityId != userId ||
            asset.RelatedEntityType != "profile-avatar" || asset.IsShared || asset.Provider != media.ProviderName)
            throw AppException.NotFound("Avatar");
        await media.EnsurePrivateAccessAsync(asset.StorageKey, ct);
        return await media.DownloadAsync(asset.StorageKey, ct);
    }
}

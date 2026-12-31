using System.Linq.Expressions;
using System.Text.Json;
using System.Text.RegularExpressions;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
namespace CrabSenseBE.Application.Services;

/// <summary>
/// Full CRUD Area / Row / Box / Crab.
/// Hierarchy on create: Area ← Row ← Box ← Crab (softshell must be placed in a box).
/// Creating a box auto-generates QR.
/// </summary>
public class FarmingService : IFarmingService
{
    private static readonly Regex AreaLetterCodeRegex = new(
        @"^AREA-([A-Z])(\d{2})$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex AreaNumericCodeRegex = new(
        @"^AREA-(\d+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly HashSet<string> AvatarContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg", "image/jpg", "image/png", "image/webp", "image/gif"
    };

    private static readonly HashSet<string> AvatarExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".gif"
    };

    private const long MaxAvatarBytes = 5 * 1024 * 1024;

    private readonly IUnitOfWork _uow;
    private readonly IBoxQrService _boxQr;
    private readonly IPublicImageStorage _images;
    private readonly FarmAreaScope _areas;
    private readonly IAreaGeocoder? _geocoder;
    private readonly ICurrentUserService? _currentUser;
    private readonly RailPreviewStore? _railPreviews;

    public FarmingService(
        IUnitOfWork uow,
        IBoxQrService boxQr,
        IPublicImageStorage images,
        ICurrentUserService? currentUser = null,
        IAreaGeocoder? geocoder = null,
        RailPreviewStore? railPreviews = null)
    {
        _uow = uow;
        _boxQr = boxQr;
        _images = images;
        _areas = new FarmAreaScope(uow, currentUser);
        _geocoder = geocoder;
        _currentUser = currentUser;
        _railPreviews = railPreviews;
    }

    private Task<HashSet<Guid>?> ScopeAreaIdsAsync(CancellationToken ct) => _areas.AreaIdsAsync(ct);

    private Task EnsureAreaAsync(Guid areaId, bool manage, CancellationToken ct) =>
        _areas.EnsureAsync(areaId, manage, ct);

    private Task<Guid> AreaIdOfBoxAsync(Box box, CancellationToken ct) =>
        _areas.AreaIdOfBoxAsync(box, ct);

    private async Task AuditConfigAsync(
        string action, string entityType, Guid entityId, string? details, CancellationToken ct)
    {
        var user = await _areas.CurrentUserAsync(ct);
        await ConfigAudit.WriteAsync(_uow, user?.Id, action, entityType, entityId, details, ct);
    }

    // ─── FarmingArea ────────────────────────────────────────────────────────

    public async Task<ApiResponse<PagedResult<FarmingAreaDto>>> GetAreasAsync(
        FarmingAreaFilter filter, CancellationToken ct = default)
    {
        var all = await _uow.FarmingAreas.GetAllAsync(ct);
        var scope = await ScopeAreaIdsAsync(ct);
        if (scope is not null)
            all = all.Where(area => scope.Contains(area.Id)).ToList();
        var administrators = await AreaAdministratorQuery.ByAreaAsync(
            _uow.FarmingAreas.Query(), all.Select(area => area.Id), ct);
        var q = all.AsEnumerable();

        if (filter.OwnerId.HasValue && filter.OwnerId.Value != Guid.Empty)
            q = q.Where(area =>
                administrators.TryGetValue(area.Id, out var admin) && admin.Id == filter.OwnerId.Value);
        // Nếu có danh sách khu được phép, chỉ trả về các khu nằm trong phạm vi đó.
        if (filter.AreaIds is not null)
            q = q.Where(area => filter.AreaIds.Contains(area.Id));
        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            var status = ParseFarmStatus(filter.Status);
            q = q.Where(a => a.Status == status);
        }
        else if (filter.IsActive.HasValue)
            q = q.Where(a => a.IsActive == filter.IsActive.Value);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var s = filter.Search.Trim();
            q = q.Where(a =>
                a.Name.Contains(s, StringComparison.OrdinalIgnoreCase)
                || a.Code.Contains(s, StringComparison.OrdinalIgnoreCase)
                || (a.Location?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false)
                || (a.Description?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false)
                || a.Address.Contains(s, StringComparison.OrdinalIgnoreCase)
                || (a.Region?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        var list = q.OrderBy(a => a.Code).ThenBy(a => a.Name).ToList();
        var stats = await BuildAreaStatsAsync(list.Select(a => a.Id), ct);
        return ApiResponse<PagedResult<FarmingAreaDto>>.Ok(
            Page(list, filter.Page, filter.PageSize,
                area => MapArea(area, administrators.GetValueOrDefault(area.Id), stats.GetValueOrDefault(area.Id))));
    }

    public async Task<ApiResponse<FarmingAreaDto>> GetAreaByIdAsync(Guid id, CancellationToken ct = default)
    {
        var area = await RequireAreaAsync(id, requireActive: false, ct);
        await EnsureAreaAsync(area.Id, manage: false, ct);
        var administrators = await AreaAdministratorQuery.ByAreaAsync(
            _uow.FarmingAreas.Query(), new[] { area.Id }, ct);
        var stats = await BuildAreaStatsAsync(new[] { area.Id }, ct);
        return ApiResponse<FarmingAreaDto>.Ok(
            MapArea(area, administrators.GetValueOrDefault(area.Id), stats.GetValueOrDefault(area.Id)));
    }

    public async Task<ApiResponse<NextFarmCodeDto>> GetNextAreaCodeAsync(CancellationToken ct = default)
        => ApiResponse<NextFarmCodeDto>.Ok(new NextFarmCodeDto(await PeekNextFarmCodeAsync(ct)));

    private static void ValidateCoordinates(double? latitude, double? longitude)
    {
        if (latitude.HasValue != longitude.HasValue)
            throw AppException.BadRequest("Vui lòng cung cấp cả vĩ độ và kinh độ.");
        NormalizeCoord(latitude, -90, 90, "Latitude");
        NormalizeCoord(longitude, -180, 180, "Longitude");
    }

    private async Task<AreaPoint?> LocateAsync(string? region, string? subRegion, string? province,
        string? commune, string? address, CancellationToken ct)
    {
        var (path, detail) = VietnamAddressCatalog.RequireAddress(region, subRegion, province, commune, address);
        var result = await _geocoder!.LookupAsync(detail, path.CommuneName, path.ProvinceName, ct);
        return result.Point;
    }

    public async Task<ApiResponse<FarmingAreaDto>> CreateAreaAsync(
        CreateFarmingAreaRequest req,
        Guid ownerUserId,
        CancellationToken ct = default)
    {
        if (req is null) throw AppException.BadRequest("Request is required.");
        ValidateCoordinates(req.Latitude, req.Longitude);
        // A dragged pin or a successful preview already supplies the point. Network I/O stays outside the transaction.
        if (req.Latitude is null && _geocoder is not null)
        {
            var actor = await _areas.CurrentUserAsync(ct) ?? throw AppException.Unauthorized("Authentication is required.");
            if (actor.Role != UserRole.FarmAdministrator || actor.Id != ownerUserId)
                throw AppException.Forbidden("A Farm Administrator can only create areas under their own ownership.");
            var point = await LocateAsync(req.RegionCode, req.SubRegionCode, req.ProvinceCode, req.CommuneCode, req.Address, ct);
            req = req with { Latitude = point?.Latitude, Longitude = point?.Longitude };
        }
        return await _uow.ExecuteSerializableAsync(
            transactionCt => CreateAreaCoreAsync(
                req,
                ownerUserId,
                transactionCt),
            ct);
    }

    private async Task<ApiResponse<FarmingAreaDto>> CreateAreaCoreAsync(
        CreateFarmingAreaRequest req,
        Guid ownerUserId,
        CancellationToken ct)
    {
    if (ownerUserId == Guid.Empty)
    {
        throw AppException.BadRequest(
            "A valid Farm Administrator is required.");
    }

    // Validate the authenticated actor.
    // The supplied owner ID must match the current account.
    var actor = await _areas.CurrentUserAsync(ct);

    if (actor is null)
    {
        throw AppException.Unauthorized(
            "Authentication is required to create a farming area.");
    }

    if (actor.Role != UserRole.FarmAdministrator
        || actor.Id != ownerUserId)
    {
        throw AppException.Forbidden(
            "A Farm Administrator can only create areas "
            + "under their own ownership.");
    }

    if (string.IsNullOrWhiteSpace(req.Name))
    {
        throw AppException.BadRequest(
            "Name is required.");
    }

    // Reuse the existing ownership validation.
    var ownershipGuard = new FarmOwnershipGuard(_uow);

    var administrator =
        await ownershipGuard.RequireFarmAdministratorAsync(
            actor.Id,
            ct);

        var status = ParseFarmStatus(req.Status, FarmStatus.Active);
        var (addressPath, detail) = VietnamAddressCatalog.RequireAddress(
            req.RegionCode, req.SubRegionCode, req.ProvinceCode, req.CommuneCode, req.Address);
        var area = new FarmingArea
        {
            Code = await AllocateAreaCodeAsync(ct),
            Name = req.Name.Trim(),
            Location = NormalizeOptional(req.Location),
            Address = detail,
            CommuneCode = addressPath.CommuneCode,
            Region = addressPath.SubRegionName,
            EstablishedAt = NormalizeDate(req.EstablishedAt),
            Description = NormalizeOptional(req.Description),
            AvatarUrl = NormalizeOptional(req.AvatarUrl),
            Latitude = NormalizeCoord(req.Latitude, -90, 90, "Latitude"),
            Longitude = NormalizeCoord(req.Longitude, -180, 180, "Longitude"),
        };
        ApplyDimensions(area, req.LengthMeters, req.WidthMeters, req.HeightMeters);
        ApplyStatus(area, status);
        area.Administrators.Add(administrator);
        await _uow.FarmingAreas.AddAsync(area, ct);
        await AuditConfigAsync("CreateFarmingArea", "FarmingArea", area.Id, area.Code, ct);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<FarmingAreaDto>.Ok(
            MapArea(area, new AreaAdministratorQuery.Person(administrator.Id, administrator.FullName)), "Created.");
    }

    public async Task<ApiResponse<FarmingAreaDto>> UpdateAreaAsync(
        Guid id,
        UpdateFarmingAreaRequest req,
        CancellationToken ct = default)
    {
        if (!req.StatusOnly)
        {
            ValidateCoordinates(req.Latitude, req.Longitude);
            if (req.Latitude is null && _geocoder is not null)
            {
                await EnsureAreaAsync(id, manage: true, ct);
                var current = await _uow.FarmingAreas.Query().AsNoTracking()
                    .Where(a => a.Id == id)
                    .Select(a => new { a.CommuneCode, a.Address, a.Latitude, a.Longitude })
                    .FirstOrDefaultAsync(ct) ?? throw AppException.NotFound("FarmingArea");
                if (current.CommuneCode != req.CommuneCode || current.Address != req.Address?.Trim()
                    || current.Latitude is null || current.Longitude is null)
                {
                    var point = await LocateAsync(req.RegionCode, req.SubRegionCode, req.ProvinceCode, req.CommuneCode, req.Address, ct);
                    req = req with { Latitude = point?.Latitude, Longitude = point?.Longitude };
                }
            }
        }
        return await _uow.ExecuteSerializableAsync(
            transactionCt => UpdateAreaCoreAsync(
                id,
                req,
                transactionCt),
            ct);
    }

    private async Task<ApiResponse<FarmingAreaDto>> UpdateAreaCoreAsync(
        Guid id,
        UpdateFarmingAreaRequest req,
        CancellationToken ct)
    {
        var area = await RequireAreaAsync(id, requireActive: false, ct);
        await EnsureAreaAsync(area.Id, manage: true, ct);
        var nextStatus = !string.IsNullOrWhiteSpace(req.Status) ? ParseFarmStatus(req.Status)
            : req.IsActive is bool active ? (active ? FarmStatus.Active : FarmStatus.Closed) : area.Status;
        if (nextStatus != FarmStatus.Active && (area.IsActive || nextStatus != area.Status))
        {
            var rows = (await _uow.FarmingRows.FindAsync(r => r.FarmingAreaId == area.Id, ct)).ToArray();
            if (rows.Any(r => r.IsActive)) throw AppException.Conflict("Hãy ngừng hoạt động các dãy trước khi đóng khu.");
            await EnsureRowsVacantAsync(rows.Select(r => r.Id).ToArray(), ct);
        }
        if (!req.StatusOnly)
            UpdateAreaDetails(area, req);

        ApplyStatus(area, nextStatus);

        _uow.FarmingAreas.Update(area);
        await AuditConfigAsync("UpdateFarmingArea", "FarmingArea", area.Id, area.Code, ct);
        await _uow.SaveChangesAsync(ct);
        var administrators = await AreaAdministratorQuery.ByAreaAsync(
            _uow.FarmingAreas.Query(), new[] { area.Id }, ct);
        var stats = await BuildAreaStatsAsync(new[] { area.Id }, ct);
        return ApiResponse<FarmingAreaDto>.Ok(
            MapArea(area, administrators.GetValueOrDefault(area.Id), stats.GetValueOrDefault(area.Id)));
    }

    private static void UpdateAreaDetails(FarmingArea area, UpdateFarmingAreaRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
            throw AppException.BadRequest("Name is required.");
        var (addressPath, detail) = VietnamAddressCatalog.RequireAddress(
            req.RegionCode, req.SubRegionCode, req.ProvinceCode, req.CommuneCode, req.Address);
        // Preserve measurements when a legacy area only receives metadata changes.
        if (req.LengthMeters.HasValue || req.WidthMeters.HasValue || req.HeightMeters.HasValue)
            ApplyDimensions(area, req.LengthMeters, req.WidthMeters, req.HeightMeters);
        else if (area.LengthMeters is null && req.AreaSquareMeters is decimal size && size != area.AreaSquareMeters)
            throw AppException.BadRequest("Vui lòng nhập chiều dài, chiều rộng và chiều cao để thay đổi diện tích khu.");

        area.Name = req.Name.Trim();
        if (req.Location is not null)
            area.Location = NormalizeOptional(req.Location);
        if (req.Description is not null)
            area.Description = NormalizeOptional(req.Description);
        var addressChanged = area.CommuneCode != addressPath.CommuneCode || area.Address != detail;
        area.Address = detail;
        area.CommuneCode = addressPath.CommuneCode;
        area.Region = addressPath.SubRegionName;
        if (req.EstablishedAt is not null)
            area.EstablishedAt = NormalizeDate(req.EstablishedAt);
        if (req.AvatarUrl is not null)
            area.AvatarUrl = NormalizeOptional(req.AvatarUrl);
        // If lookup fails after an address change, never leave the pin at the previous address.
        if (addressChanged || req.Latitude.HasValue)
        {
            area.Latitude = req.Latitude;
            area.Longitude = req.Longitude;
        }
    }

    public async Task<ApiResponse<FarmingAreaDto>> UpdateAreaMapAsync(
        Guid id, UpdateAreaMapRequest req, CancellationToken ct = default)
    {
        var area = await RequireAreaAsync(id, requireActive: false, ct);
        await EnsureAreaAsync(area.Id, manage: true, ct);

        var coords = new[] { req.MapX1, req.MapY1, req.MapX2, req.MapY2 };
        var provided = coords.Count(c => c is not null);
        if (provided is not (0 or 4))
            throw AppException.BadRequest("MapX1, MapY1, MapX2, MapY2 must be sent together (all or none).");
        if (provided == 4)
        {
            foreach (var c in coords)
                ValidateMapRatio(c, "Map bounds");
            if (req.MapX2 <= req.MapX1 || req.MapY2 <= req.MapY1)
                throw AppException.BadRequest("Map bounds require MapX2 > MapX1 and MapY2 > MapY1.");
        }

        if (req.MapImageUrl is not null)
            area.MapImageUrl = NormalizeOptional(req.MapImageUrl);

        area.MapX1 = req.MapX1;
        area.MapY1 = req.MapY1;
        area.MapX2 = req.MapX2;
        area.MapY2 = req.MapY2;

        _uow.FarmingAreas.Update(area);
        await _uow.SaveChangesAsync(ct);
        var administrators = await AreaAdministratorQuery.ByAreaAsync(
            _uow.FarmingAreas.Query(), new[] { area.Id }, ct);
        var stats = await BuildAreaStatsAsync(new[] { area.Id }, ct);
        return ApiResponse<FarmingAreaDto>.Ok(
            MapArea(area, administrators.GetValueOrDefault(area.Id), stats.GetValueOrDefault(area.Id)),
            "Map layout updated.");
    }

    /// <summary>Toạ độ bản đồ là tỉ lệ 0–1 theo kích thước ảnh.</summary>
    private static void ValidateMapRatio(decimal? value, string field)
    {
        if (value is < 0 or > 1)
            throw AppException.BadRequest($"{field} must be within 0..1 (ratio of the map image).");
    }

    private static void ValidateMapPoint(UpdateMapPointRequest req)
    {
        if ((req.MapX is null) != (req.MapY is null))
            throw AppException.BadRequest("MapX and MapY must be sent together (both or none).");
        ValidateMapRatio(req.MapX, "MapX");
        ValidateMapRatio(req.MapY, "MapY");
    }

    public async Task<ApiResponse<FarmAvatarDto>> UploadAvatarAsync(
        Guid? areaId, Stream data, string fileName, string contentType, Guid? uploadedBy, CancellationToken ct = default)
    {
        if (data is null)
            throw AppException.BadRequest("File stream is required.");
        if (string.IsNullOrWhiteSpace(fileName))
            throw AppException.BadRequest("File name is required.");

        var ext = Path.GetExtension(fileName);
        var typeOk = !string.IsNullOrWhiteSpace(contentType) && AvatarContentTypes.Contains(contentType);
        var extOk = !string.IsNullOrWhiteSpace(ext) && AvatarExtensions.Contains(ext);
        if (!typeOk && !extOk)
            throw AppException.BadRequest("Avatar must be jpeg, png, webp, or gif.");
        if (data.CanSeek && data.Length > MaxAvatarBytes)
            throw AppException.BadRequest("Avatar must be <= 5 MB.");

        FarmingArea? area = null;
        if (areaId is Guid id && id != Guid.Empty)
        {
            area = await RequireAreaAsync(id, requireActive: false, ct);
            await EnsureAreaAsync(area.Id, manage: true, ct);
        }
        else
        {
            var user = await _areas.CurrentUserAsync(ct);
            if (user is not null && user.Role != UserRole.FarmAdministrator)
                throw AppException.Forbidden("Chỉ Farm Administrator được tải ảnh khu.");
        }

        var folder = area is null
            ? MediaFolderPath.Join(MediaFolderPath.PendingSegment, MediaFolderPath.AreasLeaf)
            : MediaFolderPath.Join(area.Code, MediaFolderPath.AreasLeaf);
        var uploaded = await _images.UploadAsync(data, fileName, contentType, folder, ct);
        var url = uploaded.ShareLink ?? uploaded.WebContentLink ?? uploaded.WebViewLink
            ?? throw AppException.BadRequest("Upload succeeded but no public URL was returned.");

        var asset = new MediaAsset
        {
            Category = "image",
            FileName = fileName,
            ContentType = string.IsNullOrWhiteSpace(contentType) ? "image/jpeg" : contentType,
            SizeBytes = uploaded.SizeBytes,
            Provider = _images.ProviderName,
            StorageKey = uploaded.StorageKey,
            WebViewLink = uploaded.WebViewLink,
            WebContentLink = uploaded.WebContentLink,
            ShareLink = url,
            IsShared = true,
            UploadedBy = uploadedBy,
            RelatedEntityType = area is null ? "farm-pending" : "farm",
            RelatedEntityId = area?.Id,
            Notes = "farm-avatar"
        };
        await _uow.MediaAssets.AddAsync(asset, ct);

        if (area is not null)
        {
            area.AvatarUrl = url;
            _uow.FarmingAreas.Update(area);
        }

        await _uow.SaveChangesAsync(ct);
        return ApiResponse<FarmAvatarDto>.Ok(
            new FarmAvatarDto(url, uploaded.StorageKey, fileName, _images.ProviderName, uploaded.SizeBytes),
            "Uploaded.");
    }

    /// <summary>
/// Prevents area deletion from invalidating employee
/// assignments or removing Crab Lot relationships.
/// </summary>
private async Task EnsureAreaCanBeDeletedAsync(
    Guid farmingAreaId,
    CancellationToken ct)
{
    var hasManagerAssignments =
        await _uow.FarmManagerAssignments.AnyAsync(
            assignment =>
                assignment.FarmingAreaId == farmingAreaId,
            ct);

    if (hasManagerAssignments)
    {
        throw AppException.Conflict(
            "Cannot delete a farming area with existing "
            + "Farm Manager assignments. "
            + "Remove or update the assignments first.");
    }

    var hasStaffAssignments =
        await _uow.FarmStaffAssignments.AnyAsync(
            assignment =>
                assignment.FarmingAreaId == farmingAreaId,
            ct);

    if (hasStaffAssignments)
    {
        throw AppException.Conflict(
            "Cannot delete a farming area with existing "
            + "Farm Staff assignments. "
            + "Reassign the Staff first.");
    }

    var hasCrabLotLinks =
        await _uow.CrabLotAreas.AnyAsync(
            link =>
                link.FarmingAreaId == farmingAreaId,
            ct);

    if (hasCrabLotLinks)
    {
        throw AppException.Conflict(
            "Cannot delete a farming area associated "
            + "with existing Crab Lots. "
            + "Close the area instead to preserve history.");
    }
}

    /// <summary>
    /// Xoá khu.
    /// Mặc định: chỉ xoá được khi khu đã hết hàng (giữ nguyên hành vi cũ).
    /// cascade=true: xoá luôn cả cây con (cua → hộp → hàng) trong 1 transaction,
    /// và dọn các tham chiếu mềm còn trỏ tới chúng.
    /// </summary>
    public Task<ApiResponse> DeleteAreaAsync(
        Guid id,
        bool cascade = false,
        CancellationToken ct = default)
    {
        return _uow.ExecuteSerializableAsync(
            transactionCt => DeleteAreaCoreAsync(
                id,
                cascade,
                transactionCt),
            ct);
    }

    private async Task<ApiResponse> DeleteAreaCoreAsync(
        Guid id,
        bool cascade,
        CancellationToken ct)
    {
        var area = await RequireAreaAsync(
            id,
            requireActive: false,
            ct);

        await EnsureAreaAsync(
            area.Id,
            manage: true,
            ct);

        // Dependency protection applies to both normal
        // and cascade deletion.
        await EnsureAreaCanBeDeletedAsync(
            area.Id,
            ct);

        if (!cascade)
        {
            var hasRows = await _uow.FarmingRows.AnyAsync(
                r => r.FarmingAreaId == id, ct);
            if (hasRows)
                throw AppException.Conflict("Cannot delete area that still has rows. Delete rows first.");

            _uow.FarmingAreas.Remove(area);
            await AuditConfigAsync("DeleteFarmingArea", "FarmingArea", area.Id, area.Code, ct);
            await _uow.SaveChangesAsync(ct);
            return ApiResponse.Ok("Deleted.");
        }

        // ── Cascade: gom khu → hàng → hộp → cua ────────────────────────────────
        var rows = (await _uow.FarmingRows.FindAsync(r => r.FarmingAreaId == id, ct)).ToList();
        var rowIds = rows.Select(r => r.Id).ToList();

        var boxes = rowIds.Count == 0
            ? new List<Box>()
            : (await _uow.Boxes.FindAsync(b => rowIds.Contains(b.FarmingRowId), ct)).ToList();
        var boxIds = boxes.Select(b => b.Id).ToList();

        // Never cascade-delete production history, even for already released crabs.
        if (boxIds.Count > 0 && (await _uow.CrabBoxAllocations.AnyAsync(a => boxIds.Contains(a.BoxId), ct)
            || await _uow.Crabs.AnyAsync(c => c.BoxId.HasValue && boxIds.Contains(c.BoxId.Value), ct)))
            throw AppException.Conflict("Khu đã có lịch sử nuôi cua. Hãy ngừng hoạt động thay vì xóa.");

        var crabs = boxIds.Count == 0
            ? new List<Crab>()
            : (await _uow.Crabs.FindAsync(
                c => c.BoxId != null && boxIds.Contains(c.BoxId.Value), ct)).ToList();
        var crabIds = crabs.Select(c => c.Id).ToList();

        await RemoveDependentsAsync(crabIds, boxIds, ct);

        foreach (var crab in crabs) _uow.Crabs.Remove(crab);
        foreach (var box in boxes) _uow.Boxes.Remove(box);
        foreach (var row in rows) _uow.FarmingRows.Remove(row);
        _uow.FarmingAreas.Remove(area);

        await ClearOperationRefsAsync(boxIds, crabIds, ct);

        // Một SaveChanges duy nhất => gói trong 1 transaction: lỗi giữa đường thì
        // rollback, không để lại khu bị xoá dở.
        await _uow.SaveChangesAsync(ct);

        return ApiResponse.Ok(
            $"Deleted area '{area.Code}': {rowIds.Count} rows, {boxIds.Count} boxes, {crabIds.Count} crabs.");
    }

    // ─── FarmingRow ─────────────────────────────────────────────────────────

    public async Task<ApiResponse<PagedResult<FarmingRowDto>>> GetRowsAsync(
        FarmingRowFilter filter, CancellationToken ct = default)
    {
        var scope = await _areas.SelectionAsync(filter.FarmingAreaId, ct, filter.FarmingAreaIds);
        var ids = scope?.ToArray();
        var areas = (ids is not null
            ? await _uow.FarmingAreas.FindAsync(a => ids.Contains(a.Id), ct)
            : await _uow.FarmingAreas.GetAllAsync(ct)).ToDictionary(a => a.Id);
        if (ids is not null && filter.PageSize is > 0 && string.IsNullOrWhiteSpace(filter.Search))
        {
            var query = _uow.FarmingRows.Query().AsNoTracking().Where(r => ids.Contains(r.FarmingAreaId));
            if (!string.IsNullOrWhiteSpace(filter.Status))
            {
                var status = ParseFarmStatus(filter.Status);
                query = query.Where(r => r.Status == status);
            }
            else if (filter.IsActive is bool active)
                query = query.Where(r => r.IsActive == active);
            var page = await query.OrderBy(r => r.SortOrder).ThenBy(r => r.Code).ThenBy(r => r.Name).ThenBy(r => r.Id)
                .ReadPageAsync(filter.Page, filter.PageSize.Value, ct);
            var pageStats = await BuildRowStatsAsync(page.Items.Select(r => r.Id), ct);
            return ApiResponse<PagedResult<FarmingRowDto>>.Ok(page.MapItems(
                r => MapRow(r, areas.GetValueOrDefault(r.FarmingAreaId), pageStats.GetValueOrDefault(r.Id))));
        }

        var all = ids is not null
            ? await _uow.FarmingRows.FindAsync(r => ids.Contains(r.FarmingAreaId), ct)
            : await _uow.FarmingRows.GetAllAsync(ct);
        var q = all.AsEnumerable();
        if (scope is not null)
            q = q.Where(row => scope.Contains(row.FarmingAreaId));

        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            var status = ParseFarmStatus(filter.Status);
            q = q.Where(r => r.Status == status);
        }
        else if (filter.IsActive.HasValue)
            q = q.Where(r => r.IsActive == filter.IsActive.Value);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var s = filter.Search.Trim();
            q = q.Where(r =>
                r.Name.Contains(s, StringComparison.OrdinalIgnoreCase)
                || r.Code.Contains(s, StringComparison.OrdinalIgnoreCase)
                || (r.Location?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false)
                || (r.Description?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false)
                || (areas.TryGetValue(r.FarmingAreaId, out var area)
                    && (area.Name.Contains(s, StringComparison.OrdinalIgnoreCase)
                        || area.Code.Contains(s, StringComparison.OrdinalIgnoreCase))));
        }

        var list = q.OrderBy(r => r.SortOrder).ThenBy(r => r.Code).ThenBy(r => r.Name).ThenBy(r => r.Id).ToList();
        var stats = await BuildRowStatsAsync(list.Select(r => r.Id), ct);
        return ApiResponse<PagedResult<FarmingRowDto>>.Ok(
            Page(list, filter.Page, filter.PageSize,
                r => MapRow(r, areas.GetValueOrDefault(r.FarmingAreaId), stats.GetValueOrDefault(r.Id))));
    }

    public async Task<ApiResponse<FarmingRowDto>> GetRowByIdAsync(Guid id, CancellationToken ct = default)
    {
        var row = await RequireRowAsync(id, requireActive: false, ct);
        await EnsureAreaAsync(row.FarmingAreaId, manage: false, ct);
        var area = await _uow.FarmingAreas.GetByIdAsync(row.FarmingAreaId, ct);
        var stats = await BuildRowStatsAsync(new[] { row.Id }, ct);
        return ApiResponse<FarmingRowDto>.Ok(MapRow(row, area, stats.GetValueOrDefault(row.Id)));
    }

    public async Task<ApiResponse<NextRowCodeDto>> GetNextRowCodeAsync(CancellationToken ct = default)
        => ApiResponse<NextRowCodeDto>.Ok(new NextRowCodeDto(await PeekNextRowCodeAsync(ct)));

    private async Task<T> RunFarmMutationAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken ct)
    {
        try { return await _uow.ExecuteSerializableAsync(action, ct); }
        catch (DbUpdateConcurrencyException)
        {
            throw AppException.Conflict("Dữ liệu đã thay đổi. Vui lòng tải lại trước khi tiếp tục.");
        }
        catch (Exception ex) when (ex.GetBaseException() is System.Data.Common.DbException { SqlState: "23505" or "40001" })
        {
            throw AppException.Conflict("Dữ liệu bị trùng hoặc vừa được cập nhật. Vui lòng tải lại trước khi lưu.");
        }
    }

    private async Task EnsureRowsVacantAsync(Guid[] rows, CancellationToken ct)
    {
        if (rows.Length == 0) return;
        var boxes = (await _uow.Boxes.FindAsync(b => rows.Contains(b.FarmingRowId), ct)).ToList();
        var ids = boxes.Select(b => b.Id).ToArray();
        if (ids.Length == 0) return;
        if (boxes.Any(b => b.IsOccupied)
            || await _uow.CrabBoxAllocations.AnyAsync(a => ids.Contains(a.BoxId) && a.EndTime == null, ct)
            || await _uow.Crabs.AnyAsync(c => c.BoxId.HasValue && ids.Contains(c.BoxId.Value) &&
                (c.Status == CrabStatus.Alive || c.Status == CrabStatus.Molting ||
                 c.Status == CrabStatus.Quarantined || c.Status == CrabStatus.PendingDeath), ct))
            throw AppException.Conflict("Còn hộp đang có cua hoặc phân bổ chưa kết thúc.");
    }

    public Task<ApiResponse<FarmingRowDto>> CreateRowAsync(CreateFarmingRowRequest req, CancellationToken ct = default)
        => RunFarmMutationAsync(token => CreateRowCoreAsync(req, token), ct);

    private async Task<ApiResponse<FarmingRowDto>> CreateRowCoreAsync(CreateFarmingRowRequest req, CancellationToken ct = default)
    {
        if (req.FarmingAreaId == Guid.Empty)
            throw AppException.BadRequest("FarmingAreaId is required — row must belong to an area.");
        if (string.IsNullOrWhiteSpace(req.Name))
            throw AppException.BadRequest("Name is required.");
        // Older clients can still create by name only, using the standard 3 × 5 rack.
        var frame = RowFrame.FromCounts(req.TierCount, req.ColumnCount) ?? new RowFrame(3, 5);
        if (req.SortOrder is < 0)
            throw AppException.BadRequest("SortOrder must be >= 0.");

        var area = await RequireAreaAsync(req.FarmingAreaId, requireActive: true, ct);
        await EnsureAreaAsync(area.Id, manage: true, ct);
        var status = ParseFarmStatus(req.Status, FarmStatus.Active);
        var name = req.Name.Trim();
        var sameArea = await _uow.FarmingRows.FindAsync(r => r.FarmingAreaId == area.Id, ct);
        if (sameArea.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw AppException.BadRequest("Tên dãy đã tồn tại trong khu vực này.");

        var row = new FarmingRow
        {
            FarmingAreaId = area.Id,
            Code = await AllocateRowCodeAsync(ct),
            Name = name,
            Location = NormalizeOptional(req.Location),
            Description = NormalizeOptional(req.Description),
            TierCount = frame.Tiers,
            ColumnCount = frame.Columns,
            Capacity = frame.Capacity,
            SortOrder = req.SortOrder ?? 1
        };
        ApplyStatus(row, status);
        await _uow.FarmingRows.AddAsync(row, ct);
        await AuditConfigAsync("CreateFarmingRow", "FarmingRow", row.Id, row.Code, ct);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<FarmingRowDto>.Ok(MapRow(row, area), "Created.");
    }

    public Task<ApiResponse<FarmingRowDto>> UpdateRowAsync(Guid id, UpdateFarmingRowRequest req, CancellationToken ct = default)
        => RunFarmMutationAsync(token => UpdateRowCoreAsync(id, req, token), ct);

    private async Task<ApiResponse<FarmingRowDto>> UpdateRowCoreAsync(Guid id, UpdateFarmingRowRequest req, CancellationToken ct = default)
    {
        var row = await RequireRowAsync(id, requireActive: false, ct);
        await EnsureAreaAsync(row.FarmingAreaId, manage: true, ct);
        var nextStatus = !string.IsNullOrWhiteSpace(req.Status) ? ParseFarmStatus(req.Status)
            : req.IsActive is bool active ? (active ? FarmStatus.Active : FarmStatus.Closed) : row.Status;
        if (nextStatus == FarmStatus.Active)
            await RequireAreaAsync(row.FarmingAreaId, requireActive: true, ct);
        else if (row.IsActive || nextStatus != row.Status)
            await EnsureRowsVacantAsync([row.Id], ct);
        if (req.StatusOnly) req = new(row.Name);
        if (string.IsNullOrWhiteSpace(req.Name))
            throw AppException.BadRequest("Name is required.");
        if (req.SortOrder is < 0)
            throw AppException.BadRequest("SortOrder must be >= 0.");

        var frame = RowFrame.FromCounts(req.TierCount, req.ColumnCount);
        var newName = req.Name.Trim();
        var sameArea = await _uow.FarmingRows.FindAsync(r => r.FarmingAreaId == row.FarmingAreaId, ct);
        if (sameArea.Any(r => r.Id != id && string.Equals(r.Name, newName, StringComparison.OrdinalIgnoreCase)))
            throw AppException.BadRequest("Tên dãy đã tồn tại trong khu vực này.");

        if (frame != null)
        {
            var boxes = (await _uow.Boxes.FindAsync(b => b.FarmingRowId == id, ct)).ToList();
            if (frame.Capacity < boxes.Count)
                throw AppException.BadRequest($"Sức chứa mới ({frame.Capacity}) không được nhỏ hơn số hộp hiện có ({boxes.Count}).");
            PreparePositions(frame, boxes);
            row.TierCount = frame.Tiers;
            row.ColumnCount = frame.Columns;
            row.Capacity = frame.Capacity;
            await SimulationSlots.SyncAsync(_uow, row, boxes, ct);
        }

        row.Name = newName;
        if (req.Location is not null)
            row.Location = NormalizeOptional(req.Location);
        if (req.Description is not null)
            row.Description = NormalizeOptional(req.Description);
        if (req.SortOrder is int sort)
            row.SortOrder = sort;

        ApplyStatus(row, nextStatus);

        _uow.FarmingRows.Update(row);
        await AuditConfigAsync("UpdateFarmingRow", "FarmingRow", row.Id, row.Code, ct);
        await _uow.SaveChangesAsync(ct);

        var area = await _uow.FarmingAreas.GetByIdAsync(row.FarmingAreaId, ct);
        var stats = await BuildRowStatsAsync(new[] { row.Id }, ct);
        return ApiResponse<FarmingRowDto>.Ok(MapRow(row, area, stats.GetValueOrDefault(row.Id)));
    }

    public async Task<ApiResponse<FarmingRowDto>> UpdateRowMapAsync(
        Guid id, UpdateMapPointRequest req, CancellationToken ct = default)
    {
        var row = await RequireRowAsync(id, requireActive: false, ct);
        await EnsureAreaAsync(row.FarmingAreaId, manage: true, ct);
        ValidateMapPoint(req);

        row.MapX = req.MapX;
        row.MapY = req.MapY;
        _uow.FarmingRows.Update(row);
        await _uow.SaveChangesAsync(ct);

        var area = await _uow.FarmingAreas.GetByIdAsync(row.FarmingAreaId, ct);
        var stats = await BuildRowStatsAsync(new[] { row.Id }, ct);
        return ApiResponse<FarmingRowDto>.Ok(
            MapRow(row, area, stats.GetValueOrDefault(row.Id)), "Map position updated.");
    }

    public async Task<ApiResponse> DeleteRowAsync(Guid id, CancellationToken ct = default)
    {
        var row = await RequireRowAsync(id, requireActive: false, ct);
        await EnsureAreaAsync(row.FarmingAreaId, manage: true, ct);

        var hasBoxes = await _uow.Boxes.AnyAsync(b => b.FarmingRowId == id, ct);
        if (hasBoxes)
            throw AppException.Conflict("Cannot delete row that still has boxes. Delete boxes first.");

        if (await _uow.CameraRails.AnyAsync(r => r.FarmingRowId == id, ct))
            throw AppException.Conflict("Hãy gỡ khung ray khỏi dãy trước khi xóa dãy.");
        _uow.FarmingRows.Remove(row);
        await AuditConfigAsync("DeleteFarmingRow", "FarmingRow", row.Id, row.Code, ct);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse.Ok("Deleted.");
    }

    // ─── Box ────────────────────────────────────────────────────────────────

    public async Task<ApiResponse<PagedResult<BoxDto>>> GetBoxesAsync(BoxFilter filter, CancellationToken ct = default)
    {
        var scope = await _areas.SelectionAsync(filter.FarmingAreaId, ct, filter.FarmingAreaIds);
        if (filter.FarmingRowId is Guid requestedRow && requestedRow != Guid.Empty)
            await _areas.EnsureRowAsync(requestedRow, manage: false, ct);

        // Search can depend on crab data. Only page before enrichment for plain inventory reads.
        var pageInDatabase = scope is not null && filter.PageSize is > 0 && filter.IsOccupied is null
            && string.IsNullOrWhiteSpace(filter.Code) && string.IsNullOrWhiteSpace(filter.Status);
        var ctx = await LoadBoxContextAsync(ct, scope, filter.FarmingAreaId, filter.FarmingRowId,
            pageInDatabase ? filter : null);
        if (ctx.BoxPage is { } boxPage)
            return ApiResponse<PagedResult<BoxDto>>.Ok(boxPage.MapItems(b => MapBox(b, ctx)));
        // Keep the authorization boundary at response construction as well as in SQL.
        var q = ctx.Boxes.Where(box =>
            ctx.Rows.TryGetValue(box.FarmingRowId, out var row) &&
            (scope is null || scope.Contains(row.FarmingAreaId)) &&
            (!filter.FarmingAreaId.HasValue || row.FarmingAreaId == filter.FarmingAreaId) &&
            (!filter.FarmingRowId.HasValue || row.Id == filter.FarmingRowId));

        if (filter.IsOccupied.HasValue)
            q = q.Where(b => b.IsOccupied == filter.IsOccupied.Value);
        if (!string.IsNullOrWhiteSpace(filter.Status))
            q = q.Where(b => string.Equals(b.Status, filter.Status, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(filter.Code))
        {
            var code = filter.Code.Trim();
            q = q.Where(b => BoxMatchesSearch(b, ctx, code));
        }

        return ApiResponse<PagedResult<BoxDto>>.Ok(
            Page(q.OrderBy(b => b.Code).ThenBy(b => b.Id), filter.Page, filter.PageSize, b => MapBox(b, ctx)));
    }

    public async Task<ApiResponse<BoxDto>> GetBoxByIdAsync(Guid id, CancellationToken ct = default)
    {
        var box = await RequireBoxAsync(id, ct);
        await EnsureAreaAsync(await AreaIdOfBoxAsync(box, ct), manage: false, ct);
        var ctx = await LoadBoxContextAsync(ct);
        return ApiResponse<BoxDto>.Ok(MapBox(box, ctx));
    }

    public async Task<ApiResponse<FarmAvailabilityDto>> GetAvailabilityAsync(
        Guid? farmingAreaId, Guid? farmingRowId, CancellationToken ct = default)
    {
        if (farmingAreaId is Guid areaId && areaId != Guid.Empty)
            await EnsureAreaAsync(areaId, manage: false, ct);
        if (farmingRowId is Guid rowId && rowId != Guid.Empty)
        {
            var row = await RequireRowAsync(rowId, requireActive: false, ct);
            await EnsureAreaAsync(row.FarmingAreaId, manage: false, ct);
            if (farmingAreaId is Guid requestedArea && requestedArea != Guid.Empty && row.FarmingAreaId != requestedArea)
                throw AppException.BadRequest("Dãy không thuộc khu đã chọn.");
        }

        var snapshot = await BuildAvailabilityAsync(farmingAreaId, farmingRowId, ct);
        return ApiResponse<FarmAvailabilityDto>.Ok(snapshot);
    }

    private BoxPositions PreparePositions(RowFrame? frame, IEnumerable<Box> boxes)
    {
        var positions = new BoxPositions(frame, boxes);
        if (frame != null)
        {
            foreach (var box in boxes.Where(b => !b.TierNumber.HasValue).OrderBy(b => b.Code, StringComparer.OrdinalIgnoreCase).ThenBy(b => b.Id))
            {
                positions.Place(box);
                _uow.Boxes.Update(box);
            }
        }
        return positions;
    }

    public Task<ApiResponse<BoxDto>> CreateBoxAsync(CreateBoxRequest req, CancellationToken ct = default)
        => RunFarmMutationAsync(token => CreateBoxCoreAsync(req, token), ct);

    private async Task<ApiResponse<BoxDto>> CreateBoxCoreAsync(CreateBoxRequest req, CancellationToken ct = default)
    {
        if (req.FarmingRowId == Guid.Empty)
            throw AppException.BadRequest("FarmingRowId is required — box must belong to a row.");

        var row = await RequireRowAsync(req.FarmingRowId, requireActive: true, ct);

        // Auto-fill Area from Row (parent). If client sends AreaId, it must match.
        if (req.FarmingAreaId is Guid sentArea && sentArea != Guid.Empty && sentArea != row.FarmingAreaId)
            throw AppException.BadRequest(
                $"FarmingAreaId does not match row '{row.Name}'. Omit farmingAreaId to auto-fill.");

        var area = await RequireAreaAsync(row.FarmingAreaId, requireActive: true, ct);
        await EnsureAreaAsync(area.Id, manage: true, ct);

        var existing = (await _uow.Boxes.FindAsync(b => b.FarmingRowId == row.Id, ct)).ToList();
        if (row.Capacity > 0 && existing.Count >= row.Capacity)
            throw AppException.Conflict($"Dãy '{row.Name}' đã đủ {row.Capacity} hộp.");

        string code;
        if (string.IsNullOrWhiteSpace(req.Code))
        {
            code = await NextGlobalBoxCodeAsync(ct);
        }
        else
        {
            code = req.Code.Trim();
            if (await _uow.Boxes.AnyAsync(b => b.Code == code, ct))
                throw AppException.Conflict($"Box code '{code}' already exists.");
        }

        var box = new Box { FarmingRowId = row.Id, Code = code, Status = "empty" };
        var positions = PreparePositions(RowFrame.FromCounts(row.TierCount, row.ColumnCount), existing);
        positions.Place(box, req.TierNumber, req.ColumnNumber);
        await _uow.Boxes.AddAsync(box, ct);
        await SimulationSlots.SyncAsync(_uow, row, existing.Append(box), ct);
        await AuditConfigAsync("CreateBox", "Box", box.Id, box.Code, ct);
        await _uow.SaveChangesAsync(ct);
        await _boxQr.EnsureBoxQrAsync(box.Id, ct);

        var ctx = await LoadBoxContextAsync(ct);
        return ApiResponse<BoxDto>.Ok(MapBox(box, ctx), $"Created under {area.Name} / {row.Name}.");
    }

    public Task<ApiResponse<IReadOnlyList<BoxDto>>> CreateBoxesBulkAsync(
        Guid rowId, int quantity, IReadOnlyList<BoxPositionRequest>? selected = null, CancellationToken ct = default)
        => RunFarmMutationAsync(token => CreateBoxesBulkCoreAsync(rowId, quantity, selected, token), ct);

    private async Task<ApiResponse<IReadOnlyList<BoxDto>>> CreateBoxesBulkCoreAsync(
        Guid rowId, int quantity, IReadOnlyList<BoxPositionRequest>? selected, CancellationToken ct)
    {
        if (quantity is < 1 or > 100)
            throw AppException.BadRequest("Mỗi lần tạo từ 1 đến 100 hộp.");
        if (selected != null && (selected.Count != quantity || selected.Any(p => p == null)))
            throw AppException.BadRequest("Mỗi hộp cần đúng một vị trí trên kệ.");

        var row = await RequireRowAsync(rowId, requireActive: true, ct);
        await RequireAreaAsync(row.FarmingAreaId, requireActive: true, ct);
        await EnsureAreaAsync(row.FarmingAreaId, manage: true, ct);

        var existing = (await _uow.Boxes.FindAsync(b => b.FarmingRowId == row.Id, ct)).ToList();
        var boxCount = existing.Count;
        if (row.Capacity > 0)
        {
            var remaining = row.Capacity - boxCount;
            if (remaining <= 0)
                throw AppException.Conflict(
                    $"Dãy '{row.Name}' đã đủ {row.Capacity} hộp.");
            if (quantity > remaining)
                throw AppException.Conflict(
                    $"Dãy '{row.Name}' chỉ còn {remaining} ô trống.");
        }

        var positions = PreparePositions(RowFrame.FromCounts(row.TierCount, row.ColumnCount), existing);
        // Validate the entire selection before adding entities or generating QR codes.
        var created = new List<Box>(quantity);
        for (var i = 0; i < quantity; i++)
        {
            var box = new Box { FarmingRowId = row.Id, Status = "empty" };
            var slot = selected?[i];
            positions.Place(box, slot?.TierNumber, slot?.ColumnNumber);
            created.Add(box);
        }
        var codes = await AllocateBoxCodesAsync(quantity, ct);
        for (var i = 0; i < created.Count; i++)
        {
            created[i].Code = codes[i];
            await _uow.Boxes.AddAsync(created[i], ct);
        }
        await SimulationSlots.SyncAsync(_uow, row, existing.Concat(created), ct);
        await _uow.SaveChangesAsync(ct);
        foreach (var box in created)
            await _boxQr.EnsureBoxQrAsync(box.Id, ct);

        var ctx = await LoadBoxContextAsync(ct);
        return ApiResponse<IReadOnlyList<BoxDto>>.Ok(
            created.Select(b => MapBox(b, ctx)).ToList(),
            $"Created {created.Count} box(es) under {row.Name}.");
    }

    /// <summary>Next farm-wide box code: BOX-0001, BOX-0002, …</summary>
    private async Task<string> NextGlobalBoxCodeAsync(CancellationToken ct)
    {
        var n = await NextGlobalBoxNumberAsync(ct);
        return $"BOX-{n:D4}";
    }

    /// <summary>Next free BOX-#### number (first unused, then max+1).</summary>
    private async Task<int> NextGlobalBoxNumberAsync(CancellationToken ct)
    {
        const string prefix = "BOX-";
        var boxes = await _uow.Boxes.GetAllAsync(ct);
        var used = new HashSet<int>();
        var max = 0;
        foreach (var b in boxes)
        {
            if (string.IsNullOrWhiteSpace(b.Code)) continue;
            if (!b.Code.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var suffix = b.Code[prefix.Length..];
            if (!int.TryParse(suffix, out var n)) continue;
            used.Add(n);
            if (n > max) max = n;
        }

        for (var i = 1; i <= max + 1; i++)
        {
            if (!used.Contains(i))
                return i;
        }

        return max + 1;
    }

    /// <summary>Allocate N unused BOX-#### codes (skips gaps / deleted numbers).</summary>
    private async Task<List<string>> AllocateBoxCodesAsync(int count, CancellationToken ct)
    {
        const string prefix = "BOX-";
        var boxes = await _uow.Boxes.GetAllAsync(ct);
        var used = new HashSet<int>();
        var max = 0;
        foreach (var b in boxes)
        {
            if (string.IsNullOrWhiteSpace(b.Code)) continue;
            if (!b.Code.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var suffix = b.Code[prefix.Length..];
            if (!int.TryParse(suffix, out var n)) continue;
            used.Add(n);
            if (n > max) max = n;
        }

        var codes = new List<string>(count);
        for (var i = 1; codes.Count < count; i++)
        {
            if (used.Contains(i)) continue;
            used.Add(i);
            codes.Add($"{prefix}{i:D4}");
        }
        return codes;
    }

    public Task<ApiResponse<BoxDto>> UpdateBoxAsync(Guid id, UpdateBoxRequest req, CancellationToken ct = default)
        => RunFarmMutationAsync(token => UpdateBoxCoreAsync(id, req, token), ct);

    private async Task<ApiResponse<BoxDto>> UpdateBoxCoreAsync(Guid id, UpdateBoxRequest req, CancellationToken ct = default)
    {
        var box = await RequireBoxAsync(id, ct);
        await EnsureAreaAsync(await AreaIdOfBoxAsync(box, ct), manage: true, ct);
        if (string.IsNullOrWhiteSpace(req.Code))
            throw AppException.BadRequest("Code is required.");

        var code = req.Code.Trim();
        if (await _uow.Boxes.AnyAsync(b => b.Code == code && b.Id != id, ct))
            throw AppException.Conflict($"Box code '{code}' already exists.");

        if ((req.ExpectedCode is not null && req.ExpectedCode != box.Code) ||
            (req.ExpectedStatus is not null && req.ExpectedStatus != box.Status) ||
            (req.ExpectedTierNumber.HasValue && req.ExpectedTierNumber != box.TierNumber) ||
            (req.ExpectedColumnNumber.HasValue && req.ExpectedColumnNumber != box.ColumnNumber))
            throw AppException.Conflict("Hộp đã thay đổi. Hãy tải lại trước khi lưu.");
        if (code != box.Code && await _uow.QrCodes.AnyAsync(q => q.BoxId == box.Id && q.IsActive, ct))
            throw AppException.Conflict("Hộp đã có mã QR. Không thể thay đổi mã hộp.");

        // Configuration edits cannot invent or remove an occupied allocation.
        var occupied = await HasLiveCrabAsync(box.Id, ct);
        if (req.IsOccupied != occupied)
            throw AppException.Conflict("Không thể sửa số cua trong hộp qua cấu hình; dùng luồng phân bổ/chuyển/thu hoạch.");
        var status = string.IsNullOrWhiteSpace(req.Status) ? box.Status : req.Status;
        var normalized = NormalizeBoxOperationalStatus(status, occupied);
        if (req.TierNumber != null || req.ColumnNumber != null)
        {
            var row = await RequireRowAsync(box.FarmingRowId, requireActive: true, ct);
            var otherBoxes = await _uow.Boxes.FindAsync(b => b.FarmingRowId == row.Id && b.Id != id, ct);
            var positions = new BoxPositions(RowFrame.FromCounts(row.TierCount, row.ColumnCount), otherBoxes);
            positions.Place(box, req.TierNumber, req.ColumnNumber);
            await SimulationSlots.SyncAsync(_uow, row, otherBoxes.Append(box), ct);
        }
        var oldStatus = box.Status;
        var oldOccupied = box.IsOccupied;
        box.Code = code;
        box.Status = normalized;
        box.IsOccupied = occupied;
        _uow.Boxes.Update(box);
        await RecordBoxStateChangeAsync(box, oldStatus, oldOccupied, "Configuration update", ct);
        await AuditConfigAsync("UpdateBox", "Box", box.Id, box.Code, ct);
        await _uow.SaveChangesAsync(ct);

        var ctx = await LoadBoxContextAsync(ct);
        return ApiResponse<BoxDto>.Ok(MapBox(box, ctx));
    }

    public Task<ApiResponse<BoxDto>> UpdateBoxStatusAsync(
        Guid boxId, UpdateBoxStatusRequest req, CancellationToken ct = default)
        => RunFarmMutationAsync(token => UpdateBoxStatusCoreAsync(boxId, req, token), ct);

    private async Task<ApiResponse<BoxDto>> UpdateBoxStatusCoreAsync(
        Guid boxId, UpdateBoxStatusRequest req, CancellationToken ct = default)
    {
        var box = await RequireBoxAsync(boxId, ct);
        await EnsureAreaAsync(await AreaIdOfBoxAsync(box, ct), manage: false, ct);
        var actor = await _areas.CurrentUserAsync(ct);
        if (actor is not null && actor.Role != UserRole.FarmStaff)
            throw AppException.Forbidden("Chỉ Farm Staff được cập nhật trạng thái vận hành hộp.");
        var occupied = await HasLiveCrabAsync(box.Id, ct);
        if (req.IsOccupied != occupied)
            throw AppException.Conflict("Trạng thái chiếm hộp phải khớp phân bổ cua thực tế.");
        var normalized = NormalizeBoxOperationalStatus(req.Status, occupied);
        var oldStatus = box.Status;
        var oldOccupied = box.IsOccupied;
        box.Status = normalized;
        box.IsOccupied = occupied;
        _uow.Boxes.Update(box);
        await RecordBoxStateChangeAsync(box, oldStatus, oldOccupied, "Manual status update", ct);

        await _uow.SaveChangesAsync(ct);

        var ctx = await LoadBoxContextAsync(ct);
        return ApiResponse<BoxDto>.Ok(MapBox(box, ctx));
    }

    private async Task<bool> HasLiveCrabAsync(Guid boxId, CancellationToken ct)
    {
        return await _uow.CrabBoxAllocations.AnyAsync(x => x.BoxId == boxId && x.EndTime == null, ct)
            || await _uow.Crabs.AnyAsync(x => x.BoxId == boxId &&
                (x.Status == CrabStatus.Alive || x.Status == CrabStatus.Molting || x.Status == CrabStatus.Quarantined || x.Status == CrabStatus.PendingDeath), ct);
    }

    private static string NormalizeBoxOperationalStatus(string? status, bool occupied)
    {
        if (!BoxStatuses.IsValid(status)) throw AppException.BadRequest("Trạng thái hộp không hợp lệ.");
        var normalized = BoxStatuses.Normalize(status!);
        if (!SyncMutationPolicy.IsBoxStatusConsistent(normalized, occupied))
            throw AppException.Conflict("Trạng thái hộp không khớp phân bổ cua thực tế.");
        return normalized;
    }

    private async Task RecordBoxStateChangeAsync(Box box, string? oldStatus, bool oldOccupied,
        string reason, CancellationToken ct)
    {
        if (string.Equals(oldStatus, box.Status, StringComparison.OrdinalIgnoreCase) && oldOccupied == box.IsOccupied) return;
        await _uow.BoxStatusHistories.AddAsync(new BoxStatusHistory
        {
            BoxId = box.Id,
            OldStatus = oldStatus,
            NewStatus = box.Status ?? throw AppException.Conflict("Trạng thái hộp mới chưa được xác định."),
            OldIsOccupied = oldOccupied,
            NewIsOccupied = box.IsOccupied,
            ChangedAt = DateTime.UtcNow,
            Reason = reason,
            ChangedByUserId = (await _areas.CurrentUserAsync(ct))?.Id
        }, ct);
    }

    public async Task<ApiResponse<BoxDto>> UpdateBoxMapAsync(
        Guid boxId, UpdateMapPointRequest req, CancellationToken ct = default)
    {
        var box = await RequireBoxAsync(boxId, ct);
        await EnsureAreaAsync(await AreaIdOfBoxAsync(box, ct), manage: true, ct);
        ValidateMapPoint(req);

        box.MapX = req.MapX;
        box.MapY = req.MapY;
        _uow.Boxes.Update(box);
        await _uow.SaveChangesAsync(ct);

        var ctx = await LoadBoxContextAsync(ct);
        return ApiResponse<BoxDto>.Ok(MapBox(box, ctx), "Map position updated.");
    }

    public async Task<ApiResponse> DeleteBoxAsync(Guid id, CancellationToken ct = default)
    {
        var box = await RequireBoxAsync(id, ct);
        await EnsureAreaAsync(await AreaIdOfBoxAsync(box, ct), manage: true, ct);
        var crabsInBox = await _uow.Crabs.Query()
            .Include(c => c.BoxAllocations)
            .Where(c => c.BoxAllocations.Any(a => a.BoxId == id && a.EndTime == null))
            .ToListAsync(ct);
        var hasCrabs = crabsInBox.Any(IsCrabAlive); if (hasCrabs)
            throw AppException.Conflict("Cannot delete box with live crabs. Move/harvest first.");

        var openAlloc = await _uow.CrabBoxAllocations.AnyAsync(a => a.BoxId == id && a.EndTime == null, ct);
        if (openAlloc)
            throw AppException.Conflict("Box still has an open allocation. Move the crab first.");
        if (await _uow.CrabBoxAllocations.AnyAsync(a => a.BoxId == id, ct)
            || await _uow.Crabs.AnyAsync(c => c.BoxId == id, ct))
            throw AppException.Conflict("Hộp đã có lịch sử nuôi cua. Hãy chuyển sang bảo trì thay vì xóa.");

        foreach (var slot in await _uow.RailBoxSlots.FindAsync(s => s.BoxId == id, ct))
        {
            var rail = await _uow.CameraRails.GetByIdAsync(slot.CameraRailId, ct);
            if (rail?.OperationMode != CameraRail.Simulation || rail.FarmingRowId != box.FarmingRowId)
                throw AppException.Conflict("Hãy gỡ hộp khỏi ray phần cứng trước khi xóa.");
            _uow.RailBoxSlots.Remove(slot);
        }
        var qrs = await _uow.QrCodes.FindAsync(q => q.BoxId == id, ct);
        foreach (var qr in qrs)
            _uow.QrCodes.Remove(qr);

        _uow.Boxes.Remove(box);
        await AuditConfigAsync("DeleteBox", "Box", box.Id, box.Code, ct);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse.Ok("Deleted.");
    }

    // ─── Crab ───────────────────────────────────────────────────────────────

    public async Task<ApiResponse<PagedResult<CrabDto>>> GetCrabsAsync(int page, int pageSize, Guid? farmingAreaId = null,
        CancellationToken ct = default, Guid? crabLotId = null)
    {
        var query = _uow.Crabs.Query();
        if (crabLotId is Guid lotId)
        {
            query = query.Where(crab => crab.CrabLotId == lotId &&
                (crab.BoxId != null || crab.BoxAllocations.Any()));
        }
        var all = await query.Include(c => c.BoxAllocations)
                    .Include(c => c.MoltingRecords)
                    .ToListAsync(ct);
        var ctx = await LoadBoxContextAsync(ct);
        var scope = await ScopeAreaIdsAsync(ct);
        if (farmingAreaId is Guid requestedAreaId && requestedAreaId != Guid.Empty)
            await EnsureAreaAsync(requestedAreaId, manage: false, ct);
        Guid? CrabAreaId(Crab crab)
        {
            var boxId = LastKnownBoxId(crab, ctx);
            var box = ctx.Boxes.FirstOrDefault(candidate => candidate.Id == boxId);
            return box is not null
                && ctx.Rows.TryGetValue(box.FarmingRowId, out var row)
                ? row.FarmingAreaId
                : null;
        }
        if (scope is not null)
            all = all.Where(crab =>
            {
                var areaId = CrabAreaId(crab);
                return areaId.HasValue && scope.Contains(areaId.Value);
            }).ToList();
        if (farmingAreaId is Guid areaId && areaId != Guid.Empty)
        {
            all = all.Where(crab => CrabAreaId(crab) == areaId).ToList();
        }
        int? size = pageSize <= 0 ? null : pageSize;
        return ApiResponse<PagedResult<CrabDto>>.Ok(
            Page(all.OrderByDescending(c => c.CreatedAt), page, size,
                c => MapCrab(c, ctx, includeStockingLocation: crabLotId.HasValue)));
    }

    public async Task<ApiResponse<NextCrabCodeDto>> GetNextCrabCodeAsync(CancellationToken ct = default)
    {
        var code = await CrabCodeAllocator.PeekNextAsync(_uow, ct);
        return ApiResponse<NextCrabCodeDto>.Ok(new NextCrabCodeDto(code, $"QR-{code}"));
    }

    public async Task<ApiResponse<CrabDto>> GetCrabByIdAsync(Guid id, CancellationToken ct = default)
    {
        var crab = await _uow.Crabs.Query()
            .Include(c => c.BoxAllocations)
            .Include(c => c.MoltingRecords)
            .FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw AppException.NotFound("Crab");
        await EnsureCrabAreaAsync(crab, ct);
        var ctx = await LoadBoxContextAsync(ct);
        var lot = crab.CrabLotId != Guid.Empty
            ? await _uow.CrabLots.GetByIdAsync(crab.CrabLotId, ct)
            : null;
        var latestAi = (await _uow.CrabAiAnalyses.FindAsync(a => a.CrabId == id, ct))
            .OrderByDescending(a => a.AnalyzedAt)
            .FirstOrDefault();
        return ApiResponse<CrabDto>.Ok(MapCrab(crab, ctx, lot, latestAi));
    }

    public async Task<ApiResponse<CrabProfileDto>> GetCrabProfileAsync(Guid id, CancellationToken ct = default)
    {
        var crab = await _uow.Crabs.Query()
            .Include(c => c.BoxAllocations)
            .Include(c => c.MoltingRecords)
            .FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw AppException.NotFound("Crab");
        await EnsureCrabAreaAsync(crab, ct);
        var ctx = await LoadBoxContextAsync(ct);
        var lot = crab.CrabLotId != Guid.Empty
            ? await _uow.CrabLots.GetByIdAsync(crab.CrabLotId, ct)
            : null;
        var analyses = (await _uow.CrabAiAnalyses.FindAsync(a => a.CrabId == id, ct))
            .OrderByDescending(a => a.AnalyzedAt)
            .ToList();
        var latestAi = analyses.FirstOrDefault();
        var dto = MapCrab(crab, ctx, lot, latestAi);

        var box = ctx.Boxes.FirstOrDefault(b => b.Id == dto.BoxId);
        ctx.Rows.TryGetValue(box?.FarmingRowId ?? dto.FarmingRowId, out var row);
        ctx.Areas.TryGetValue(row?.FarmingAreaId ?? dto.FarmingAreaId, out var area);

        var recs = (await _uow.AiRecommendations.FindAsync(
                r => r.RelatedEntityId == id && r.RelatedEntityType == "Crab", ct))
            .OrderByDescending(r => r.CreatedAt)
            .ToList();
        var recommendation = FirstNonEmpty(
            latestAi?.AnomalyNote,
            recs.FirstOrDefault()?.Recommendation,
            RecommendFromPrediction(dto.AiPrediction ?? latestAi?.Prediction));

        var media = dto.ImageUrls.ToList();
        foreach (var url in analyses.Select(a => a.MediaUrl).Where(u => !string.IsNullOrWhiteSpace(u)))
        {
            if (!media.Contains(url!)) media.Add(url!);
        }
        var assets = (await _uow.MediaAssets.FindAsync(m => m.CrabId == id, ct)).ToList();
        var harvestLines = await _uow.HarvestLines.FindAsync(line => line.CrabId == id, ct);
        var voucherIds = harvestLines.Select(line => line.HarvestVoucherId).Distinct().ToArray();
        var harvestPhotos = harvestLines.SelectMany(line => JsonStringList.Parse(line.PhotoUrlsJson))
            .ToHashSet(StringComparer.Ordinal);
        if (voucherIds.Length > 0)
        {
            var vouchers = await _uow.HarvestVouchers.FindAsync(v => voucherIds.Contains(v.Id), ct);
            harvestPhotos.UnionWith(vouchers.SelectMany(v => JsonStringList.Parse(v.PhotoUrlsJson)));
        }

        var harvestAssetIds = assets
            .Where(asset => asset.RelatedEntityType == "HarvestVoucher" || asset.Notes == "harvest-photo")
            .Select(asset => asset.Id)
            .ToHashSet();
        var eligiblePhotos = dto.ImageUrls.Select((url, index) => (Url: url, Index: index))
            .Where(photo => !harvestPhotos.Contains(photo.Url) &&
                (!MediaReferenceGuard.TryParseContentId(photo.Url, out var assetId) ||
                    !harvestAssetIds.Contains(assetId)))
            .ToList();

        var ownImages = assets.Where(asset => asset.Category == "image" &&
            asset.RelatedEntityType == "crab" && !harvestAssetIds.Contains(asset.Id)).ToList();
        var tagged = ownImages.Where(asset => asset.Notes == MediaReferenceGuard.StockingPhotoNote).ToList();
        var stockingAssets = tagged.Count > 0
            ? tagged
            : ownImages.Where(asset => crab.InitialStockingAssignmentId.HasValue &&
                asset.Notes == "crab-image" && asset.CreatedAt <= crab.CreatedAt).ToList();
        var stockingUrls = stockingAssets.OrderBy(asset => asset.CreatedAt).ThenBy(asset => asset.Id)
            .Select(asset => MediaReferenceGuard.ContentUrl(asset.Id)).ToList();
        var intakePhotoUrls = eligiblePhotos.Select(photo => photo.Url).Where(stockingUrls.Contains)
            .Concat(stockingUrls).Distinct(StringComparer.Ordinal).ToList();

        // Older records without a stocking assignment only expose their legacy representative.
        if (intakePhotoUrls.Count == 0 && !crab.InitialStockingAssignmentId.HasValue &&
            eligiblePhotos.Count > 0)
            intakePhotoUrls.Add(eligiblePhotos[0].Url);
        var intakePhotoIndex = eligiblePhotos.Where(photo => intakePhotoUrls.Contains(photo.Url))
            .Select(photo => (int?)photo.Index).FirstOrDefault();

        var laterImageIds = ownImages
            .Where(asset => asset.CreatedAt > crab.CreatedAt &&
                asset.Notes != MediaReferenceGuard.StockingPhotoNote)
            .Select(asset => asset.Id).ToHashSet();
        var managementPhotoIndex = eligiblePhotos
            .Where(photo => !intakePhotoUrls.Contains(photo.Url) &&
                MediaReferenceGuard.TryParseContentId(photo.Url, out var assetId) &&
                laterImageIds.Contains(assetId))
            .Select(photo => (int?)photo.Index).FirstOrDefault();

        foreach (var link in assets.Select(a => a.ShareLink ?? a.WebContentLink ?? a.WebViewLink)
                     .Where(u => !string.IsNullOrWhiteSpace(u)))
        {
            if (!media.Contains(link!)) media.Add(link!);
        }

        var timeline = await BuildCrabTimelineAsync(crab, lot, analyses, ct);
        var alerts = BuildCrabProfileAlerts(crab, latestAi, timeline);

        var initialMeasurement = crab.InitialWeightHistoryId is Guid initialWeightId
            ? await _uow.CrabWeightHistories.GetByIdAsync(initialWeightId, ct)
            : null;

        return ApiResponse<CrabProfileDto>.Ok(new CrabProfileDto(
            dto,
            new CrabProfileLocationDto(
                dto.FarmingAreaId, dto.FarmingRowId, dto.BoxId,
                area?.Name ?? dto.AreaName, area?.Code ?? dto.AreaCode,
                row?.Name ?? dto.RowName, row?.Code ?? dto.RowCode,
                box?.Code ?? dto.BoxCode),
            new CrabProfileLotDto(
                lot?.Id ?? crab.CrabLotId,
                lot?.LotCode ?? dto.LotCode ?? "",
                lot?.Name ?? dto.LotName,
                lot?.ImportDate ?? dto.ImportDate),
            new CrabProfileAiDto(
                dto.AiPrediction ?? latestAi?.Prediction,
                dto.AiConfidence ?? latestAi?.Confidence,
                latestAi?.AnalyzedAt ?? dto.AiAnalyzedAt,
                recommendation,
                latestAi?.ActivityLevel,
                latestAi?.MediaUrl),
            media,
            timeline,
            alerts,
            intakePhotoIndex,
            intakePhotoIndex is int photoIndex ? dto.ImageUrls[photoIndex] : null,
            initialMeasurement?.CrabId == crab.Id ? initialMeasurement.RecordedByName : null,
            crab.InitialCrabType,
            crab.InitialRegistrationNotes,
            intakePhotoUrls,
            managementPhotoIndex));
    }

    public Task<ApiResponse<CrabDto>> CreateCrabAsync(CreateCrabRequest req, CancellationToken ct = default)
        => CreateCrabCoreAsync(req, Guid.NewGuid(), ct);

    public async Task<ApiResponse<CrabDto>> CreateCrabWithIdAsync(Guid id, CreateCrabRequest req, CancellationToken ct = default)
    {
        if (id == Guid.Empty) throw AppException.BadRequest("CrabId không hợp lệ.");
        if (await _uow.Crabs.AnyAsync(x => x.Id == id, ct)) throw AppException.Conflict("CrabId đã tồn tại.");
        return await CreateCrabCoreAsync(req, id, ct);
    }

    private async Task<ApiResponse<CrabDto>> CreateCrabCoreAsync(CreateCrabRequest req, Guid id, CancellationToken ct)
    {
        if (req.CrabLotId == Guid.Empty)
            throw AppException.BadRequest("CrabLotId is required — crab must belong to a lot.");
        var registrationLot =
        await EnsureLotCapacityAsync(
            req.CrabLotId,
            1,
            ct);

        Box box;

        if (req.AutoAssignEmptyBox)
        {
            // Need Row and/or Area to scope empty-box search; Area auto-fills from Row.
            Guid? rowId = req.FarmingRowId is Guid r && r != Guid.Empty ? r : null;
            Guid? areaId = req.FarmingAreaId is Guid a && a != Guid.Empty ? a : null;

            if (rowId.HasValue)
            {
                var scopedRow = await RequireRowAsync(rowId.Value, requireActive: true, ct);
                if (areaId.HasValue && areaId.Value != scopedRow.FarmingAreaId)
                    throw AppException.BadRequest("FarmingAreaId does not match FarmingRowId. Omit area to auto-fill.");
                areaId = scopedRow.FarmingAreaId;
            }

            if (!areaId.HasValue)
                throw AppException.BadRequest(
                    "With autoAssignEmptyBox=true provide farmingRowId and/or farmingAreaId.");

            _ = await RequireAreaAsync(areaId.Value, requireActive: true, ct);
            await EnsureAreaAsync(areaId.Value, manage: false, ct);

            var empty = await ListEmptyBoxesAsync(areaId.Value, rowId, ct);
            box = empty.FirstOrDefault(b => !IsBoxUnusable(b.Status))
                ?? throw AppException.Conflict(
                    rowId.HasValue
                        ? "Không còn hộp trống phù hợp trong dãy này."
                        : "Không còn hộp trống phù hợp trong khu vực này.");
        }
        else
        {
            // Prefer lowest id: BoxId → auto Row + Area
            if (req.BoxId is null || req.BoxId == Guid.Empty)
                throw AppException.BadRequest(
                    "Provide boxId, or set autoAssignEmptyBox=true to pick next empty box.");

            box = await RequireBoxAsync(req.BoxId.Value, ct);
            if (IsBoxUnusable(box.Status))
                throw AppException.BadRequest($"Hộp '{box.Code}' không thể sử dụng.");
            var row = await RequireRowAsync(box.FarmingRowId, requireActive: true, ct);
            _ = await RequireAreaAsync(row.FarmingAreaId, requireActive: true, ct);
            await EnsureAreaAsync(row.FarmingAreaId, manage: false, ct);

            if (req.FarmingRowId is Guid fr && fr != Guid.Empty && fr != row.Id)
                throw AppException.BadRequest("FarmingRowId does not match box. Omit farmingRowId to auto-fill.");
            if (req.FarmingAreaId is Guid fa && fa != Guid.Empty && fa != row.FarmingAreaId)
                throw AppException.BadRequest("FarmingAreaId does not match box. Omit farmingAreaId to auto-fill.");
        }

        _ = await CrabLotRegistrationGuard.EnsureLotAllowsBoxAsync(
            _uow, req.CrabLotId, box.Id, ct);

        await CrabRegistrationRules.EnsureAvailableAsync(_uow, box, ct);

        CrabRegistrationRules.ValidateMeasurements(req.WeightGram, req.CarapaceWidthMm, req.CarapaceLengthMm);

        var code = await AllocateCrabCodeAsync(ct);
        var condition = string.IsNullOrWhiteSpace(req.Condition)
            ? CrabConditions.FromMoltingAndStatus(req.MoltingStage, CrabStatus.Alive)
            : CrabConditions.Parse(req.Condition);
        var status = CrabConditions.ToLifecycle(condition);
        if (status is not (CrabStatus.Alive or CrabStatus.Molting))
            throw AppException.BadRequest("Chỉ đăng ký cua sống hoặc đang lột.");
        var initialWeight = req.InitialWeightGram ?? req.WeightGram;

        var crab = new Crab
        {
            Id = id,
            BoxId = box.Id,
            CrabLotId = req.CrabLotId,
            Code = code,
            QrCode = $"QR-{code}",
            Tag = string.IsNullOrWhiteSpace(req.Tag) ? code : req.Tag.Trim(),
            CrabType = string.IsNullOrWhiteSpace(req.CrabType) ? null : req.CrabType.Trim(),
            Gender = CrabConditions.ParseGender(req.Gender),
            WeightGram = req.WeightGram,
            InitialWeightGram = initialWeight,
            CarapaceWidthMm = req.CarapaceWidthMm,
            CarapaceLengthMm = req.CarapaceLengthMm,
            InitialCondition = string.IsNullOrWhiteSpace(req.InitialCondition)
                ? "Khỏe mạnh"
                : req.InitialCondition.Trim(),
            Notes = string.IsNullOrWhiteSpace(req.Notes) ? null : req.Notes.Trim(),
            MoltingStage = req.MoltingStage ?? "hard-shell",
            StockedAt = req.StockedAt ?? DateTime.UtcNow,
            Status = status,
            Condition = condition,
            ImageUrlsJson = JsonStringList.Serialize(req.ImageUrls)
        };
        await MediaReferenceGuard.BindCrabAsync(_uow, _areas, crab, JsonStringList.Parse(crab.ImageUrlsJson), ct);
        await _uow.Crabs.AddAsync(crab, ct);

        await CrabRegistrationRules.AddInitialHistoryAsync(_uow, _areas, crab,
            req.AutoAssignEmptyBox ? "AUTO_ASSIGN" : "MANUAL_ASSIGN", ct);

        await _uow.QrCodes.AddAsync(new QrCode
        {
            Code = crab.QrCode!,
            EntityType = "crab",
            CrabId = crab.Id,
            BoxId = box.Id,
            IsActive = true,
            Payload =
                $"{{\"type\":\"crab\",\"crabId\":\"{crab.Id}\",\"crabCode\":\"{code}\",\"crabsense\":\"CRABSENSE:CRAB:{code}\"}}"
        }, ct);

        await _uow.CrabBoxAllocations.AddAsync(new CrabBoxAllocation
        {
            CrabId = crab.Id,
            BoxId = box.Id,
            StartTime = DateTime.UtcNow,
            Notes = req.AutoAssignEmptyBox ? "Auto-assigned empty box" : "Initial placement"
        }, ct);

        box.IsOccupied = true;
        if (string.IsNullOrWhiteSpace(box.Status) || box.Status == "empty")
            box.Status = "active";

        _uow.Boxes.Update(box);

        // Coordinate this registration with concurrent inspection,
        // lot updates, and other registration operations.
        CrabLotRegistrationGuard.MarkRegistrationMutation(
            _uow,
            registrationLot);

        await _uow.SaveChangesAsync(ct);

        var ctx = await LoadBoxContextAsync(ct);

        return ApiResponse<CrabDto>.Ok(MapCrab(crab, ctx),
            req.AutoAssignEmptyBox ? $"Created (auto box {box.Code})." : $"Created in box {box.Code}.");
    }

    public async Task<ApiResponse<CreateCrabsBulkDto>> CreateCrabsBulkAsync(
        CreateCrabsBulkRequest req, CancellationToken ct = default)
    {
        var items = req.Items ?? Array.Empty<CreateCrabBulkItem>();
        if (items.Count == 0)
            throw AppException.BadRequest("Danh sách cua trống.");
        if (items.Count > 80)
            throw AppException.BadRequest("Mỗi lần tối đa 80 cá thể.");

        var registrationLot =
        await EnsureLotCapacityAsync(
            req.CrabLotId,
            items.Count,
            ct);

        Guid? areaId = req.FarmingAreaId is Guid a && a != Guid.Empty ? a : null;
        Guid? rowId = req.FarmingRowId is Guid r && r != Guid.Empty ? r : null;
        if (rowId.HasValue)
        {
            var scopedRow = await RequireRowAsync(rowId.Value, requireActive: true, ct);
            if (areaId.HasValue && areaId.Value != scopedRow.FarmingAreaId)
                throw AppException.BadRequest("FarmingAreaId does not match FarmingRowId.");
            areaId = scopedRow.FarmingAreaId;
        }
        if (areaId.HasValue)
        {
            _ = await RequireAreaAsync(areaId.Value, requireActive: true, ct);
            await EnsureAreaAsync(areaId.Value, manage: false, ct);
        }

        var reserved = new HashSet<Guid>();
        var assigned = new List<(CreateCrabBulkItem item, Box box)>(items.Count);
        foreach (var item in items)
        {
            if (item.WeightGram <= 0)
                throw AppException.BadRequest("Cân nặng phải > 0.");
            if (item.CarapaceWidthMm <= 0 || item.CarapaceLengthMm <= 0)
                throw AppException.BadRequest("Rộng mai và dài mai phải > 0.");

            Box box;
            if (!item.AutoAssign && item.TargetBoxId is Guid tid && tid != Guid.Empty)
            {
                box = await RequireBoxAsync(tid, ct);
                var boxRow = await RequireRowAsync(box.FarmingRowId, requireActive: true, ct);
                _ = await RequireAreaAsync(boxRow.FarmingAreaId, requireActive: true, ct);
                await EnsureAreaAsync(boxRow.FarmingAreaId, manage: false, ct);
                if (rowId.HasValue && box.FarmingRowId != rowId.Value)
                    throw AppException.BadRequest($"Hộp '{box.Code}' không thuộc dãy đã chọn.");
                if (areaId.HasValue && boxRow.FarmingAreaId != areaId.Value)
                    throw AppException.BadRequest($"Hộp '{box.Code}' không thuộc khu đã chọn.");
                if (IsBoxUnusable(box.Status))
                    throw AppException.BadRequest($"Hộp '{box.Code}' không thể sử dụng.");
                if (!reserved.Add(box.Id))
                    throw AppException.BadRequest($"Hộp '{box.Code}' bị chọn trùng.");
            }
            else
            {
                if (!areaId.HasValue)
                    throw AppException.BadRequest("Cần khu vực để tự gán hộp trống.");
                var empty = await ListEmptyBoxesAsync(areaId.Value, rowId, ct);
                box = empty.FirstOrDefault(b => !reserved.Contains(b.Id) && !IsBoxUnusable(b.Status))
                    ?? throw AppException.Conflict("Không còn hộp trống phù hợp.");
                reserved.Add(box.Id);
            }

            _ = await CrabLotRegistrationGuard.EnsureLotAllowsBoxAsync(
                _uow, req.CrabLotId, box.Id, ct);
            assigned.Add((item, box));
        }

        foreach (var (_, box) in assigned)
        {
            await CrabRegistrationRules.EnsureAvailableAsync(_uow, box, ct);
        }

        var created = new List<Crab>(assigned.Count);

        var allocatedCodes =
            await CrabCodeAllocator.AllocateLegacyBatchAsync(
                _uow,
                assigned.Count,
                ct);

        var codeIndex = 0;

        foreach (var (item, box) in assigned)
        {
            var single = new CreateCrabRequest(
                req.CrabLotId,
                BoxId: box.Id,
                FarmingRowId: req.FarmingRowId,
                FarmingAreaId: req.FarmingAreaId,
                WeightGram: item.WeightGram,
                ImageUrls: item.ImageUrls,
                StockedAt: req.StockedAt,
                CrabType: req.CrabType,
                Gender: item.Gender,
                InitialWeightGram: item.WeightGram,
                CarapaceWidthMm: item.CarapaceWidthMm,
                InitialCondition: req.InitialCondition,
                Notes: item.Note,
                Condition: req.Condition,
                CarapaceLengthMm: item.CarapaceLengthMm);
            var crab = await PersistNewCrabAsync(
                single,
                box,
                item.AutoAssign,
                ct,
                forcedCode: allocatedCodes[codeIndex]);

            codeIndex++;

            created.Add(crab);
        }

        // Increment the lot version once for the complete bulk batch.
        CrabLotRegistrationGuard.MarkRegistrationMutation(
            _uow,
            registrationLot);

        await _uow.SaveChangesAsync(ct);

        var ctx = await LoadBoxContextAsync(ct);
        return ApiResponse<CreateCrabsBulkDto>.Ok(
            new CreateCrabsBulkDto(created.Select(c => MapCrab(c, ctx)).ToList(), created.Count),
            $"Đã tạo {created.Count} cá thể cua.");
    }

    public async Task<ApiResponse<CrabDto>> UpdateCrabAsync(Guid id, UpdateCrabRequest req, CancellationToken ct = default)
    {
        var crab = await _uow.Crabs.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("Crab");
        await EnsureCrabAreaAsync(crab, ct);
        if (crab.Status is CrabStatus.Dead or CrabStatus.Harvested or CrabStatus.Sold or CrabStatus.Missing)
            throw AppException.Conflict(
                "Cua kết thúc vòng đời hoặc mất dấu không được sửa qua hồ sơ thông thường.");
        if (req.IsAlive == false)
            throw AppException.BadRequest(
                "Ghi nhận cua chết phải dùng POST /api/mortality để giữ lịch sử.");
        if (!string.IsNullOrWhiteSpace(req.Condition))
        {
            var requestedCondition = CrabConditions.Parse(req.Condition, crab.Condition);
            if (requestedCondition is CrabCondition.Dead
                or CrabCondition.Harvested
                or CrabCondition.Sold)
                throw AppException.BadRequest(
                    "Trạng thái chết/thu hoạch phải dùng quy trình nghiệp vụ riêng.");
        }
        if (req.WeightGram is <= 0 || req.CarapaceWidthMm is <= 0 || req.CarapaceLengthMm is <= 0)
            throw AppException.BadRequest("Số đo cua phải lớn hơn 0.");
        if (req.MoltedAt.HasValue && req.MoltedAt != crab.MoltedAt)
            throw AppException.BadRequest("Ghi nhận thời điểm lột thành công phải dùng POST /api/crabs/{id}/moltings; không sửa trực tiếp qua hồ sơ.");
        if (crab.Status == CrabStatus.Quarantined && (!string.IsNullOrWhiteSpace(req.Condition)
            || req.MoltingStage is not null || req.MoltedAt.HasValue))
            throw AppException.Conflict("Không thay đổi tình trạng hoặc giai đoạn lột của cua đang cách ly qua hồ sơ thường.");
        var oldCondition = crab.Condition;
        var oldStatus = crab.Status;
        var oldWeight = crab.WeightGram;
        var oldWidth = crab.CarapaceWidthMm;
        var oldLength = crab.CarapaceLengthMm;
        var actor = await _areas.CurrentUserAsync(ct);
        var recordedAt = DateTime.UtcNow;
        var oldType = crab.CrabType;
        var oldGender = crab.Gender;
        var oldNotes = crab.Notes;
        var oldStage = crab.MoltingStage;

        if (req.WeightGram is decimal w) crab.WeightGram = w;
        if (req.MoltingStage is not null) crab.MoltingStage = req.MoltingStage;
        if (req.Notes is not null) crab.Notes = req.Notes.Trim();
        if (req.CrabType is not null) crab.CrabType = req.CrabType.Trim();
        if (req.Gender is not null) crab.Gender = CrabConditions.ParseGender(req.Gender);
        if (req.CarapaceWidthMm is not null) crab.CarapaceWidthMm = req.CarapaceWidthMm;
        if (req.CarapaceLengthMm is not null) crab.CarapaceLengthMm = req.CarapaceLengthMm;
        if (req.ImageUrls is not null)
        {
            await MediaReferenceGuard.BindCrabAsync(_uow, _areas, crab, req.ImageUrls, ct);
            crab.ImageUrlsJson = JsonStringList.Serialize(req.ImageUrls);
        }

        if (!string.IsNullOrWhiteSpace(req.Condition))
            crab.Condition = CrabConditions.Parse(req.Condition, crab.Condition);
        else if (req.MoltingStage is not null)
            crab.Condition = CrabConditions.FromMoltingAndStatus(req.MoltingStage, crab.Status);

        if (req.IsAlive == false
            && crab.Condition is not CrabCondition.Harvested
            && crab.Condition is not CrabCondition.Sold)
            crab.Condition = CrabCondition.Dead;
        if (req.IsAlive == true && crab.Condition == CrabCondition.Dead)
            crab.Condition = CrabConditions.FromMoltingAndStatus(crab.MoltingStage, CrabStatus.Alive);

        crab.Status = oldStatus == CrabStatus.Quarantined ? oldStatus : CrabConditions.ApplyCondition(oldStatus, crab.Condition);
        _uow.Crabs.Update(crab);

        var profileChanged = oldCondition != crab.Condition
            || oldStatus != crab.Status
            || !string.Equals(oldType, crab.CrabType, StringComparison.Ordinal)
            || oldGender != crab.Gender
            || !string.Equals(oldNotes, crab.Notes, StringComparison.Ordinal)
            || !string.Equals(oldStage, crab.MoltingStage, StringComparison.Ordinal)
            || oldWidth != crab.CarapaceWidthMm
            || oldLength != crab.CarapaceLengthMm;
        if (profileChanged)
        {
            await _uow.CrabStatusHistories.AddAsync(new CrabStatusHistory
            {
                CrabId = crab.Id,
                OldCondition = oldCondition,
                NewCondition = crab.Condition,
                OldStatus = oldStatus,
                NewStatus = crab.Status,
                ChangedAt = recordedAt,
                ChangedByUserId = actor?.Id,
                Source = "manual",
                Reason = "CRAB_PROFILE_UPDATED"
                    + $"|health={ConditionVi(oldCondition, oldStatus)}→{ConditionVi(crab.Condition, crab.Status)}"
                    + $"|stage={oldStage}→{crab.MoltingStage}"
                    + $"|type={oldType}→{crab.CrabType}"
                    + $"|gender={oldGender}→{crab.Gender}"
                    + $"|widthMm={oldWidth}→{crab.CarapaceWidthMm}"
                    + $"|lengthMm={oldLength}→{crab.CarapaceLengthMm}"
            }, ct);
        }

        if (crab.WeightGram is decimal nextWeight &&
            (oldWeight != nextWeight || oldWidth != crab.CarapaceWidthMm || oldLength != crab.CarapaceLengthMm))
        {
            await _uow.CrabWeightHistories.AddAsync(new CrabWeightHistory
            {
                CrabId = crab.Id,
                WeightGram = nextWeight,
                CarapaceWidthMm = crab.CarapaceWidthMm,
                CarapaceLengthMm = crab.CarapaceLengthMm,
                MeasuredAt = recordedAt,
                RecordedByName = actor is null ? null : string.IsNullOrWhiteSpace(actor.FullName) ? actor.Username : actor.FullName,
                Notes = oldWeight == nextWeight ? "Cập nhật kích thước mai; giữ số cân hiện tại" : null,
                Source = "manual"
            }, ct);
        }

        if (crab.Condition == CrabCondition.Harvested && oldCondition != CrabCondition.Harvested)
        {
            await _uow.CrabHarvestHistories.AddAsync(new CrabHarvestHistory
            {
                CrabId = crab.Id,
                HarvestedAt = DateTime.UtcNow,
                WeightGram = crab.WeightGram,
                Notes = "Cập nhật trạng thái thu hoạch"
            }, ct);
        }

        // If crab dies / harvest → free box if no other live crabs
        if (!IsCrabAlive(crab))
        {
            await ReleaseCrabFromBoxAsync(crab, "Crab no longer alive", ct);
        }

        await _uow.SaveChangesAsync(ct);

        // Load the full molt history for the returned snapshot only after
        // validation and saving. Repository GetByIdAsync also supports test mocks
        // that do not implement EF Core's async IQueryable provider.
        crab.MoltingRecords = (await _uow.MoltingRecords.FindAsync(
            m => m.CrabId == crab.Id, ct)).ToList();

        var ctx = await LoadBoxContextAsync(ct);
        return ApiResponse<CrabDto>.Ok(MapCrab(crab, ctx));
    }

    public async Task<ApiResponse> RecordMissingCrabAsync(Guid id, RecordMissingCrabRequest request, CancellationToken ct = default)
    {
        var reason = request.Reason?.Trim();
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 1000 || request.BoxId == Guid.Empty)
            throw AppException.BadRequest("Cần hộp hiện tại và lý do thất lạc (tối đa 1000 ký tự).");

        var crab = await _uow.GetCrabWithDetailsAsync(id, ct) ?? throw AppException.NotFound("Crab");
        await EnsureCrabAreaAsync(crab, ct);
        var actor = await _areas.CurrentUserAsync(ct);
        if (actor is not null && actor.Role != UserRole.FarmStaff)
            throw AppException.Forbidden("Chỉ Farm Staff ghi nhận cua thất lạc.");
        if (!IsCrabAlive(crab))
            throw AppException.Conflict("Cua đã kết thúc vòng đời hoặc đã thất lạc.");
        if (CurrentBoxId(crab) != request.BoxId)
            throw AppException.Conflict("Vị trí cua đã thay đổi. Tải lại hộp trước khi xác nhận.");

        // Validate the actual box and require exactly one matching active allocation.
        await _areas.EnsureBoxAsync(request.BoxId, manage: false, ct);
        var open = (await _uow.CrabBoxAllocations.FindAsync(a => a.CrabId == id && a.EndTime == null, ct)).ToList();
        if (open.Count != 1 || open[0].BoxId != request.BoxId)
            throw AppException.Conflict("Phân bổ cua không nhất quán. Cần quản lý kiểm tra.");
        if (await _uow.CrabBoxAllocations.AnyAsync(a => a.BoxId == request.BoxId && a.CrabId != id && a.EndTime == null, ct))
            throw AppException.Conflict("Hộp có phân bổ khác đang mở. Cần quản lý kiểm tra.");
        if (await HarvestLifecycleGuard.HasPendingAssignmentEvidenceAsync(_uow, id, ct))
            throw AppException.Conflict("Cua có bằng chứng thu hoạch/lột đang chờ xác nhận. Cần đối soát trước.");
        var voucherIds = (await _uow.HarvestLines.FindAsync(line => line.CrabId == id, ct))
            .Select(line => line.HarvestVoucherId).Distinct().ToHashSet();
        if (voucherIds.Count > 0 && await _uow.HarvestVouchers.AnyAsync(v => voucherIds.Contains(v.Id)
            && v.Status != HarvestStatus.Rejected && v.Status != HarvestStatus.Cancelled, ct))
            throw AppException.Conflict("Cua đang có phiếu thu hoạch. Cần xử lý phiếu trước.");

        var oldStatus = crab.Status;
        var oldCondition = crab.Condition;
        crab.Status = CrabStatus.Missing;
        crab.Condition = CrabCondition.Problem;
        crab.UpdatedAt = DateTime.UtcNow;
        await _uow.CrabStatusHistories.AddAsync(new CrabStatusHistory
        {
            CrabId = id, OldStatus = oldStatus, NewStatus = CrabStatus.Missing,
            OldCondition = oldCondition, NewCondition = CrabCondition.Problem,
            ChangedAt = DateTime.UtcNow, ChangedByUserId = actor?.Id,
            Source = "manual", Reason = reason
        }, ct);
        await ReleaseCrabFromBoxAsync(crab, "Crab missing", ct);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse.Ok("Đã ghi nhận cua thất lạc; giữ hồ sơ và lịch sử phân hộp.");
    }

    public async Task<ApiResponse> RecoverMissingCrabAsync(Guid id, RecoverMissingCrabRequest request, CancellationToken ct = default)
    {
        var reason = request.Reason?.Trim();
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 1000 || request.BoxId == Guid.Empty)
            throw AppException.BadRequest("Cần hộp trống và lý do tìm thấy cua (tối đa 1000 ký tự).");

        var actor = await _areas.CurrentUserAsync(ct);
        if (actor is not null && actor.Role != UserRole.FarmManager)
            throw AppException.Forbidden("Chỉ Farm Manager xác nhận khôi phục cua thất lạc.");
        var crab = await _uow.GetCrabWithDetailsAsync(id, ct) ?? throw AppException.NotFound("Crab");
        await EnsureCrabAreaAsync(crab, ct);
        if (crab.Status != CrabStatus.Missing || crab.BoxId is not null)
            throw AppException.Conflict("Chỉ khôi phục cua thất lạc chưa có hộp hiện tại.");

        var allocations = (await _uow.CrabBoxAllocations.FindAsync(a => a.CrabId == id, ct)).ToList();
        if (allocations.Any(a => a.EndTime == null))
            throw AppException.Conflict("Cua vẫn có phân bổ đang mở. Cần kiểm tra dữ liệu.");
        var last = allocations.OrderByDescending(a => a.StartTime).FirstOrDefault()
            ?? throw AppException.Conflict("Không xác định được khu cuối của cua.");
        var previous = await RequireBoxAsync(last.BoxId, ct);
        var oldArea = await AreaIdOfBoxAsync(previous, ct);

        var box = await RequireBoxAsync(request.BoxId, ct);
        var row = await RequireRowAsync(box.FarmingRowId, requireActive: true, ct);
        await EnsureAreaAsync(row.FarmingAreaId, manage: false, ct);
        if (row.FarmingAreaId != oldArea)
            throw AppException.Conflict("Chỉ khôi phục vào hộp cùng khu cuối của cua.");
        var area = await _uow.FarmingAreas.GetByIdAsync(row.FarmingAreaId, ct)
            ?? throw AppException.NotFound("FarmingArea");
        if (!area.IsActive || box.IsOccupied || !string.Equals(box.Status, BoxStatuses.Empty, StringComparison.OrdinalIgnoreCase)
            || await HasLiveCrabAsync(box.Id, ct))
            throw AppException.Conflict("Hộp đích không trống hoặc khu không hoạt động.");

        var lot = await _uow.CrabLots.GetByIdAsync(crab.CrabLotId, ct)
            ?? throw AppException.NotFound("CrabLot");
        if (!CrabLotRegistrationGuard.IsOpen(lot))
            throw AppException.Conflict("Lô đã đóng hoặc hủy; không thay đổi ảnh chụp kết thúc lô.");
        await CrabLotRegistrationGuard.EnsureLotAllowsAreaAsync(_uow, lot.Id, row.FarmingAreaId, ct);

        // Missing cannot be recovered over an inconsistent terminal or reserved harvest record.
        if (await _uow.CrabHarvestHistories.AnyAsync(h => h.CrabId == id, ct)
            || await _uow.CrabMortalityRecords.AnyAsync(h => h.CrabId == id, ct)
            || await _uow.HarvestAssignmentLines.AnyAsync(line => line.CrabId == id
                && (line.Status == HarvestAssignmentLineStatus.Assigned
                    || line.Status == HarvestAssignmentLineStatus.Eligible
                    || line.Status == HarvestAssignmentLineStatus.InProgress), ct))
            throw AppException.Conflict("Cua có lịch sử kết thúc hoặc nhiệm vụ thu hoạch xung đột.");
        var voucherIds = (await _uow.HarvestLines.FindAsync(line => line.CrabId == id, ct))
            .Select(line => line.HarvestVoucherId).Distinct().ToHashSet();
        if (voucherIds.Count > 0 && await _uow.HarvestVouchers.AnyAsync(v => voucherIds.Contains(v.Id)
            && v.Status != HarvestStatus.Rejected && v.Status != HarvestStatus.Cancelled, ct))
            throw AppException.Conflict("Cua đang có phiếu thu hoạch.");

        var now = DateTime.UtcNow;
        var oldCondition = crab.Condition;
        crab.Status = CrabStatus.Alive;
        // Do not infer healthy/softshell from pre-loss measurements; Staff must inspect again.
        crab.Condition = CrabCondition.Problem;
        crab.MoltingStage = "unknown";
        crab.AiPrediction = null;
        crab.AiConfidence = null;
        crab.BoxId = box.Id;
        crab.UpdatedAt = now;
        _uow.Crabs.Update(crab);
        await _uow.CrabBoxAllocations.AddAsync(new CrabBoxAllocation
        {
            CrabId = id, BoxId = box.Id, StartTime = now,
            Notes = "CRAB_RECOVERED | " + reason
        }, ct);
        await _uow.CrabStatusHistories.AddAsync(new CrabStatusHistory
        {
            CrabId = id, OldStatus = CrabStatus.Missing, NewStatus = CrabStatus.Alive,
            OldCondition = oldCondition, NewCondition = CrabCondition.Problem,
            ChangedAt = now, ChangedByUserId = actor?.Id, Source = "manual",
            Reason = reason
        }, ct);
        var oldBoxStatus = box.Status;
        var oldOccupied = box.IsOccupied;
        box.IsOccupied = true;
        box.Status = BoxStatuses.Active;
        _uow.Boxes.Update(box);
        await RecordBoxStateChangeAsync(box, oldBoxStatus, oldOccupied, "Crab recovered", ct);
        // Participate in lot concurrency without changing its original quantity or registration count.
        lot.ConcurrencyVersion++;
        _uow.CrabLots.Update(lot);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse.Ok("Đã khôi phục cua vào hộp; cần kiểm tra sức khỏe lại.");
    }

    public async Task<ApiResponse> DeleteCrabAsync(Guid id, CancellationToken ct = default)
    {
        var crab = await _uow.Crabs.GetByIdAsync(id, ct) ?? throw AppException.NotFound("Crab");
        await EnsureCrabAreaAsync(crab, ct);
        var alreadyInactive = !IsCrabAlive(crab);

        if (!alreadyInactive)
            throw AppException.Conflict(
                "Không thể xóa cua đang sống. Dùng nghiệp vụ tử vong, thu hoạch hoặc thất lạc phù hợp.");

        var boxId = CurrentBoxId(crab);
        await ReleaseCrabFromBoxAsync(crab, "Crab soft-deleted", ct);

        await _uow.SaveChangesAsync(ct);
        var box = boxId == Guid.Empty ? null : await _uow.Boxes.GetByIdAsync(boxId, ct);
        return ApiResponse.Ok(
            $"Crab terminal record retained; box '{box?.Code}' freed if empty.");
    }

    public async Task<ApiResponse<IReadOnlyList<CrabStatusHistoryDto>>> GetCrabStatusHistoryAsync(
        Guid crabId, CancellationToken ct = default)
    {
        var crab = await _uow.Crabs.GetByIdAsync(crabId, ct)
            ?? throw AppException.NotFound("Crab");
        await EnsureCrabAreaAsync(crab, ct);
        var rows = (await _uow.CrabStatusHistories.FindAsync(h => h.CrabId == crabId, ct))
            .OrderByDescending(h => h.ChangedAt)
            .Select(h => new CrabStatusHistoryDto(
                h.Id, h.CrabId,
                h.OldCondition?.ToString(), h.NewCondition.ToString(),
                h.OldStatus?.ToString(), h.NewStatus.ToString(),
                h.ChangedAt, h.Source, h.Reason))
            .ToList();
        return ApiResponse<IReadOnlyList<CrabStatusHistoryDto>>.Ok(rows);
    }

    public async Task<ApiResponse<IReadOnlyList<CrabWeightHistoryDto>>> GetCrabWeightHistoryAsync(
        Guid crabId, CancellationToken ct = default)
    {
        var crab = await _uow.Crabs.GetByIdAsync(crabId, ct)
            ?? throw AppException.NotFound("Crab");
        await EnsureCrabAreaAsync(crab, ct);
        var rows = (await _uow.CrabWeightHistories.FindAsync(h => h.CrabId == crabId, ct))
            .OrderByDescending(h => h.MeasuredAt)
            .Select(MapWeight)
            .ToList();
        return ApiResponse<IReadOnlyList<CrabWeightHistoryDto>>.Ok(rows);
    }

    public async Task<ApiResponse<CrabWeightHistoryDto>> RecordCrabWeightAsync(
        Guid crabId, RecordCrabWeightRequest req, CancellationToken ct = default)
    {
        var crab = await _uow.Crabs.GetByIdAsync(crabId, ct) ?? throw AppException.NotFound("Crab");
        await EnsureCrabAreaAsync(crab, ct);
        if (crab.Status is CrabStatus.Dead or CrabStatus.Harvested or CrabStatus.Sold or CrabStatus.Missing)
            throw AppException.Conflict("Không ghi thêm số đo cho cua đã kết thúc hoặc mất dấu.");
        if (req.WeightGram <= 0)
            throw AppException.BadRequest("WeightGram must be greater than 0.");
        if (req.CarapaceWidthMm is <= 0)
            throw AppException.BadRequest("CarapaceWidthMm must be greater than 0.");
        if (req.CarapaceLengthMm is <= 0)
            throw AppException.BadRequest("CarapaceLengthMm must be greater than 0.");

        var at = NormalizeDate(req.MeasuredAt) ?? DateTime.UtcNow;
        if (at > DateTime.UtcNow.AddMinutes(5))
            throw AppException.BadRequest("Thời điểm đo không được ở tương lai.");
        if (at < crab.StockedAt)
            throw AppException.BadRequest("Thời điểm đo không được trước khi thả cua.");
        await MediaReferenceGuard.BindCrabAsync(_uow, _areas, crab, req.PhotoUrls ?? Array.Empty<string>(), ct);
        var actor = await _areas.CurrentUserAsync(ct);
        var previous = (await _uow.CrabWeightHistories.FindAsync(x => x.CrabId == crab.Id, ct))
            .OrderByDescending(x => x.MeasuredAt).FirstOrDefault();
        var source = "manual";
        var row = new CrabWeightHistory
        {
            CrabId = crab.Id,
            WeightGram = req.WeightGram,
            CarapaceWidthMm = req.CarapaceWidthMm,
            CarapaceLengthMm = req.CarapaceLengthMm,
            MeasuredAt = at,
            Source = source,
            Notes = req.Notes,
            RecordedByName = actor is null ? null : (string.IsNullOrWhiteSpace(actor.FullName) ? actor.Username : actor.FullName),
            PhotoUrlsJson = JsonStringList.Serialize(req.PhotoUrls)
        };
        await _uow.CrabWeightHistories.AddAsync(row, ct);

        // Historical measurements are retained without overwriting a newer snapshot.
        if (previous is null || at >= previous.MeasuredAt)
        {
            crab.WeightGram = req.WeightGram;
            if (req.CarapaceWidthMm.HasValue) crab.CarapaceWidthMm = req.CarapaceWidthMm;
            if (req.CarapaceLengthMm.HasValue) crab.CarapaceLengthMm = req.CarapaceLengthMm;
            _uow.Crabs.Update(crab);
        }
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<CrabWeightHistoryDto>.Ok(MapWeight(row), "Growth recorded.");
    }

    public async Task<ApiResponse<CrabWeightHistoryDto>> UpdateCrabWeightAsync(
        Guid crabId, Guid weightId, UpdateCrabWeightRequest req, CancellationToken ct = default)
    {
        var row = await _uow.CrabWeightHistories.GetByIdAsync(weightId, ct)
            ?? throw AppException.NotFound("CrabWeightHistory");
        if (row.CrabId != crabId) throw AppException.NotFound("CrabWeightHistory");
        var crab = await _uow.Crabs.GetByIdAsync(crabId, ct)
            ?? throw AppException.NotFound("Crab");
        await EnsureCrabAreaAsync(crab, ct);

// Canonical initial registration measurements are
// maintained exclusively by the dedicated stocking
// registration correction workflow.
if (crab.InitialRegistrationDataVersion is 1 or 2 &&
    crab.InitialWeightHistoryId == row.Id)
{
    throw AppException.Conflict(
        "The canonical initial measurement cannot be " +
        "modified through generic weight history correction. " +
        "Use the stocking registration correction workflow.");
}

        if (req.Notes is not null) row.Notes = req.Notes;
        _uow.CrabWeightHistories.Update(row);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<CrabWeightHistoryDto>.Ok(MapWeight(row), "Note updated.");
    }

    public async Task<ApiResponse<CrabGrowthMoltDto>> GetCrabGrowthMoltAsync(
        Guid crabId, DateTime? from = null, DateTime? to = null, CancellationToken ct = default)
    {
        var crab = await _uow.Crabs.GetByIdAsync(crabId, ct) ?? throw AppException.NotFound("Crab");
        await EnsureCrabAreaAsync(crab, ct);
        //tải toàn bộ record trước, tính tổng số lần trên toàn lịch sử
        var allMolts = (await _uow.MoltingRecords.FindAsync(
            m => m.CrabId == crabId, ct)).ToList();

        var moltCount = allMolts.Count(m =>
            !m.IsVoided
            && string.Equals(
                m.Result,
                "success",
                StringComparison.OrdinalIgnoreCase));

        var weights = (await _uow.CrabWeightHistories.FindAsync(h => h.CrabId == crabId, ct))
            .Where(h => (!from.HasValue || h.MeasuredAt >= from.Value) && (!to.HasValue || h.MeasuredAt <= to.Value))
            .OrderBy(h => h.MeasuredAt)
            .Select(MapWeight)
            .ToList();
        var molts = allMolts
            .Where(m => (!from.HasValue || m.MoltTime >= from.Value) && (!to.HasValue || m.MoltTime <= to.Value))
            .OrderBy(m => m.MoltTime)
            .Select(FarmHistoryService.MapMolt)
            .ToList();
        return ApiResponse<CrabGrowthMoltDto>.Ok(new CrabGrowthMoltDto(
            weights, molts, crab.WeightGram, crab.CarapaceWidthMm, crab.CarapaceLengthMm, moltCount));
    }

    public async Task<ApiResponse<CrabLifecycleEventsDto>> GetCrabLifecycleEventsAsync(
        Guid crabId,
        DateTime? from = null,
        DateTime? to = null,
        string? eventType = null,
        string? search = null,
        string? sort = null,
        int skip = 0,
        int take = 20,
        CancellationToken ct = default)
    {
        var crab = await _uow.Crabs.GetByIdAsync(crabId, ct) ?? throw AppException.NotFound("Crab");
        await EnsureCrabAreaAsync(crab, ct);
        var ctx = await LoadBoxContextAsync(ct);
        var lot = crab.CrabLotId != Guid.Empty
            ? await _uow.CrabLots.GetByIdAsync(crab.CrabLotId, ct)
            : null;

        var users = (await _uow.Users.GetAllAsync(ct)).ToDictionary(u => u.Id);
        var allocsAll = (await _uow.CrabBoxAllocations.FindAsync(a => a.CrabId == crabId, ct))
            .OrderBy(a => a.StartTime)
            .ToList();
        string ActorName(Guid? id)
        {
            if (id is Guid uid && users.TryGetValue(uid, out var u))
                return string.IsNullOrWhiteSpace(u.FullName) ? u.Username : u.FullName;
            return "";
        }

        var events = new List<CrabLifecycleEventDto>();
        var crabCode = crab.Code ?? "";
        var crabKey = crab.Id.ToString();
        var currentBoxId = ResolveCurrentBoxId(crab);
        var currentBox = ctx.Boxes.FirstOrDefault(b => b.Id == currentBoxId);

        CrabLifecycleLocationDto? Loc(Guid? boxId)
        {
            var id = boxId is Guid g && g != Guid.Empty ? g : currentBoxId;
            if (id == Guid.Empty) return null;
            var box = ctx.Boxes.FirstOrDefault(b => b.Id == id);
            if (box is null) return null;
            ctx.Rows.TryGetValue(box.FarmingRowId, out var row);
            FarmingArea? area = null;
            if (row is not null) ctx.Areas.TryGetValue(row.FarmingAreaId, out area);
            return new CrabLifecycleLocationDto(
                area?.Id, area?.Code, row?.Id, row?.Code ?? row?.Name, box.Id, box.Code);
        }

        CrabLifecycleLocationDto? LocAt(DateTime at)
        {
            var hit = allocsAll
                .Where(a => a.StartTime <= at && (a.EndTime == null || a.EndTime > at))
                .OrderByDescending(a => a.StartTime)
                .FirstOrDefault();
            return Loc(hit?.BoxId ?? currentBoxId);
        }

        static CrabLifecycleActorDto Actor(string type, Guid? id, string name) =>
            new(type, id, string.IsNullOrWhiteSpace(name) ? type : name);

        static string MapSource(string? raw, bool hasCamera = false)
        {
            var s = (raw ?? "").Trim().ToLowerInvariant();
            if (s is "ai" or "auto" or "ai_camera") return "AI_CAMERA";
            if (s is "controller") return "CONTROLLER";
            if (s is "import") return "IMPORT";
            if (s is "system" or "assignment") return "SYSTEM";
            if (hasCamera && (s is "manual" or "manual_ai" or "")) return "MANUAL_AI";
            if (s is "transfer") return "MANUAL";
            return string.IsNullOrEmpty(s) ? "SYSTEM" : "MANUAL";
        }

        static Dictionary<string, CrabLifecycleChangeDto>? Changes(params (string Key, object? Before, object? After)[] items)
        {
            var map = items
                .Where(i => i.Before != null || i.After != null)
                .ToDictionary(i => i.Key, i => new CrabLifecycleChangeDto(i.Before, i.After));
            return map.Count == 0 ? null : map;
        }

        static Dictionary<string, object?> Meta(params (string Key, object? Value)[] items) =>
            items.Where(i => i.Value != null).ToDictionary(i => i.Key, i => i.Value);

        var importAt = lot?.ImportDate ?? crab.StockedAt;
        events.Add(new CrabLifecycleEventDto(
            $"SYS-{crab.Id:N}",
            crab.Id, crabCode, "SYSTEM", importAt,
            "Nhập hệ thống",
            string.IsNullOrWhiteSpace(lot?.LotCode) ? "Cua được đưa vào hệ thống" : $"Lô {lot!.LotCode}",
            Loc(currentBoxId),
            Actor("SYSTEM", null, "System"),
            "SYSTEM",
            null,
            null,
            Meta(("lotCode", lot?.LotCode)),
            Array.Empty<string>(),
            crab.Notes,
            null));

        var operations = (await _uow.FarmOperations.FindAsync(
                o => o.CrabIdsJson.Contains(crabKey), ct)).ToList();
        foreach (var op in operations)
        {
            var type = (op.Type ?? "").Trim().ToLowerInvariant();
            var photos = JsonStringList.Parse(op.PhotoUrlsJson);
            var loc = Loc(ParseFirstGuid(op.BoxIdsJson)) ?? LocAt(op.Timestamp);
            var actor = Actor(
                "USER",
                op.OperatorId == Guid.Empty ? null : op.OperatorId,
                string.IsNullOrWhiteSpace(op.OperatorName) ? "Người dùng" : op.OperatorName);
            var source = MapSource(op.Source, !string.IsNullOrWhiteSpace(op.CameraId));

            if (type == "feeding" || op.Quantity is not null || !string.IsNullOrWhiteSpace(op.Appetite))
            {
                var served = op.Quantity;
                var eaten = op.EatenQuantity;
                int? pct = served is > 0 && eaten is not null
                    ? (int)Math.Round((double)(eaten.Value / served.Value * 100m), MidpointRounding.AwayFromZero)
                    : null;
                var summaryParts = new List<string>();
                if (served is not null) summaryParts.Add($"Khẩu phần {FmtNum(served)} g");
                if (eaten is not null) summaryParts.Add($"Đã ăn {FmtNum(eaten)} g");
                if (pct is not null) summaryParts.Add($"{pct}%");
                var actSummary = ActivityChangeSummary(op.ActivityBefore, op.ActivityAfter);
                if (actSummary != null) summaryParts.Add(actSummary);
                events.Add(new CrabLifecycleEventDto(
                    $"FEED-{op.Id:N}",
                    crab.Id, crabCode, "FEEDING", op.Timestamp,
                    "Cho ăn",
                    summaryParts.Count == 0 ? "Phiếu cho ăn" : string.Join(" • ", summaryParts),
                    loc, actor, source, op.CameraId,
                    Changes(("activityScore", op.ActivityBefore, op.ActivityAfter)),
                    Meta(
                        ("servedGram", served),
                        ("eatenGram", eaten),
                        ("feedingPercent", pct),
                        ("foodType", op.FoodType),
                        ("appetite", op.Appetite),
                        ("appetiteLabel", AppetiteVi(op.Appetite)),
                        ("activityBefore", op.ActivityBefore),
                        ("activityAfter", op.ActivityAfter),
                        ("activityBeforeLabel", ActivityLabel(op.ActivityBefore)),
                        ("activityAfterLabel", ActivityLabel(op.ActivityAfter)),
                        ("feedingDurationMinutes", op.FeedingDurationMinutes),
                        ("feedingGrade", FeedingGrade(pct))),
                    photos, op.Notes, null));
            }
            else if (type == "note")
            {
                events.Add(new CrabLifecycleEventDto(
                    $"NOTE-{op.Id:N}",
                    crab.Id, crabCode, "NOTE_UPDATED", op.Timestamp,
                    "Ghi chú",
                    Truncate(op.Notes, 80) ?? "Cập nhật ghi chú",
                    loc, actor, source, op.CameraId, null,
                    Meta(("note", op.Notes)),
                    photos, op.Notes, null));
            }
        }

        var weights = (await _uow.CrabWeightHistories.FindAsync(h => h.CrabId == crabId, ct))
            .OrderBy(h => h.MeasuredAt)
            .ToList();
        CrabWeightHistory? prevW = null;
        foreach (var w in weights)
        {
            var dw = prevW is null ? (decimal?)null : w.WeightGram - prevW.WeightGram;
            var line = prevW is null
                ? $"Cân nặng {FmtNum(w.WeightGram)} g"
                : $"Cân nặng {FmtNum(prevW.WeightGram)} g → {FmtNum(w.WeightGram)} g";
            if (dw is not null) line += $" • {FmtSigned(dw)} g";
            var sizeAfter = SizePair(w.CarapaceWidthMm, w.CarapaceLengthMm);
            var sizeBefore = prevW is null ? null : SizePair(prevW.CarapaceWidthMm, prevW.CarapaceLengthMm);
            if (sizeAfter != null)
                line += sizeBefore == null ? $" • {sizeAfter}" : $" • {sizeBefore} → {sizeAfter}";
            events.Add(new CrabLifecycleEventDto(
                $"GRW-{w.Id:N}",
                crab.Id, crabCode, "GROWTH_UPDATE", w.MeasuredAt,
                prevW is null ? "Cân/đo ban đầu" : "Cập nhật sinh trưởng",
                line,
                LocAt(w.MeasuredAt),
                Actor(
                    string.IsNullOrWhiteSpace(w.RecordedByName) ? "SYSTEM" : "USER",
                    null,
                    string.IsNullOrWhiteSpace(w.RecordedByName) ? "System" : w.RecordedByName),
                MapSource(w.Source),
                null,
                Changes(
                    ("weightGram", prevW?.WeightGram, w.WeightGram),
                    ("carapaceWidthMm", prevW?.CarapaceWidthMm, w.CarapaceWidthMm),
                    ("carapaceLengthMm", prevW?.CarapaceLengthMm, w.CarapaceLengthMm)),
                Meta(
                    ("weightBefore", prevW?.WeightGram),
                    ("weightAfter", w.WeightGram),
                    ("deltaGram", dw),
                    ("widthBefore", prevW?.CarapaceWidthMm),
                    ("widthAfter", w.CarapaceWidthMm),
                    ("lengthBefore", prevW?.CarapaceLengthMm),
                    ("lengthAfter", w.CarapaceLengthMm)),
                JsonStringList.Parse(w.PhotoUrlsJson),
                w.Notes,
                null));
            prevW = w;
        }

        var molts = (await _uow.MoltingRecords.FindAsync(m => m.CrabId == crabId, ct))
            .OrderBy(m => m.MoltTime)
            .ToList();
        var confirmedMolts = molts.Count == 0 ? Array.Empty<Alert>() :
            await _uow.Alerts.FindAsync(a => a.ReviewCrabId == crabId
                && a.IncidentType == "crab_molting" && a.Status == AlertStatus.Resolved
                && a.ResolutionReason == "Molt confirmed" && a.ResolvedAt != null, ct);
        var aiConfirmations = confirmedMolts.ToLookup(a => a.CreatedAt);
        var confirmedTimes = confirmedMolts.Select(a => a.CreatedAt).Distinct().ToArray();
        var moltEvidence = confirmedTimes.Length == 0 ? Array.Empty<AiDetection>() :
            await _uow.AiDetections.FindAsync(d => d.CrabId == crabId &&
                d.Status == "completed" && d.DetectionType == "molt" &&
                confirmedTimes.Contains(d.DetectedAt), ct);
        var assignmentMoltTimes = molts.Where(m => m.Source is "harvest-assignment" or "mortality-observation")
            .Select(m => m.MoltTime).Distinct().ToArray();
        var moltChecks = assignmentMoltTimes.Length == 0 ? Array.Empty<HarvestAssignmentLine>() :
            await _uow.HarvestAssignmentLines.FindAsync(line => line.CrabId == crabId
                && line.PendingMoltConfirmed && line.CheckedByUserId != null
                && line.CheckedAt.HasValue && assignmentMoltTimes.Contains(line.CheckedAt.Value), ct);
        var moltChecksByTime = moltChecks.ToLookup(line => line.CheckedAt);
        var moltNo = 0;
        foreach (var m in molts)
        {
            moltNo++;
            var resultLabel = MoltResultVi(m.Result);
            var successful = string.Equals(m.Result, "success", StringComparison.OrdinalIgnoreCase);
            var observedDuringHarvest = m.Source is "harvest-assignment" or "harvest-direct" or "mortality-observation";
            var aiConfirmation = successful && !m.IsVoided
                ? aiConfirmations[m.MoltTime].Where(a => m.BoxId == null ||
                    Guid.TryParse(a.SourceId, out var alertBoxId) && alertBoxId == m.BoxId)
                    .OrderByDescending(a => a.ResolvedAt).FirstOrDefault()
                : null;
            // Chỉ lấy ảnh AI đúng cua, hộp và lần phát hiện đã được xác nhận.
            var detection = aiConfirmation is not null && Guid.TryParse(aiConfirmation.SourceId, out var evidenceBox)
                ? moltEvidence.Where(d => d.BoxId == evidenceBox && d.DetectedAt == aiConfirmation.CreatedAt)
                    .OrderBy(d => d.Id).FirstOrDefault()
                : null;
            IReadOnlyList<string> moltPhotos = aiConfirmation is not null || observedDuringHarvest
                ? detection?.MediaId is Guid mediaId ? [MediaReferenceGuard.ContentUrl(mediaId)] : []
                : JsonStringList.Parse(m.PhotoUrlsJson);
            var shellExitUnknown = successful && observedDuringHarvest && aiConfirmation is null;
            Guid? staffConfirmedBy = null;
            if (aiConfirmation is null && m.Source is ("harvest-assignment" or "mortality-observation"))
            {
                // Bản ghi lột trong nhiệm vụ lưu giờ kiểm tra, dùng giờ và hộp để tìm đúng người ghi nhận.
                var checkers = moltChecksByTime[m.MoltTime]
                    .Where(line => m.BoxId is null || line.BoxId == m.BoxId)
                    .Select(line => line.CheckedByUserId).Distinct().Take(2).ToArray();
                if (checkers.Length == 1)
                    staffConfirmedBy = checkers[0];
            }
            var moltActorId = aiConfirmation?.ResolvedBy ?? staffConfirmedBy;
            var moltActor = moltActorId.HasValue || m.Source != "ai"
                ? new CrabLifecycleActorDto("USER", moltActorId, ActorName(moltActorId))
                : Actor("AI", null, "AI System");
            var completedAt = aiConfirmation?.CreatedAt ?? m.CompletedAt ?? m.MoltTime;
            var startedAt = m.StartedAt;
            var duration = !shellExitUnknown && startedAt is DateTime st ? completedAt - st : (TimeSpan?)null;
            // Dữ liệu cũ có thể thiếu số đo trước lột. Chỉ dùng số cân đã ghi trước mốc sự kiện.
            var previousWeight = m.WeightBeforeGram is null && observedDuringHarvest
                ? weights.LastOrDefault(w => w.MeasuredAt < (startedAt ?? completedAt) && w.WeightGram > 0)
                : null;
            var initialWeight = m.WeightBeforeGram is null && observedDuringHarvest && previousWeight is null
                && crab.StockedAt < (startedAt ?? completedAt) && crab.InitialWeightGram > 0
                ? crab.InitialWeightGram
                : null;
            var weightBefore = m.WeightBeforeGram ?? previousWeight?.WeightGram ?? initialWeight;
            var weightBeforeSource = previousWeight is not null ? "history" : initialWeight is not null ? "stocking" : null;
            if (startedAt is DateTime start && start < completedAt.AddMinutes(-1))
            {
                events.Add(new CrabLifecycleEventDto(
                    $"MLS-{m.Id:N}",
                    crab.Id, crabCode, "MOLT_START", start,
                    "Bắt đầu lột xác",
                    $"Lần {moltNo}",
                    Loc(m.BoxId) ?? LocAt(start),
                    Actor(m.Source == "ai" ? "AI" : "USER", null, m.Source == "ai" ? "AI System" : "Người dùng"),
                    MapSource(m.Source, !string.IsNullOrWhiteSpace(m.CameraId)),
                    m.CameraId, null,
                    Meta(("moltNumber", moltNo), ("result", m.Result), ("resultLabel", resultLabel)),
                    moltPhotos, m.Notes, null));
            }
            var parts = new List<string> { $"Lần {moltNo}", resultLabel };
            if (duration is TimeSpan d && d.TotalMinutes > 0) parts.Add(FmtDuration(d));
            if (m.WeightBeforeGram is not null && m.WeightAfterGram is not null)
                parts.Add($"{FmtNum(m.WeightBeforeGram)} g → {FmtNum(m.WeightAfterGram)} g");
            events.Add(new CrabLifecycleEventDto(
                $"MLC-{m.Id:N}",
                crab.Id, crabCode, "MOLT_COMPLETE", completedAt,
                successful ? (shellExitUnknown ? "Xác nhận cua đã lột" : "Hoàn tất lột xác")
                    : "Ghi nhận lột xác chưa thành công",
                string.Join(" • ", parts),
                Loc(m.BoxId) ?? LocAt(completedAt),
                moltActor,
                MapSource(m.Source, !string.IsNullOrWhiteSpace(m.CameraId)),
                m.CameraId,
                Changes(
                    ("weightGram", m.WeightBeforeGram, m.WeightAfterGram),
                    ("carapaceWidthMm", m.ShellWidthBeforeMm, m.ShellWidthAfterMm),
                    ("carapaceLengthMm", m.ShellLengthBeforeMm, m.ShellLengthAfterMm)),
                Meta(
                    ("moltNumber", moltNo),
                    ("result", m.Result),
                    ("resultLabel", resultLabel),
                    ("durationMinutes", duration is TimeSpan td ? (int)td.TotalMinutes : null),
                    ("shellExitStatus", shellExitUnknown ? "unknown" : aiConfirmation is not null ? "ai_confirmed" : null),
                    ("aiDetectedAt", aiConfirmation?.CreatedAt),
                    ("confirmedAt", aiConfirmation?.ResolvedAt),
                    ("weightBefore", weightBefore),
                    ("weightBeforeSource", weightBeforeSource),
                    ("weightAfter", m.WeightAfterGram),
                    ("widthBefore", m.ShellWidthBeforeMm),
                    ("widthAfter", m.ShellWidthAfterMm),
                    ("lengthBefore", m.ShellLengthBeforeMm),
                    ("lengthAfter", m.ShellLengthAfterMm)),
                moltPhotos,
                m.Notes,
                string.Equals(m.Result, "failed", StringComparison.OrdinalIgnoreCase) ? "critical"
                    : string.Equals(m.Result, "abnormal", StringComparison.OrdinalIgnoreCase) ? "warning"
                    : null));
        }

        var harvests = (await _uow.CrabHarvestHistories.FindAsync(h => h.CrabId == crabId, ct)).ToList();
        var harvestLineIds = harvests.Select(h => h.HarvestLineId).OfType<Guid>().Distinct().ToArray();
        var harvestLines = harvestLineIds.Length == 0
            ? new Dictionary<Guid, HarvestLine>()
            : (await _uow.HarvestLines.FindAsync(
                line => line.CrabId == crabId && harvestLineIds.Contains(line.Id), ct))
                .ToDictionary(line => line.Id);
        var voucherIds = harvestLines.Values.Select(line => line.HarvestVoucherId).Distinct().ToArray();
        var vouchers = new Dictionary<Guid, HarvestVoucher>();
        if (voucherIds.Length > 0)
        {
            var allowedAreas = await _areas.AreaIdsAsync(ct);
            vouchers = (await _uow.HarvestVouchers.FindAsync(
                    voucher => voucherIds.Contains(voucher.Id), ct))
                .Where(voucher => allowedAreas is null ||
                    voucher.FarmingAreaId is Guid areaId && allowedAreas.Contains(areaId))
                .ToDictionary(voucher => voucher.Id);
        }

        var statuses = (await _uow.CrabStatusHistories.FindAsync(h => h.CrabId == crabId, ct)).ToList();
        var harvestTransitions = statuses
            .Where(h => h.NewStatus == CrabStatus.Harvested
                && string.Equals(h.Source?.Trim(), "harvest", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(h.Reason))
            .ToLookup(h => h.Reason!.Trim(), StringComparer.OrdinalIgnoreCase);
        var mergedStatusIds = new HashSet<Guid>();
        foreach (var harvest in harvests)
        {
            var line = harvest.HarvestLineId is Guid lineId ? harvestLines.GetValueOrDefault(lineId) : null;
            var voucher = line is null ? null : vouchers.GetValueOrDefault(line.HarvestVoucherId);
            var transitions = voucher is null
                ? Array.Empty<CrabStatusHistory>()
                : harvestTransitions[voucher.VoucherCode].OrderByDescending(h => h.ChangedAt).ToArray();
            foreach (var transition in transitions)
                mergedStatusIds.Add(transition.Id);

            var status = transitions.FirstOrDefault();
            var actorId = status?.ChangedByUserId ?? voucher?.PerformedByUserId;
            var actorName = ActorName(actorId);
            if (string.IsNullOrWhiteSpace(actorName))
                actorName = voucher?.PerformedByName ?? "Người dùng";
            var photos = voucher is null || line is null
                ? Array.Empty<string>()
                : JsonStringList.Parse(line.PhotoUrlsJson);
            if (photos.Count == 0 && voucher is { TotalQuantity: 1 })
                photos = JsonStringList.Parse(voucher.PhotoUrlsJson);

            // Khi có bản ghi đổi trạng thái cùng phiếu, hiển thị giờ hoàn tất thu hoạch.
            var harvestEventAt = status?.ChangedAt ?? harvest.HarvestedAt;
            events.Add(new CrabLifecycleEventDto(
                $"HRV-{harvest.Id:N}",
                crab.Id, crabCode, "HARVESTED", harvestEventAt,
                "Thu hoạch",
                string.Join(" • ", new[] { harvest.Grade, harvest.WeightGram is null
                    ? null : $"{FmtNum(harvest.WeightGram)} g" }.Where(value => !string.IsNullOrWhiteSpace(value))),
                line?.BoxId is Guid boxId ? Loc(boxId) ?? LocAt(harvest.HarvestedAt) : LocAt(harvest.HarvestedAt),
                Actor("USER", actorId, actorName),
                "MANUAL",
                null,
                Changes(("status", status?.OldStatus?.ToString() ?? "Alive", "Harvested")),
                Meta(("grade", harvest.Grade), ("weightGram", harvest.WeightGram), ("voucherCode", voucher?.VoucherCode)),
                photos,
                harvest.Notes ?? voucher?.VoucherCode,
                null));
        }

        foreach (var h in statuses)
        {
            var src = (h.Source ?? "").Trim().ToLowerInvariant();
            if (src is "transfer" or "assignment" || mergedStatusIds.Contains(h.Id)) continue;

            var actorName = ActorName(h.ChangedByUserId);
            var actor = string.IsNullOrWhiteSpace(actorName)
                ? Actor(src is "ai" or "auto" ? "AI" : "SYSTEM", h.ChangedByUserId, src is "ai" or "auto" ? "AI System" : "System")
                : Actor("USER", h.ChangedByUserId, actorName);
            var beforeLabel = ConditionVi(h.OldCondition, h.OldStatus);
            var afterLabel = ConditionVi(h.NewCondition, h.NewStatus);
            var eventTypeName = h.NewStatus switch
            {
                CrabStatus.Harvested => "HARVESTED",
                CrabStatus.Sold => "HARVESTED",
                CrabStatus.Dead => "DEAD",
                CrabStatus.Missing => "MISSING",
                CrabStatus.Alive when h.OldStatus == CrabStatus.Missing => "RECOVERED",
                _ when (h.Reason ?? "").StartsWith("CRAB_CREATED", StringComparison.OrdinalIgnoreCase)
                    => "CRAB_CREATED",
                _ when (h.Reason ?? "").StartsWith("CRAB_PROFILE_UPDATED", StringComparison.OrdinalIgnoreCase)
                    => "CRAB_PROFILE_UPDATED",
                _ when (h.Reason ?? "").Contains("sắp thu hoạch", StringComparison.OrdinalIgnoreCase)
                    || (h.Reason ?? "").Contains("ready", StringComparison.OrdinalIgnoreCase)
                    => "HARVEST_READY",
                _ => "HEALTH_CHECK"
            };
            var title = eventTypeName switch
            {
                "HARVESTED" => h.NewStatus == CrabStatus.Sold ? "Đã bán" : "Thu hoạch",
                "DEAD" => "Ghi nhận chết",
                "MISSING" => "Ghi nhận thất lạc",
                "RECOVERED" => "Tìm thấy cua và khôi phục phân hộp",
                "HARVEST_READY" => "Sẵn sàng thu hoạch",
                "CRAB_CREATED" => "Tạo cá thể",
                "CRAB_PROFILE_UPDATED" => "Cập nhật thông tin cua",
                _ => "Kiểm tra sức khỏe"
            };
            var line = eventTypeName == "CRAB_CREATED"
                ? string.Join(" · ", new[]
                {
                    string.IsNullOrWhiteSpace(lot?.LotCode) ? null : $"Lô {lot!.LotCode}",
                    crab.WeightGram is decimal wg ? $"{FmtNum(wg)} g" : null,
                    SizePair(crab.CarapaceWidthMm, crab.CarapaceLengthMm)
                }.Where(s => !string.IsNullOrWhiteSpace(s)))
                : beforeLabel != null && afterLabel != null && beforeLabel != afterLabel
                    ? $"{beforeLabel} → {afterLabel}"
                    : afterLabel ?? h.Reason ?? title;
            events.Add(new CrabLifecycleEventDto(
                $"HLT-{h.Id:N}",
                crab.Id, crabCode, eventTypeName, h.ChangedAt,
                title, line,
                (h.NewStatus == CrabStatus.Missing
                    ? Loc(allocsAll.LastOrDefault(a => a.StartTime <= h.ChangedAt)?.BoxId)
                    : LocAt(h.ChangedAt)), actor, MapSource(h.Source), null,
                Changes(("condition", beforeLabel, afterLabel), ("status", h.OldStatus?.ToString(), h.NewStatus.ToString())),
                Meta(
                    ("conditionBefore", beforeLabel),
                    ("conditionAfter", afterLabel),
                    ("statusBefore", h.OldStatus?.ToString()),
                    ("statusAfter", h.NewStatus.ToString())),
                Array.Empty<string>(),
                h.Reason,
                h.NewCondition is CrabCondition.Problem or CrabCondition.Dead ? "warning" : null));
        }

        CrabBoxAllocation? prevAlloc = null;
        foreach (var a in allocsAll)
        {
            if (prevAlloc is null)
            {
                prevAlloc = a;
                continue;
            }
            var fromBox = ctx.Boxes.FirstOrDefault(b => b.Id == prevAlloc.BoxId);
            var toBox = ctx.Boxes.FirstOrDefault(b => b.Id == a.BoxId);
            events.Add(new CrabLifecycleEventDto(
                $"TRF-{a.Id:N}",
                crab.Id, crabCode, "BOX_TRANSFER", a.StartTime,
                "Chuyển hộp",
                string.Join(" → ", new[] { fromBox?.Code, toBox?.Code }.Where(code => !string.IsNullOrWhiteSpace(code))),
                Loc(a.BoxId),
                Actor("USER", null, "Người dùng"),
                "MANUAL",
                null,
                Changes(("boxId", fromBox?.Code ?? prevAlloc.BoxId.ToString(), toBox?.Code ?? a.BoxId.ToString())),
                Meta(
                    ("fromBoxId", prevAlloc.BoxId.ToString()),
                    ("fromBoxCode", fromBox?.Code),
                    ("toBoxId", a.BoxId.ToString()),
                    ("toBoxCode", toBox?.Code),
                    ("reason", a.Notes)),
                Array.Empty<string>(),
                a.Notes,
                null));
            prevAlloc = a;
        }

        var analyses = (await _uow.CrabAiAnalyses.FindAsync(a => a.CrabId == crabId, ct)).ToList();
        foreach (var a in analyses)
        {
            var anomaly = !string.IsNullOrWhiteSpace(a.AnomalyNote);
            var low = (a.ActivityLevel ?? "").Contains("low", StringComparison.OrdinalIgnoreCase)
                || (a.ActivityLevel ?? "").Contains("thấp", StringComparison.OrdinalIgnoreCase);
            var title = anomaly || low ? "AI phát hiện" : "AI kiểm tra";
            var line = anomaly
                ? a.AnomalyNote!
                : low
                    ? a.ActivityLevel ?? "Giảm vận động bất thường"
                    : string.IsNullOrWhiteSpace(a.Prediction)
                        ? "Không phát hiện bất thường"
                        : a.Prediction;
            var media = string.IsNullOrWhiteSpace(a.MediaUrl)
                ? Array.Empty<string>()
                : new[] { a.MediaUrl! };
            events.Add(new CrabLifecycleEventDto(
                $"AI-{a.Id:N}",
                crab.Id, crabCode, "AI_DETECTION", a.AnalyzedAt,
                title, line,
                Loc(a.BoxId) ?? LocAt(a.AnalyzedAt),
                Actor("AI", null, "AI System"),
                "AI_CAMERA",
                currentBox is null ? null : null,
                Changes(("activityLevel", null, a.ActivityLevel), ("prediction", null, a.Prediction)),
                Meta(
                    ("prediction", a.Prediction),
                    ("confidence", a.Confidence),
                    ("activityLevel", a.ActivityLevel),
                    ("anomalyNote", a.AnomalyNote),
                    ("modelVersion", a.ModelVersion)),
                media,
                a.AnomalyNote,
                anomaly || low ? "warning" : null));
        }

        var deaths = (await _uow.CrabMortalityRecords.FindAsync(h => h.CrabId == crabId, ct)).ToList();
        foreach (var d in deaths)
        {
            var name = ActorName(d.RecordedBy);
            events.Add(new CrabLifecycleEventDto(
                $"DED-{d.Id:N}",
                crab.Id, crabCode, "DEAD", d.MortalityDate,
                "Ghi nhận chết",
                d.Notes ?? d.Cause.ToString(),
                LocAt(d.MortalityDate),
                string.IsNullOrWhiteSpace(name) ? Actor("SYSTEM", d.RecordedBy, "System") : Actor("USER", d.RecordedBy, name),
                "MANUAL",
                null,
                Changes(("status", "Alive", "Dead")),
                Meta(("cause", d.Cause.ToString())),
                Array.Empty<string>(),
                d.Notes,
                "critical"));
        }

        var code = crab.Code ?? "";
        var boxCode = currentBox?.Code ?? "";
        var alerts = (await _uow.Alerts.GetAllAsync(ct))
            .Where(a =>
                (!string.IsNullOrWhiteSpace(code) && a.Message.Contains(code, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(boxCode) && a.Message.Contains(boxCode, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        foreach (var a in alerts)
        {
            var sev = a.Severity.ToString().ToLowerInvariant();
            events.Add(new CrabLifecycleEventDto(
                $"ALR-{a.Id:N}",
                crab.Id, crabCode, "ALERT_CREATED", a.CreatedAt,
                "Cảnh báo",
                a.Message,
                Loc(currentBoxId),
                Actor("SYSTEM", null, "System"),
                "SYSTEM",
                null, null,
                Meta(("severity", sev), ("severityLabel", AlertSevVi(a.Severity)), ("status", a.Status.ToString())),
                Array.Empty<string>(),
                a.Message,
                sev));
            if (a.Status == AlertStatus.Resolved || a.AcknowledgedAt is not null)
            {
                events.Add(new CrabLifecycleEventDto(
                    $"ALX-{a.Id:N}",
                    crab.Id, crabCode, "ALERT_RESOLVED", a.AcknowledgedAt ?? a.UpdatedAt ?? a.CreatedAt,
                    "Xác nhận cảnh báo",
                    a.Message,
                    Loc(currentBoxId),
                    Actor("USER", a.AcknowledgedBy, string.IsNullOrWhiteSpace(ActorName(a.AcknowledgedBy)) ? "Người dùng" : ActorName(a.AcknowledgedBy)),
                    "MANUAL",
                    null, null,
                    Meta(("severity", sev), ("status", a.Status.ToString())),
                    Array.Empty<string>(),
                    a.Message,
                    null));
            }
        }

        IEnumerable<CrabLifecycleEventDto> filtered = events;
        if (from.HasValue)
            filtered = filtered.Where(e => e.OccurredAt >= from.Value);
        if (to.HasValue)
            filtered = filtered.Where(e => e.OccurredAt <= to.Value);

        var q = (search ?? "").Trim();
        if (q.Length > 0)
        {
            filtered = filtered.Where(e => EventMatchesSearch(e, q));
        }

        var dated = filtered.ToList();
        var summary = new CrabLifecycleSummaryDto(
            dated.Count,
            dated.Count(e => e.EventType == "FEEDING"),
            dated.Count(e => e.EventType == "GROWTH_UPDATE"),
            dated.Count(e => e.EventType is "MOLT_START" or "MOLT_COMPLETE"),
            dated.Count(e => e.EventType == "HEALTH_CHECK"),
            dated.Count(e => e.EventType == "BOX_TRANSFER"),
            dated.Count(e => e.EventType == "AI_DETECTION"),
            dated.Count(e => e.EventType == "ALERT_CREATED"),
            dated.Count(e => e.EventType is "HARVESTED" or "HARVEST_READY"),
            dated.Count(e => e.EventType == "SYSTEM"),
            dated.Count(e => e.EventType == "NOTE_UPDATED"),
            dated.Count(e => e.EventType == "MISSING"),
            dated.Count(e => e.EventType == "RECOVERED"));

        var typeKey = (eventType ?? "").Trim().ToUpperInvariant();
        if (typeKey is not ("" or "ALL" or "TẤT CẢ"))
        {
            dated = dated.Where(e => EventTypeMatches(e.EventType, typeKey)).ToList();
        }

        var desc = !string.Equals(sort, "asc", StringComparison.OrdinalIgnoreCase);
        dated = desc
            ? dated.OrderByDescending(e => e.OccurredAt).ToList()
            : dated.OrderBy(e => e.OccurredAt).ToList();

        if (skip < 0) skip = 0;
        if (take <= 0) take = 20;
        if (take > 500) take = 500;
        var page = dated.Skip(skip).Take(take).ToList();
        return ApiResponse<CrabLifecycleEventsDto>.Ok(new CrabLifecycleEventsDto(
            page, dated.Count, skip + page.Count < dated.Count, summary));
    }

    private static bool EventTypeMatches(string eventType, string filter) => filter switch
    {
        "FEEDING" or "CHOAN" or "CHO_AN" => eventType == "FEEDING",
        "GROWTH" or "GROWTH_UPDATE" or "SINHTRUONG" => eventType == "GROWTH_UPDATE",
        "MOLT" or "MOLT_START" or "MOLT_COMPLETE" or "LOTXAC" => eventType is "MOLT_START" or "MOLT_COMPLETE",
        "HEALTH" or "HEALTH_CHECK" or "SUCKHOE" => eventType == "HEALTH_CHECK",
        "TRANSFER" or "BOX_TRANSFER" or "CHUYENHOP" => eventType == "BOX_TRANSFER",
        "AI" or "AI_DETECTION" => eventType == "AI_DETECTION",
        "ALERT" or "ALERT_CREATED" or "CANHBAO" => eventType == "ALERT_CREATED",
        "ALERT_RESOLVED" => eventType == "ALERT_RESOLVED",
        "HARVEST" or "HARVESTED" or "HARVEST_READY" or "THUHOACH" => eventType is "HARVESTED" or "HARVEST_READY",
        "SYSTEM" or "HETHONG" => eventType == "SYSTEM",
        "NOTE" or "NOTE_UPDATED" or "GHICHU" => eventType == "NOTE_UPDATED",
        "PROFILE" or "CRAB_PROFILE_UPDATED" => eventType == "CRAB_PROFILE_UPDATED",
        "CREATED" or "CRAB_CREATED" or "TAOCATHE" => eventType == "CRAB_CREATED",
        "DEAD" => eventType == "DEAD",
        "MISSING" => eventType is "MISSING" or "RECOVERED",
        _ => eventType.Equals(filter, StringComparison.OrdinalIgnoreCase)
    };

    private static bool EventMatchesSearch(CrabLifecycleEventDto e, string q)
    {
        var hay = string.Join(' ', new[]
        {
            e.Title, e.Summary, e.Note, e.EventType, e.Source, e.CameraId,
            e.Actor.Name, e.Location?.BoxCode, e.Location?.RowCode, e.Location?.FarmAreaCode,
            e.CrabCode
        }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return hay.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    private static Guid? ParseFirstGuid(string? json)
    {
        foreach (var s in JsonStringList.Parse(json))
            if (Guid.TryParse(s, out var g) && g != Guid.Empty) return g;
        return null;
    }

    private static string FmtNum(decimal? v)
    {
        if (v is null) return "";
        return v.Value == decimal.Truncate(v.Value) ? v.Value.ToString("0") : v.Value.ToString("0.#");
    }

    private static string FmtSigned(decimal? v)
    {
        if (v is null) return "";
        var n = FmtNum(v);
        return v >= 0 ? $"+{n}" : n;
    }

    private static string? SizePair(decimal? w, decimal? l)
    {
        if (w is null && l is null) return null;
        return $"{string.Join(" × ", new[] { w, l }.Where(value => value.HasValue).Select(FmtNum))} mm";
    }

    private static string FmtDuration(TimeSpan d)
    {
        if (d.TotalHours >= 1)
            return d.Minutes == 0 ? $"{(int)d.TotalHours} giờ" : $"{(int)d.TotalHours} giờ {d.Minutes} phút";
        return $"{(int)d.TotalMinutes} phút";
    }

    private static string? Truncate(string? s, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim();
        return t.Length <= max ? t : t[..max] + "…";
    }

    private static string? ActivityLabel(int? score)
    {
        if (score is null) return null;
        if (score <= 30) return "Thấp";
        if (score <= 70) return "Bình thường";
        return "Cao";
    }

    private static string? ActivityChangeSummary(int? before, int? after)
    {
        var a = ActivityLabel(before);
        var b = ActivityLabel(after);
        if (a == null && b == null) return null;
        if (a != null && b != null && a != b) return $"Vận động {a} → {b}";
        return $"Vận động {b ?? a}";
    }

    private static string? FeedingGrade(int? pct) => pct switch
    {
        null => null,
        >= 80 => "Tốt",
        >= 50 => "Theo dõi",
        _ => "Cảnh báo"
    };

    private static string MoltResultVi(string? result) => (result ?? "").Trim().ToLowerInvariant() switch
    {
        "success" or "normal" => "Bình thường",
        "monitoring" => "Theo dõi",
        "abnormal" => "Bất thường",
        "failed" => "Lột thất bại",
        _ => string.IsNullOrWhiteSpace(result) ? "Bình thường" : result
    };

    private static string? ConditionVi(CrabCondition? condition, CrabStatus? status)
    {
        if (status == CrabStatus.Harvested) return "Thu hoạch";
        if (status == CrabStatus.Sold) return "Đã bán";
        if (status == CrabStatus.Dead) return "Đã chết";
        if (status == CrabStatus.Missing) return "Thất lạc";
        return condition switch
        {
            null => null,
            CrabCondition.Normal => "Khỏe mạnh",
            CrabCondition.Premolt => "Sắp lột",
            CrabCondition.Molting => "Đang lột",
            CrabCondition.Softshell => "Cua mềm",
            CrabCondition.Problem => "Có vấn đề",
            CrabCondition.Weak => "Theo dõi",
            CrabCondition.Dead => "Đã chết",
            CrabCondition.Harvested => "Thu hoạch",
            CrabCondition.Sold => "Đã bán",
            _ => condition.ToString()
        };
    }

    private static string AlertSevVi(AlertSeverity s) => s switch
    {
        AlertSeverity.Critical => "Nghiêm trọng",
        AlertSeverity.Warning => "Theo dõi",
        _ => "Thông tin"
    };

    private static CrabWeightHistoryDto MapWeight(CrabWeightHistory h) =>
        new(h.Id, h.CrabId, h.WeightGram, h.MeasuredAt, h.Source, h.Notes,
            h.CarapaceWidthMm, h.CarapaceLengthMm, h.RecordedByName,
            JsonStringList.Parse(h.PhotoUrlsJson));

    public async Task<ApiResponse<IReadOnlyList<CrabAiAnalysisDto>>> GetCrabAiAnalysesAsync(
        Guid crabId, CancellationToken ct = default)
    {
        var crab = await _uow.Crabs.GetByIdAsync(crabId, ct)
            ?? throw AppException.NotFound("Crab");
        await EnsureCrabAreaAsync(crab, ct);
        var rows = (await _uow.CrabAiAnalyses.FindAsync(h => h.CrabId == crabId, ct))
            .OrderByDescending(h => h.AnalyzedAt)
            .Select(h => new CrabAiAnalysisDto(
                h.Id, h.CrabId, h.BoxId, h.Prediction, h.Confidence,
                h.ActivityLevel, h.AnomalyNote, h.MediaUrl, h.ModelVersion, h.AnalyzedAt))
            .ToList();
        return ApiResponse<IReadOnlyList<CrabAiAnalysisDto>>.Ok(rows);
    }

    public async Task<ApiResponse<IReadOnlyList<CrabHarvestHistoryDto>>> GetCrabHarvestHistoryAsync(
        Guid crabId, CancellationToken ct = default)
    {
        var crab = await _uow.Crabs.GetByIdAsync(crabId, ct)
            ?? throw AppException.NotFound("Crab");
        await EnsureCrabAreaAsync(crab, ct);
        var rows = (await _uow.CrabHarvestHistories.FindAsync(h => h.CrabId == crabId, ct))
            .OrderByDescending(h => h.HarvestedAt)
            .Select(h => new CrabHarvestHistoryDto(
                h.Id, h.CrabId, h.HarvestLineId, h.HarvestedAt, h.WeightGram, h.Grade, h.Notes))
            .ToList();
        return ApiResponse<IReadOnlyList<CrabHarvestHistoryDto>>.Ok(rows);
    }

    // ─── Hierarchy helpers ──────────────────────────────────────────────────

    /// <summary>
    /// Dọn mọi bản ghi con trỏ tới cua/hộp sắp bị xoá, trước khi xoá cha.
    /// Gồm 2 loại:
    ///  - FK "NO ACTION": không dọn trước thì DB chặn, cả transaction fail.
    ///  - Cột tham chiếu KHÔNG có FK: không dọn thì thành bản ghi mồ côi.
    /// Các FK đã là CASCADE (CrabBoxAllocations/BoxStatusHistories/MoltingRecords
    /// theo CrabId, CrabMortalityRecords) vẫn liệt kê tường minh cho chắc.
    /// ponytail: quét theo danh sách Id trong bộ nhớ — thao tác admin hiếm, phạm vi 1 khu.
    /// </summary>
    private async Task RemoveDependentsAsync(
        IReadOnlyCollection<Guid> crabIds, IReadOnlyCollection<Guid> boxIds, CancellationToken ct)
    {
        var qrCodes = new List<QrCode>();

        if (crabIds.Count > 0)
        {
            await RemoveWhereAsync(_uow.AiDetections, x => x.CrabId != null && crabIds.Contains(x.CrabId.Value), ct);
            await RemoveWhereAsync(_uow.HarvestLines, x => x.CrabId != null && crabIds.Contains(x.CrabId.Value), ct);
            await RemoveWhereAsync(_uow.Inspections, x => x.CrabId != null && crabIds.Contains(x.CrabId.Value), ct);
            await RemoveWhereAsync(_uow.MediaAssets, x => x.CrabId != null && crabIds.Contains(x.CrabId.Value), ct);
            await RemoveWhereAsync(_uow.SalesOrderLines, x => x.CrabId != null && crabIds.Contains(x.CrabId.Value), ct);

            await RemoveWhereAsync(_uow.MoltingRecords, x => crabIds.Contains(x.CrabId), ct);
            await RemoveWhereAsync(_uow.CrabBoxAllocations, x => crabIds.Contains(x.CrabId), ct);
            await RemoveWhereAsync(_uow.CrabMortalityRecords, x => crabIds.Contains(x.CrabId), ct);
            await RemoveWhereAsync(_uow.CrabStatusHistories, x => crabIds.Contains(x.CrabId), ct);
            await RemoveWhereAsync(_uow.CrabWeightHistories, x => crabIds.Contains(x.CrabId), ct);
            await RemoveWhereAsync(_uow.CrabHarvestHistories, x => crabIds.Contains(x.CrabId), ct);
            await RemoveWhereAsync(_uow.CrabAiAnalyses, x => crabIds.Contains(x.CrabId), ct);

            qrCodes.AddRange(await _uow.QrCodes.FindAsync(
                q => q.CrabId != null && crabIds.Contains(q.CrabId.Value), ct));
        }

        if (boxIds.Count > 0)
        {
            await RemoveWhereAsync(_uow.HarvestLines, x => x.BoxId != null && boxIds.Contains(x.BoxId.Value), ct);
            await RemoveWhereAsync(_uow.MediaAssets, x => x.BoxId != null && boxIds.Contains(x.BoxId.Value), ct);
            await RemoveWhereAsync(_uow.MoltingRecords, x => x.BoxId != null && boxIds.Contains(x.BoxId.Value), ct);

            await RemoveWhereAsync(_uow.BoxStatusHistories, x => boxIds.Contains(x.BoxId), ct);
            await RemoveWhereAsync(_uow.CrabBoxAllocations, x => boxIds.Contains(x.BoxId), ct);
            await RemoveWhereAsync(_uow.AiDetections, x => x.BoxId != null && boxIds.Contains(x.BoxId.Value), ct);
            await RemoveWhereAsync(_uow.CrabAiAnalyses, x => x.BoxId != null && boxIds.Contains(x.BoxId.Value), ct);
            await RemoveWhereAsync(_uow.Inspections, x => x.BoxId != null && boxIds.Contains(x.BoxId.Value), ct);
            await RemoveWhereAsync(_uow.SaleTransactions, x => x.BoxId != null && boxIds.Contains(x.BoxId.Value), ct);

            qrCodes.AddRange(await _uow.QrCodes.FindAsync(
                q => q.BoxId != null && boxIds.Contains(q.BoxId.Value), ct));
        }

        // QR là cha của TraceabilityLink -> xoá liên kết trước rồi mới xoá QR.
        var qrIds = qrCodes.Select(q => q.Id).Distinct().ToList();
        if (qrIds.Count > 0)
            await RemoveWhereAsync(_uow.TraceabilityLinks, x => qrIds.Contains(x.QrCodeId), ct);

        foreach (var qr in qrCodes.DistinctBy(q => q.Id))
            _uow.QrCodes.Remove(qr);
    }

    /// <summary>
    /// FarmOperations.BoxIdsJson / CrabIdsJson là tham chiếu mềm (không FK).
    /// Không dọn thì JSON còn giữ Id của hộp / cua vừa bị xoá.
    /// </summary>
    private async Task ClearOperationRefsAsync(
        IReadOnlyCollection<Guid> boxIds, IReadOnlyCollection<Guid> crabIds, CancellationToken ct)
    {
        if (boxIds.Count == 0 && crabIds.Count == 0)
            return;

        foreach (var op in await _uow.FarmOperations.GetAllAsync(ct))
        {
            var changed = false;

            if (boxIds.Count > 0 && TryRemoveRefs(op.BoxIdsJson, boxIds, out var boxesJson))
            {
                op.BoxIdsJson = boxesJson;
                changed = true;
            }
            if (crabIds.Count > 0 && TryRemoveRefs(op.CrabIdsJson, crabIds, out var crabsJson))
            {
                op.CrabIdsJson = crabsJson;
                changed = true;
            }

            if (changed)
                _uow.FarmOperations.Update(op);
        }
    }

    /// <summary>Bỏ các Id đã xoá khỏi mảng JSON. Trả về true nếu có thay đổi.</summary>
    private static bool TryRemoveRefs(
        string? json, IReadOnlyCollection<Guid> goneIds, out string updated)
    {
        updated = json ?? "[]";
        if (string.IsNullOrWhiteSpace(json))
            return false;

        List<string>? ids;
        try
        {
            ids = JsonSerializer.Deserialize<List<string>>(json);
        }
        catch (JsonException)
        {
            return false; // JSON hỏng: không đoán, để nguyên
        }

        if (ids == null)
            return false;

        var gone = goneIds.Select(g => g.ToString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var kept = ids.Where(x => !gone.Contains(x)).ToList();
        if (kept.Count == ids.Count)
            return false;

        updated = JsonSerializer.Serialize(kept);
        return true;
    }

    private async Task RemoveWhereAsync<T>(
        IRepository<T> repo, Expression<Func<T, bool>> predicate, CancellationToken ct)
        where T : class
    {
        foreach (var entity in await repo.FindAsync(predicate, ct))
            repo.Remove(entity);
    }

    private async Task<FarmingArea> RequireAreaAsync(Guid id, bool requireActive, CancellationToken ct)
    {
        if (id == Guid.Empty)
            throw AppException.BadRequest("FarmingAreaId is required.");
        var area = await _uow.FarmingAreas.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("FarmingArea");
        if (requireActive && !area.IsActive)
            throw AppException.BadRequest($"Farming area '{area.Name}' is inactive.");
        return area;
    }

    private async Task<FarmingRow> RequireRowAsync(Guid id, bool requireActive, CancellationToken ct)
    {
        if (id == Guid.Empty)
            throw AppException.BadRequest("FarmingRowId is required.");
        var row = await _uow.FarmingRows.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("FarmingRow");
        if (requireActive && !row.IsActive)
            throw AppException.BadRequest($"Farming row '{row.Name}' is inactive.");
        return row;
    }

    private async Task<Box> RequireBoxAsync(Guid id, CancellationToken ct)
    {
        if (id == Guid.Empty)
            throw AppException.BadRequest("BoxId is required.");
        return await _uow.Boxes.GetByIdAsync(id, ct) ?? throw AppException.NotFound("Box");
    }

    /// <summary>Boxes with no live crab (prefer IsOccupied=false / status empty).</summary>
    private async Task<List<Box>> ListEmptyBoxesAsync(
        Guid? farmingAreaId, Guid? farmingRowId, CancellationToken ct)
    {
        var ctx = await LoadBoxContextAsync(ct);
        var openAllocations = await _uow.CrabBoxAllocations.FindAsync(a => a.EndTime == null, ct);
        var occupied = openAllocations.Select(a => a.BoxId).ToHashSet();
        occupied.UnionWith(ctx.CrabsByBox.Keys);

        IEnumerable<Box> q = ctx.Boxes.Where(b =>
            CrabRegistrationRules.IsEmptyBox(b) && !occupied.Contains(b.Id)
            && ctx.Rows.TryGetValue(b.FarmingRowId, out var row) && row.IsActive
            && ctx.Areas.TryGetValue(row.FarmingAreaId, out var area) && area.IsActive);
        if (farmingRowId.HasValue && farmingRowId != Guid.Empty)
            q = q.Where(b => b.FarmingRowId == farmingRowId.Value);
        else if (farmingAreaId.HasValue && farmingAreaId != Guid.Empty)
        {
            var rowIds = ctx.Rows.Values
                .Where(r => r.FarmingAreaId == farmingAreaId.Value && r.IsActive)
                .Select(r => r.Id)
                .ToHashSet();
            q = q.Where(b => rowIds.Contains(b.FarmingRowId));
        }

        return q.OrderBy(b => b.Code, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private async Task<FarmAvailabilityDto> BuildAvailabilityAsync(
        Guid? farmingAreaId, Guid? farmingRowId, CancellationToken ct)
    {
        var scope = await ScopeAreaIdsAsync(ct);
        var allowed = scope?.ToArray() ?? Array.Empty<Guid>();
        var unrestricted = scope is null;
        var areas = (await _uow.FarmingAreas.FindAsync(a =>
            (unrestricted || allowed.Contains(a.Id)) &&
            (farmingAreaId == null || farmingAreaId == Guid.Empty || a.Id == farmingAreaId), ct))
            .Where(a => (scope is null || scope.Contains(a.Id)) &&
                (!farmingAreaId.HasValue || farmingAreaId == Guid.Empty || a.Id == farmingAreaId))
            .ToDictionary(a => a.Id);
        var areaIds = areas.Keys.ToArray();
        var rows = (await _uow.FarmingRows.FindAsync(r => areaIds.Contains(r.FarmingAreaId) &&
            (farmingRowId == null || farmingRowId == Guid.Empty || r.Id == farmingRowId), ct))
            .Where(r => areas.ContainsKey(r.FarmingAreaId) &&
                (!farmingRowId.HasValue || farmingRowId == Guid.Empty || r.Id == farmingRowId)).ToArray();
        var rowIds = rows.Select(r => r.Id).ToArray();
        var boxes = (await _uow.Boxes.FindAsync(b => rowIds.Contains(b.FarmingRowId), ct)).ToArray();
        var boxIds = boxes.Select(b => b.Id).ToArray();
        var occupied = (await _uow.CrabBoxAllocations.FindAsync(a =>
            a.EndTime == null && boxIds.Contains(a.BoxId), ct)).Select(a => a.BoxId).ToHashSet();
        var live = await _uow.Crabs.FindAsync(c => c.BoxId.HasValue && boxIds.Contains(c.BoxId.Value) &&
            (c.Status == CrabStatus.Alive || c.Status == CrabStatus.Molting ||
             c.Status == CrabStatus.Quarantined || c.Status == CrabStatus.PendingDeath), ct);
        occupied.UnionWith(live.Select(c => c.BoxId!.Value));
        var byRow = boxes.ToLookup(b => b.FarmingRowId);
        var empty = new List<AvailableBoxDto>();
        var processing = new List<AvailableBoxDto>();
        var now = DateTime.UtcNow;
        var result = new List<RowAvailabilityDto>();
        foreach (var row in rows.OrderBy(r => r.Name))
        {
            var area = areas[row.FarmingAreaId];
            var group = byRow[row.Id].ToArray();
            var taken = group.Count(b => occupied.Contains(b.Id));
            var available = new List<AvailableBoxDto>();
            foreach (var box in group.Where(b => area.IsActive && row.IsActive &&
                !occupied.Contains(b.Id) && CrabRegistrationRules.IsPhysicallyEmptyBox(b)))
            {
                var item = new AvailableBoxDto(box.Id, box.Code, row.Id, area.Id, row.Name, area.Name, box.Status);
                if (box.StockingHoldExpiresAt > now)
                    processing.Add(item);
                else
                    available.Add(item);
            }
            empty.AddRange(available);
            var free = !area.IsActive || !row.IsActive ? 0 :
                row.Capacity <= 0 ? -1 : Math.Max(0, row.Capacity - group.Length);
            result.Add(new RowAvailabilityDto(row.Id, area.Id, row.Name, area.Name, row.Capacity,
                group.Length, available.Count, free, taken, group.Length - taken - available.Count));
        }
        empty.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Code, b.Code));
        return new FarmAvailabilityDto(empty.Count, result.Sum(r => r.OccupiedBoxCount),
            empty.FirstOrDefault(), empty, result, result.Sum(r => r.UnavailableBoxCount))
        {
            ProcessingBoxes = processing
        };
    }

    private sealed class BoxContext
    {
        public PagedResult<Box>? BoxPage { get; init; }
        public List<Box> Boxes { get; init; } = [];
        public Dictionary<Guid, FarmingRow> Rows { get; init; } = new();
        public Dictionary<Guid, FarmingArea> Areas { get; init; } = new();
        public Dictionary<Guid, List<Crab>> CrabsByBox { get; init; } = new();
        public Dictionary<Guid, Guid> BoxByCrab { get; init; } = new();
        /// <summary>CrabId → StartTime của allocation đang mở.</summary>
        public Dictionary<Guid, DateTime> InBoxSinceByCrab { get; init; } = new();
        public List<Alert> ActiveAlerts { get; init; } = [];
        public ILookup<Guid, Alert> MoltAlerts { get; init; } = Enumerable.Empty<Alert>().ToLookup(a => a.Id);
        public Dictionary<Guid, RailPreviewStore.MoltPreview> MoltPreviews { get; init; } = [];

        public bool HasMoltAlert(Box box, Crab crab, Guid? areaId)
        {
            var since = InBoxSinceByCrab.GetValueOrDefault(crab.Id, crab.StockedAt);
            if (since < crab.StockedAt) since = crab.StockedAt;
            var alert = MoltAlerts[box.Id].FirstOrDefault(a => a.CreatedAt >= since
                && (a.FarmingAreaId == null || a.FarmingAreaId == areaId)
                && (a.ReviewCrabId == null || a.ReviewCrabId == crab.Id));
            if (alert is { Status: AlertStatus.Active or AlertStatus.Acknowledged or AlertStatus.InProgress }
                || alert?.ResolutionReason == "Molt confirmed") return true;

            return MoltPreviews.TryGetValue(box.Id, out var preview)
                && preview.CrabId == crab.Id && preview.Since >= since
                // RailBoxSlot is zero-based, whereas the rack and Boxes start at 1.
                && preview.Tier + 1 == box.TierNumber && preview.Column + 1 == box.ColumnNumber
                && (alert == null || preview.TakenAt > (alert.ResolvedAt ?? alert.CreatedAt));
        }
    }

    private async Task<BoxContext> LoadBoxContextAsync(CancellationToken ct,
        HashSet<Guid>? scope = null, Guid? areaId = null, Guid? rowId = null, BoxFilter? paging = null)
    {
        PagedResult<Box>? page = null;
        List<Box> boxes;
        Dictionary<Guid, FarmingRow> rows;
        Dictionary<Guid, FarmingArea> areas;
        if (scope is null && !areaId.HasValue && !rowId.HasValue)
        {
            boxes = (await _uow.Boxes.GetAllAsync(ct)).ToList();
            rows = (await _uow.FarmingRows.GetAllAsync(ct)).ToDictionary(r => r.Id);
            areas = (await _uow.FarmingAreas.GetAllAsync(ct)).ToDictionary(a => a.Id);
        }
        else
        {
            var allowed = scope?.ToArray() ?? Array.Empty<Guid>();
            var unrestricted = scope is null;
            rows = (await _uow.FarmingRows.FindAsync(r =>
                (unrestricted || allowed.Contains(r.FarmingAreaId)) &&
                (areaId == null || r.FarmingAreaId == areaId) &&
                (rowId == null || r.Id == rowId), ct)).ToDictionary(r => r.Id);
            if (rows.Count == 0 && paging is null) return new BoxContext();
            var rowIds = rows.Keys.ToArray();
            var areaIds = rows.Values.Select(r => r.FarmingAreaId).Distinct().ToArray();
            if (paging?.PageSize is int pageSize)
            {
                page = await _uow.Boxes.Query().AsNoTracking().Where(b => rowIds.Contains(b.FarmingRowId))
                    .OrderBy(b => b.Code).ThenBy(b => b.Id).ReadPageAsync(paging.Page, pageSize, ct);
                boxes = page.Items.ToList();
                if (boxes.Count == 0) return new BoxContext { BoxPage = page };
            }
            else
                boxes = (await _uow.Boxes.FindAsync(b => rowIds.Contains(b.FarmingRowId), ct)).ToList();
            areas = (await _uow.FarmingAreas.FindAsync(a => areaIds.Contains(a.Id), ct)).ToDictionary(a => a.Id);
        }
        var (crabsByBox, boxByCrab, inBoxSince) = await LoadLiveCrabLocationsAsync(
            ct, page is null ? null : boxes.Select(b => b.Id).ToArray());
        var now = DateTime.UtcNow;
        var cutoff = now - AiMoltingCycle.Window;
        var alerts = (await _uow.Alerts.FindAsync(a => a.Status == AlertStatus.Active
            || (a.IncidentType == AiOpsService.MoltingIncident && a.SourceType == "Box"
                && a.CreatedAt > cutoff), ct)).ToList();
        return new BoxContext
        {
            BoxPage = page,
            Boxes = boxes,
            Rows = rows,
            Areas = areas,
            CrabsByBox = crabsByBox,
            BoxByCrab = boxByCrab,
            InBoxSinceByCrab = inBoxSince,
            ActiveAlerts = alerts.Where(a => a.Status == AlertStatus.Active).ToList(),
            MoltAlerts = alerts.Where(a => a.IncidentType == AiOpsService.MoltingIncident
                    && a.SourceType == "Box" && a.CreatedAt > cutoff && a.CreatedAt <= now)
                .OrderByDescending(a => a.CreatedAt)
                .ToLookup(a => Guid.TryParse(a.SourceId, out var id) ? id : Guid.Empty),
            MoltPreviews = _currentUser is { IsAuthenticated: true } && _railPreviews != null
                ? _railPreviews.MoltPreviews(_currentUser.UserId) : []
        };
    }

    /// <summary>
    /// Cua đang nuôi → hộp: ưu tiên Crab.BoxId, rồi allocation đang mở (EndTime=null).
    /// Không dùng allocation đã đóng — tránh đếm nhầm cua đã thu hoạch.
    /// </summary>
    private async Task<(
            Dictionary<Guid, List<Crab>> ByBox,
            Dictionary<Guid, Guid> BoxByCrab,
            Dictionary<Guid, DateTime> InBoxSinceByCrab)>
        LoadLiveCrabLocationsAsync(CancellationToken ct, Guid[]? boxIds = null)
    {
        var candidates = boxIds is null
            ? await _uow.Crabs.GetAllAsync(ct)
            : await _uow.Crabs.FindAsync(c => (c.BoxId.HasValue && boxIds.Contains(c.BoxId.Value))
                || ((!c.BoxId.HasValue || c.BoxId == Guid.Empty)
                    && c.BoxAllocations.Any(a => a.EndTime == null && boxIds.Contains(a.BoxId))), ct);
        var crabs = (candidates ?? Enumerable.Empty<Crab>()).Where(IsCrabAlive).ToList();
        var crabIds = crabs.Select(c => c.Id).ToHashSet();
        var allocRepo = _uow.CrabBoxAllocations;
        var openAllocs = (crabIds.Count == 0 || allocRepo is null)
            ? new List<CrabBoxAllocation>()
            : (await allocRepo.FindAsync(
                a => a.EndTime == null && crabIds.Contains(a.CrabId), ct)
              ?? Enumerable.Empty<CrabBoxAllocation>()).ToList();
        var latestOpenByCrab = openAllocs
            .GroupBy(a => a.CrabId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.StartTime).First());
        var allocByCrab = latestOpenByCrab.ToDictionary(kv => kv.Key, kv => kv.Value.BoxId);
        var inBoxSinceByCrab = latestOpenByCrab.ToDictionary(kv => kv.Key, kv => kv.Value.StartTime);

        var boxByCrab = new Dictionary<Guid, Guid>();
        var byBox = new Dictionary<Guid, List<Crab>>();
        foreach (var crab in crabs)
        {
            var boxId = ResolveCurrentBoxId(crab, allocByCrab);
            if (boxId == Guid.Empty) continue;
            boxByCrab[crab.Id] = boxId;
            if (!byBox.TryGetValue(boxId, out var list))
            {
                list = [];
                byBox[boxId] = list;
            }
            list.Add(crab);
        }

        return (byBox, boxByCrab, inBoxSinceByCrab);
    }

    // ─── Paging / mapping ───────────────────────────────────────────────────

    private static PagedResult<TDto> Page<T, TDto>(
        IEnumerable<T> source, int page, int? pageSize, Func<T, TDto> map)
    {
        var list = source.ToList();
        if (pageSize is null or < 1)
        {
            return new PagedResult<TDto>
            {
                Items = list.Select(map),
                TotalCount = list.Count,
                Page = 1,
                PageSize = Math.Max(1, list.Count)
            };
        }

        page = page < 1 ? 1 : page;
        var size = pageSize.Value > 500 ? 500 : pageSize.Value;
        return new PagedResult<TDto>
        {
            Items = list.Skip((page - 1) * size).Take(size).Select(map),
            TotalCount = list.Count,
            Page = page,
            PageSize = size
        };
    }

    private sealed record AreaStats(
        int RowCount,
        int BoxCount,
        int CrabCount,
        int HealthyBoxCount,
        int AlertBoxCount,
        int OccupiedBoxCount = 0,
        int WatchBoxCount = 0,
        int EmptyBoxCount = 0)
    {
        public static AreaStats Empty { get; } = new(0, 0, 0, 0, 0);
    }

    private static void ApplyDimensions(FarmingArea area, decimal? length, decimal? width, decimal? height)
    {
        // A partial edit is valid only if the remaining measurements are already known.
        length ??= area.LengthMeters;
        width ??= area.WidthMeters;
        height ??= area.HeightMeters;
        if (length is null || width is null || height is null)
            throw AppException.BadRequest("Vui lòng nhập đủ chiều dài, chiều rộng và chiều cao của khu.");

        static void Validate(decimal meters, decimal minimum, decimal maximum, string label)
        {
            if (meters < minimum || meters > maximum)
            {
                var culture = System.Globalization.CultureInfo.GetCultureInfo("vi-VN");
                var min = minimum.ToString("0.#", culture);
                var max = maximum.ToString("0.#", culture);
                throw AppException.BadRequest($"{label} của khu phải từ {min} m đến {max} m.");
            }
            if (decimal.Round(meters, 3) != meters)
                throw AppException.BadRequest($"{label} chỉ được có tối đa 3 chữ số thập phân.");
        }
        Validate(length.Value, FarmingArea.MinLengthMeters, FarmingArea.MaxLengthMeters, "Chiều dài");
        Validate(width.Value, FarmingArea.MinWidthMeters, FarmingArea.MaxWidthMeters, "Chiều rộng");
        Validate(height.Value, FarmingArea.MinHeightMeters, FarmingArea.MaxHeightMeters, "Chiều cao");

        area.LengthMeters = length;
        area.WidthMeters = width;
        area.HeightMeters = height;
        area.AreaSquareMeters = decimal.Round(length.Value * width.Value, 2, MidpointRounding.AwayFromZero);
    }

    private static FarmingAreaDto MapArea(FarmingArea a, AreaAdministratorQuery.Person? administrator = null, AreaStats? stats = null)
    {
        stats ??= AreaStats.Empty;
        var addressPath = VietnamAddressCatalog.Find(a.CommuneCode);
        return new(
            a.Id, administrator?.Id ?? Guid.Empty, administrator?.Name, a.Code, a.Name, a.Location, a.Address, a.Region,
            a.AreaSquareMeters, a.EstablishedAt, a.CreatedAt, a.Description, a.AvatarUrl,
            a.Status.ToString(), a.IsActive, stats.RowCount,
            stats.BoxCount, stats.CrabCount, stats.HealthyBoxCount, stats.AlertBoxCount,
            a.MapImageUrl, a.MapX1, a.MapY1, a.MapX2, a.MapY2,
            stats.OccupiedBoxCount, stats.WatchBoxCount, stats.EmptyBoxCount,
            a.UpdatedAt ?? a.CreatedAt, a.Latitude, a.Longitude,
            a.LengthMeters, a.WidthMeters, a.HeightMeters,
            addressPath?.RegionCode, addressPath?.SubRegionCode, addressPath?.ProvinceCode, a.CommuneCode,
            addressPath?.ProvinceName, addressPath?.CommuneName);
    }

    /// <summary>Hộp "Theo dõi": status watch/maintenance nhưng chưa tới mức cảnh báo.</summary>
    private static bool IsWatchBox(Box box)
    {
        var status = box.Status ?? "";
        return status.Equals(BoxStatuses.Watch, StringComparison.OrdinalIgnoreCase)
            || status.Equals(BoxStatuses.Maintenance, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<Dictionary<Guid, AreaStats>> BuildAreaStatsAsync(
        IEnumerable<Guid> areaIds, CancellationToken ct)
    {
        var ids = areaIds.Where(id => id != Guid.Empty).ToHashSet();
        var result = ids.ToDictionary(id => id, _ => AreaStats.Empty);
        if (ids.Count == 0) return result;

        var rows = (await _uow.FarmingRows.GetAllAsync(ct) ?? Enumerable.Empty<FarmingRow>())
            .Where(r => ids.Contains(r.FarmingAreaId))
            .ToList();
        var rowToArea = rows.ToDictionary(r => r.Id, r => r.FarmingAreaId);
        var rowIds = rowToArea.Keys.ToHashSet();

        var boxes = rowIds.Count == 0
            ? new List<Box>()
            : (await _uow.Boxes.GetAllAsync(ct) ?? Enumerable.Empty<Box>())
                .Where(b => rowIds.Contains(b.FarmingRowId))
                .ToList();

        var boxIds = boxes.Select(b => b.Id).ToHashSet();
        var (crabsByBox, _, _) = boxIds.Count == 0
            ? (
                new Dictionary<Guid, List<Crab>>(),
                new Dictionary<Guid, Guid>(),
                new Dictionary<Guid, DateTime>())
            : await LoadLiveCrabLocationsAsync(ct);

        var waterSystems = (await _uow.WaterSystems.GetAllAsync(ct) ?? Enumerable.Empty<WaterSystem>())
            .Where(w => w.FarmingAreaId is Guid aid && ids.Contains(aid))
            .ToList();
        var wsToArea = waterSystems
            .Where(w => w.FarmingAreaId.HasValue)
            .ToDictionary(w => w.Id, w => w.FarmingAreaId!.Value);
        var sensors = wsToArea.Count == 0
            ? new List<Sensor>()
            : (await _uow.Sensors.GetAllAsync(ct) ?? Enumerable.Empty<Sensor>())
                .Where(s => s.WaterSystemId is Guid wid && wsToArea.ContainsKey(wid))
                .ToList();
        var sensorToArea = sensors
            .Where(s => s.WaterSystemId is Guid wid && wsToArea.ContainsKey(wid))
            .ToDictionary(s => s.Id, s => wsToArea[s.WaterSystemId!.Value]);

        var activeAlerts = (await _uow.Alerts.FindAsync(a => a.Status == AlertStatus.Active, ct)).ToList();
        var areaHasWarning = new HashSet<Guid>();
        foreach (var alert in activeAlerts.Where(a => a.Severity >= AlertSeverity.Warning))
        {
            if (alert.SensorId is Guid sid && sensorToArea.TryGetValue(sid, out var aid))
                areaHasWarning.Add(aid);
        }

        foreach (var areaId in ids)
        {
            var areaBoxes = boxes
                .Where(b => rowToArea.TryGetValue(b.FarmingRowId, out var aid) && aid == areaId)
                .ToList();
            var areaBoxIds = areaBoxes.Select(b => b.Id).ToHashSet();
            var crabCount = areaBoxIds.Sum(id =>
                crabsByBox.TryGetValue(id, out var list) ? list.Count : 0);
            var farmWarning = areaHasWarning.Contains(areaId);
            // Bình thường / Theo dõi / Cảnh báo chỉ tính trên hộp ĐANG CÓ CUA;
            // hộp không có cua = Hộp trống → 4 nhóm cộng lại đúng bằng tổng hộp.
            var occupiedList = areaBoxes
                .Where(box => crabsByBox.TryGetValue(box.Id, out var list) && list.Count > 0)
                .ToList();
            var occupiedBoxes = occupiedList.Count;
            var alertBoxes = occupiedList.Count(box => IsAlertBox(box, farmWarning, activeAlerts));
            var watchBoxes = occupiedList.Count(box =>
                !IsAlertBox(box, farmWarning, activeAlerts) && IsWatchBox(box));
            var emptyBoxes = Math.Max(0, areaBoxes.Count - occupiedBoxes);
            var healthy = Math.Max(0, occupiedBoxes - alertBoxes - watchBoxes);
            var rowCount = rows.Count(r => r.FarmingAreaId == areaId);
            result[areaId] = new AreaStats(
                rowCount, areaBoxes.Count, crabCount, healthy, alertBoxes,
                occupiedBoxes, watchBoxes, emptyBoxes);
        }

        return result;
    }

    private static bool IsAlertBox(Box box, bool farmHasWarning, IEnumerable<Alert> alerts)
    {
        var status = box.Status ?? "";
        if (status.Equals(BoxStatuses.Quarantine, StringComparison.OrdinalIgnoreCase))
            return true;
        if (!string.IsNullOrWhiteSpace(box.Code)
            && alerts.Any(a => a.Message.Contains(box.Code, StringComparison.OrdinalIgnoreCase)))
            return true;
        return farmHasWarning && box.IsOccupied;
    }

    private static Guid CurrentBoxId(Crab c) => ResolveCurrentBoxId(c);

    private async Task EnsureCrabAreaAsync(Crab crab, CancellationToken ct)
    {
        var scope = await ScopeAreaIdsAsync(ct);
        if (scope is null) return;
        if (crab.BoxId is Guid boxId)
        {
            var box = await _uow.Boxes.GetByIdAsync(boxId, ct)
                ?? throw AppException.NotFound("Box");
            await EnsureAreaAsync(await AreaIdOfBoxAsync(box, ct), manage: false, ct);
            return;
        }
        var latest = (await _uow.CrabBoxAllocations.FindAsync(
                allocation => allocation.CrabId == crab.Id, ct))
            .OrderByDescending(allocation => allocation.StartTime)
            .FirstOrDefault();
        if (latest is not null)
        {
            var box = await _uow.Boxes.GetByIdAsync(latest.BoxId, ct)
                ?? throw AppException.NotFound("Box");
            await EnsureAreaAsync(await AreaIdOfBoxAsync(box, ct), manage: false, ct);
            return;
        }
        var lotAreas = await _uow.CrabLotAreas.FindAsync(
            link => link.CrabLotId == crab.CrabLotId, ct);
        var areaIds = lotAreas.Select(link => link.FarmingAreaId).Distinct().ToArray();
        if (areaIds.Length == 0 || areaIds.Any(areaId => !scope.Contains(areaId)))
            throw AppException.Forbidden(
                "Không xác định được một khu duy nhất trong phạm vi được phân công cho cua này.");
    }

    private static Guid ResolveCurrentBoxId(
        Crab c, IReadOnlyDictionary<Guid, Guid>? openAllocByCrab = null)
    {
        if (c.BoxId is Guid snap && snap != Guid.Empty)
            return snap;
        if (openAllocByCrab is not null
            && openAllocByCrab.TryGetValue(c.Id, out var fromDb)
            && fromDb != Guid.Empty)
            return fromDb;
        return c.BoxAllocations
            .Where(a => a.EndTime is null)
            .OrderByDescending(a => a.StartTime)
            .FirstOrDefault()?.BoxId ?? Guid.Empty;
    }

    /// <summary>Hộp hiện tại, hoặc hộp cuối (allocation đã đóng) để lọc khu.</summary>
    private static Guid LastKnownBoxId(Crab c, BoxContext? ctx = null)
    {
        var current = ResolveCurrentBoxId(c);
        if (current != Guid.Empty) return current;
        if (ctx is not null && ctx.BoxByCrab.TryGetValue(c.Id, out var live) && live != Guid.Empty)
            return live;
        return c.BoxAllocations
            .OrderByDescending(a => a.StartTime)
            .FirstOrDefault()?.BoxId ?? Guid.Empty;
    }

    private async Task<string> PeekNextFarmCodeAsync(CancellationToken ct)
    {
        var all = await _uow.FarmingAreas.GetAllAsync(ct);
        return FormatAreaCode(MaxAreaCodeNumber(all) + 1);
    }

    private async Task<string> AllocateAreaCodeAsync(CancellationToken ct)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var code = await PeekNextFarmCodeAsync(ct);
            if (!await _uow.FarmingAreas.AnyAsync(a => a.Code == code, ct))
                return code;
        }

        throw AppException.Conflict("Could not allocate a unique area code. Retry.");
    }

    private static int MaxAreaCodeNumber(IEnumerable<FarmingArea> areas)
    {
        var max = 0;
        foreach (var area in areas)
        {
            var n = ParseAreaCodeNumber(area.Code);
            if (n > max) max = n;
        }
        return max;
    }

    /// <summary>AREA-A01 → 1, AREA-A99 → 99, AREA-B01 → 100. Also accepts AREA-001 / FARM-001.</summary>
    private static int ParseAreaCodeNumber(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return 0;
        var letter = AreaLetterCodeRegex.Match(code);
        if (letter.Success
            && int.TryParse(letter.Groups[2].Value, out var num)
            && num is >= 1 and <= 99)
        {
            var letterIndex = char.ToUpperInvariant(letter.Groups[1].Value[0]) - 'A';
            return letterIndex * 99 + num;
        }

        var numeric = AreaNumericCodeRegex.Match(code);
        if (numeric.Success && int.TryParse(numeric.Groups[1].Value, out var n))
            return n;

        if (code.StartsWith("FARM-", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(code.AsSpan(5), out var farmN))
            return farmN;

        return 0;
    }

    /// <summary>1 → AREA-A01, 99 → AREA-A99, 100 → AREA-B01.</summary>
    private static string FormatAreaCode(int n) => FormatLetterCode("AREA", n);

    private static string FormatLetterCode(string prefix, int n)
    {
        if (n < 1) n = 1;
        var letterIndex = (n - 1) / 99;
        var num = (n - 1) % 99 + 1;
        var letter = (char)('A' + letterIndex);
        return $"{prefix}-{letter}{num.ToString("D2")}";
    }

    private async Task<string> PeekNextRowCodeAsync(CancellationToken ct)
    {
        var all = await _uow.FarmingRows.GetAllAsync(ct);
        return FormatLetterCode("DAY", MaxRowCodeNumber(all) + 1);
    }

    private async Task<string> AllocateRowCodeAsync(CancellationToken ct)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var code = await PeekNextRowCodeAsync(ct);
            if (!await _uow.FarmingRows.AnyAsync(r => r.Code == code, ct))
                return code;
        }

        throw AppException.Conflict("Could not allocate a unique row code. Retry.");
    }

    private static int MaxRowCodeNumber(IEnumerable<FarmingRow> rows)
    {
        var max = 0;
        foreach (var row in rows)
        {
            var n = ParseLetterCodeNumber(row.Code, "DAY");
            if (n > max) max = n;
        }
        return max;
    }

    private static int ParseLetterCodeNumber(string? code, string prefix)
    {
        if (string.IsNullOrWhiteSpace(code)) return 0;
        var expected = prefix + "-";
        if (!code.StartsWith(expected, StringComparison.OrdinalIgnoreCase) || code.Length < expected.Length + 3)
            return 0;
        var tail = code[expected.Length..];
        if (tail.Length == 3 && char.IsLetter(tail[0]) && int.TryParse(tail[1..], out var num) && num is >= 1 and <= 99)
        {
            var letterIndex = char.ToUpperInvariant(tail[0]) - 'A';
            return letterIndex * 99 + num;
        }
        if (int.TryParse(tail, out var n))
            return n;
        return 0;
    }

    private static FarmStatus ParseFarmStatus(string? raw, FarmStatus fallback = FarmStatus.Active)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return fallback;
        return raw.Trim().ToLowerInvariant() switch
        {
            "active" => FarmStatus.Active,
            "suspended" => FarmStatus.Suspended,
            "closed" or "inactive" or "disabled" => FarmStatus.Closed,
            _ => throw AppException.BadRequest("Status must be Active | Suspended | Closed.")
        };
    }

    private static void ApplyStatus(FarmingArea area, FarmStatus status)
    {
        area.Status = status;
        area.IsActive = status == FarmStatus.Active;
    }

    private static void ApplyStatus(FarmingRow row, FarmStatus status)
    {
        row.Status = status;
        row.IsActive = status == FarmStatus.Active;
    }

    private static string? NormalizeOptional(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static double? NormalizeCoord(double? value, double min, double max, string name)
    {
        if (value is null) return null;
        if (double.IsNaN(value.Value) || value < min || value > max)
            throw AppException.BadRequest($"{name} must be between {min} and {max}.");
        return value;
    }

    private static DateTime? NormalizeDate(DateTime? value)
    {
        if (value is null) return null;
        var dt = value.Value;
        if (dt.Kind == DateTimeKind.Unspecified)
            dt = DateTime.SpecifyKind(dt, DateTimeKind.Utc);
        return dt.ToUniversalTime();
    }

    private static FarmingRowDto MapRow(FarmingRow r, FarmingArea? area, AreaStats? stats = null)
    {
        stats ??= AreaStats.Empty;
        var frame = RowFrame.FromCounts(r.TierCount, r.ColumnCount);
        return new(
            r.Id, r.FarmingAreaId, area?.Name, area?.Location,
            r.Code, r.Name, r.Location, r.Description,
            r.Capacity, r.SortOrder, r.Status.ToString(), r.IsActive,
            stats.BoxCount, stats.CrabCount, stats.HealthyBoxCount, stats.AlertBoxCount,
            r.MapX, r.MapY,
            stats.OccupiedBoxCount, stats.WatchBoxCount, stats.EmptyBoxCount,
            r.UpdatedAt ?? r.CreatedAt,
            r.CreatedAt, r.TierCount, r.ColumnCount,
            frame?.Length, frame?.Width, frame?.Height);
    }

    private async Task<Dictionary<Guid, AreaStats>> BuildRowStatsAsync(
        IEnumerable<Guid> rowIds, CancellationToken ct)
    {
        var ids = rowIds.Where(id => id != Guid.Empty).ToHashSet();
        var result = ids.ToDictionary(id => id, _ => AreaStats.Empty);
        if (ids.Count == 0) return result;

        var boxes = (await _uow.Boxes.FindAsync(b => ids.Contains(b.FarmingRowId), ct)).ToList();
        var boxIds = boxes.Select(b => b.Id).ToHashSet();
        var (crabsByBox, _, _) = boxIds.Count == 0
            ? (
                new Dictionary<Guid, List<Crab>>(),
                new Dictionary<Guid, Guid>(),
                new Dictionary<Guid, DateTime>())
            : await LoadLiveCrabLocationsAsync(ct, boxIds.ToArray());
        var activeAlerts = (await _uow.Alerts.FindAsync(a => a.Status == AlertStatus.Active, ct)).ToList();

        foreach (var rowId in ids)
        {
            var rowBoxes = boxes.Where(b => b.FarmingRowId == rowId).ToList();
            var rowBoxIds = rowBoxes.Select(b => b.Id).ToHashSet();
            var crabCount = rowBoxIds.Sum(id =>
                crabsByBox.TryGetValue(id, out var list) ? list.Count : 0);
            var occupiedList = rowBoxes
                .Where(box => crabsByBox.TryGetValue(box.Id, out var list) && list.Count > 0)
                .ToList();
            var alertBoxes = occupiedList.Count(box => IsAlertBox(box, false, activeAlerts));
            var watchBoxes = occupiedList.Count(box =>
                !IsAlertBox(box, false, activeAlerts) && IsWatchBox(box));
            var healthy = Math.Max(0, occupiedList.Count - alertBoxes - watchBoxes);
            result[rowId] = new AreaStats(
                0, rowBoxes.Count, crabCount, healthy, alertBoxes,
                occupiedList.Count, watchBoxes, Math.Max(0, rowBoxes.Count - occupiedList.Count));
        }

        return result;
    }

    private static BoxDto MapBox(Box b, BoxContext ctx)
    {
        ctx.Rows.TryGetValue(b.FarmingRowId, out var row);
        FarmingArea? area = null;
        if (row is not null)
            ctx.Areas.TryGetValue(row.FarmingAreaId, out area);

        var crab = PrimaryCrab(ctx, b.Id);
        var crabCount = ctx.CrabsByBox.TryGetValue(b.Id, out var live)
            ? live.Count(IsCrabAlive)
            : 0;
        var occupied = crabCount > 0;
        var condition = MapCrabCondition(crab, occupied);
        var alerts = CountBoxAlerts(b, ctx.ActiveAlerts);
        var status = occupied || KeepBoxStatusWhenEmpty(b.Status)
            ? b.Status
            : BoxStatuses.Empty;

        DateTime? crabInBoxSince = null;
        DateTime? aiUpdatedAt = null;
        DateTime? emptySince = null;
        if (occupied && crab is not null)
        {
            if (ctx.InBoxSinceByCrab.TryGetValue(crab.Id, out var since))
                crabInBoxSince = since;
            else
                crabInBoxSince = crab.UpdatedAt ?? crab.CreatedAt;
            aiUpdatedAt = crab.UpdatedAt ?? crab.CreatedAt;
        }
        else
        {
            emptySince = b.UpdatedAt ?? b.CreatedAt;
        }

        return new BoxDto(
            b.Id,
            b.FarmingRowId,
            row?.FarmingAreaId ?? Guid.Empty,
            row?.Name,
            area?.Name,
            b.Code,
            status,
            occupied,
            BuildBoxDisplayName(b, area),
            area?.Code,
            row?.Code,
            crab?.Id,
            !string.IsNullOrWhiteSpace(crab?.Code) ? crab.Code : crab?.Tag,
            crab?.MoltingStage,
            crab?.Status.ToString(),
            condition,
            alerts,
            BuildAiSummary(occupied, condition, alerts),
            crabCount,
            crabInBoxSince,
            aiUpdatedAt,
            emptySince,
            b.MapX,
            b.MapY,
            b.TierNumber,
            b.ColumnNumber,
            crabCount == 1 && crab != null && ctx.HasMoltAlert(b, crab, row?.FarmingAreaId),
            b.UpdatedAt ?? b.CreatedAt);
    }

    private static bool BoxMatchesSearch(Box box, BoxContext ctx, string query)
    {
        if (box.Code.Contains(query, StringComparison.OrdinalIgnoreCase))
            return true;

        ctx.Rows.TryGetValue(box.FarmingRowId, out var row);
        FarmingArea? area = null;
        if (row is not null)
            ctx.Areas.TryGetValue(row.FarmingAreaId, out area);

        if (BuildBoxDisplayName(box, area).Contains(query, StringComparison.OrdinalIgnoreCase))
            return true;

        var crab = PrimaryCrab(ctx, box.Id);
        if (crab is null) return false;
        return (!string.IsNullOrWhiteSpace(crab.Tag)
                && crab.Tag.Contains(query, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(crab.Code)
                && crab.Code.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    private static Crab? PrimaryCrab(BoxContext ctx, Guid boxId)
    {
        if (!ctx.CrabsByBox.TryGetValue(boxId, out var crabs) || crabs.Count == 0)
            return null;
        return crabs.Where(IsCrabAlive).OrderByDescending(c => c.CreatedAt).FirstOrDefault();
    }

    private static bool KeepBoxStatusWhenEmpty(string? status)
        => string.Equals(status, BoxStatuses.Maintenance, StringComparison.OrdinalIgnoreCase)
           || string.Equals(status, BoxStatuses.Watch, StringComparison.OrdinalIgnoreCase);

    private async Task ReleaseCrabFromBoxAsync(Crab crab, string reason, CancellationToken ct)
    {
        var boxId = CurrentBoxId(crab);
        crab.BoxId = null;
        _uow.Crabs.Update(crab);

        var open = await _uow.CrabBoxAllocations.FindAsync(
            a => a.CrabId == crab.Id && a.EndTime == null, ct);
        foreach (var alloc in open)
        {
            alloc.EndTime = DateTime.UtcNow;
            if (!string.IsNullOrWhiteSpace(reason))
            {
                alloc.Notes = string.IsNullOrWhiteSpace(alloc.Notes)
                    ? reason
                    : alloc.Notes + " | " + reason;
            }
            _uow.CrabBoxAllocations.Update(alloc);
        }

        if (boxId == Guid.Empty)
            return;

        var stillLive = (await _uow.Crabs.FindAsync(
                c => c.BoxId == boxId
                     && c.Id != crab.Id
                     && (c.Status == CrabStatus.Alive
                         || c.Status == CrabStatus.Molting
                         || c.Status == CrabStatus.Quarantined),
                ct))
            .Any();
        if (stillLive || await _uow.CrabBoxAllocations.AnyAsync(a =>
                a.BoxId == boxId && a.CrabId != crab.Id && a.EndTime == null, ct))
            return;

        var box = await _uow.Boxes.GetByIdAsync(boxId, ct);
        if (box is null)
            return;

        var oldBoxStatus = box.Status;
        var oldOccupied = box.IsOccupied;
        box.IsOccupied = false;
        box.Status = BoxStatuses.Empty;
        _uow.Boxes.Update(box);

        if (!string.Equals(oldBoxStatus, BoxStatuses.Empty, StringComparison.OrdinalIgnoreCase)
            || oldOccupied)
        {
            await _uow.BoxStatusHistories.AddAsync(new BoxStatusHistory
            {
                BoxId = box.Id,
                OldStatus = oldBoxStatus,
                NewStatus = BoxStatuses.Empty,
                OldIsOccupied = oldOccupied,
                NewIsOccupied = false,
                ChangedAt = DateTime.UtcNow,
                Reason = reason,
                ChangedByUserId = (await _areas.CurrentUserAsync(ct))?.Id
            }, ct);
        }
    }

    private static string BuildBoxDisplayName(Box box, FarmingArea? area)
    {
        var letter = AreaLetter(area);
        var n = ParseTrailingNumber(box.Code);
        return n > 0 ? $"Hộp {letter}-{n:D3}" : $"Hộp {box.Code}";
    }

    private static string AreaLetter(FarmingArea? area)
    {
        var code = area?.Code ?? "";
        var dash = code.IndexOf('-');
        if (dash >= 0 && dash + 1 < code.Length && char.IsLetter(code[dash + 1]))
            return char.ToUpperInvariant(code[dash + 1]).ToString();

        var name = area?.Name ?? "";
        var ch = name.FirstOrDefault(char.IsLetter);
        return ch == default ? "X" : char.ToUpperInvariant(ch).ToString();
    }

    private static int ParseTrailingNumber(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return 0;
        var i = code.Length - 1;
        while (i >= 0 && char.IsDigit(code[i])) i--;
        return int.TryParse(code[(i + 1)..], out var n) ? n : 0;
    }

    private static string MapCrabCondition(Crab? crab, bool occupied)
    {
        if (crab is null)
            return occupied ? "normal" : "empty";
        // Tình trạng phiếu (Condition), không đè lột mềm từ MoltingStage.
        return CrabConditions.ToApi(crab.Condition);
    }

    private static int CountBoxAlerts(Box box, IEnumerable<Alert> alerts)
    {
        var list = alerts.ToList();
        if (list.Count == 0)
            return IsAlertBox(box, false, list) ? 1 : 0;

        var mentioning = 0;
        if (!string.IsNullOrWhiteSpace(box.Code))
        {
            mentioning = list.Count(a =>
                !string.IsNullOrWhiteSpace(a.Message) &&
                a.Message.Contains(box.Code, StringComparison.OrdinalIgnoreCase));
        }

        if (mentioning > 0) return mentioning;
        return IsAlertBox(box, false, list) ? 1 : 0;
    }

    private static string? BuildAiSummary(bool occupied, string condition, int alertCount)
    {
        if (!occupied && condition == "empty")
            return null;
        if (alertCount > 0)
            return "Cần kiểm tra cảnh báo";
        return condition switch
        {
            "molting" => "Đang lột xác — theo dõi softshell",
            "softshell" => "Cua lột mềm — cửa sổ thu hoạch",
            "premolt" => "Sắp lột — tăng theo dõi",
            "problem" => "AI phát hiện bất thường",
            _ => "Không phát hiện bất thường"
        };
    }

    private static bool IsCrabAlive(Crab c) =>
    c.Status == CrabStatus.Alive
    || c.Status == CrabStatus.Molting
    || c.Status == CrabStatus.Quarantined
    || c.Status == CrabStatus.PendingDeath;

    private static Guid GetCrabBoxId(Crab c) => ResolveCurrentBoxId(c);

    private static CrabDto MapCrab(
        Crab c, BoxContext ctx, CrabLot? lot = null, CrabAiAnalysis? latestAi = null,
        bool includeStockingLocation = false)
    {
        var boxId = ResolveCurrentBoxId(c);
        if (boxId == Guid.Empty && ctx.BoxByCrab.TryGetValue(c.Id, out var liveBox))
            boxId = liveBox;
        var hasCurrentBox = boxId != Guid.Empty;
        var initialBoxId = includeStockingLocation
            ? c.BoxAllocations.OrderBy(a => a.StartTime).ThenBy(a => a.Id).FirstOrDefault()?.BoxId
            : null;
        if (boxId == Guid.Empty && !IsCrabAlive(c))
            boxId = LastKnownBoxId(c, ctx);

        var box = ctx.Boxes.FirstOrDefault(x => x.Id == boxId);
        FarmingRow? row = null;
        FarmingArea? area = null;
        if (box is not null)
            ctx.Rows.TryGetValue(box.FarmingRowId, out row);
        if (row is not null)
            ctx.Areas.TryGetValue(row.FarmingAreaId, out area);

        // MoltingStage: lấy từ MoltingRecords gần nhất
        var lastMolt = c.MoltingRecords
            .OrderByDescending(m => m.MoltTime)
            .FirstOrDefault();

        // IsAlive: dùng Status enum
        var isAlive = c.Status == CrabStatus.Alive
            || c.Status == CrabStatus.Molting
            || c.Status == CrabStatus.Quarantined;

        return new CrabDto(
            c.Id,
            boxId,
            box?.Code,
            box?.FarmingRowId ?? Guid.Empty,
            row?.FarmingAreaId ?? Guid.Empty,
            c.CrabLotId,
            string.IsNullOrWhiteSpace(c.Tag) ? c.Code : c.Tag,
            c.WeightGram,
            string.IsNullOrWhiteSpace(c.MoltingStage) ? lastMolt?.Result : c.MoltingStage,
            isAlive,
            c.MoltedAt,
            c.StockedAt,
            JsonStringList.Parse(c.ImageUrlsJson),
            c.Code,
            c.QrCode,
            c.CrabType,
            c.Gender.ToString(),
            c.InitialWeightGram,
            c.CarapaceWidthMm,
            c.InitialCondition,
            c.Notes,
            CrabConditions.ToApi(c.Condition),
            c.Status.ToString(),
            c.AiPrediction,
            c.AiConfidence,
            CarapaceLengthMm: c.CarapaceLengthMm,
            RowName: row?.Name,
            RowCode: row?.Code,
            MoltingStartedAt: c.Status == CrabStatus.Molting ? c.MoltingStartedAt : null,
            AreaName: area?.Name,
            AreaCode: area?.Code,
            LotCode: lot?.LotCode,
            LotName: lot?.Name,
            ImportDate: lot?.ImportDate,
            AiAnalyzedAt: latestAi?.AnalyzedAt,
            AiRecommendation: FirstNonEmpty(
                latestAi?.AnomalyNote,
                RecommendFromPrediction(c.AiPrediction ?? latestAi?.Prediction)),
            AvatarUrl: JsonStringList.Parse(c.ImageUrlsJson).FirstOrDefault(),
            // đếm cua đã lột thành công
            MoltCount: c.MoltingRecords.Count(m =>
                !m.IsVoided && string.Equals(m.Result, "success", StringComparison.OrdinalIgnoreCase)),
            InitialBoxCode: ctx.Boxes.FirstOrDefault(b => b.Id == initialBoxId)?.Code,
            HasCurrentBox: includeStockingLocation ? hasCurrentBox : null);
    }

    private async Task<IReadOnlyList<CrabTimelineEventDto>> BuildCrabTimelineAsync(
        Crab crab, CrabLot? lot, IReadOnlyList<CrabAiAnalysis> analyses, CancellationToken ct)
    {
        var events = new List<CrabTimelineEventDto>();
        var importAt = lot?.ImportDate ?? crab.StockedAt;
        events.Add(new CrabTimelineEventDto(
            importAt, "stocked", "Nhập hệ thống",
            string.IsNullOrWhiteSpace(lot?.LotCode) ? null : lot!.LotCode));

        var statuses = (await _uow.CrabStatusHistories.FindAsync(h => h.CrabId == crab.Id, ct)).ToList();
        foreach (var h in statuses)
        {
            events.Add(new CrabTimelineEventDto(
                h.ChangedAt, "condition",
                ConditionTimelineTitle(h.NewCondition, h.NewStatus),
                h.Reason));
        }

        foreach (var a in analyses)
        {
            events.Add(new CrabTimelineEventDto(
                a.AnalyzedAt, "ai",
                string.IsNullOrWhiteSpace(a.Prediction) ? "AI phân tích" : $"AI: {a.Prediction}",
                a.AnomalyNote));
        }

        var molts = (await _uow.MoltingRecords.FindAsync(m => m.CrabId == crab.Id, ct)).ToList();
        foreach (var m in molts)
        {
            var ok = string.Equals(m.Result, "success", StringComparison.OrdinalIgnoreCase);
            events.Add(new CrabTimelineEventDto(
                m.MoltTime, "molt",
                ok ? "Đã lột thành công" : $"Lột xác: {m.Result}",
                m.Notes));
        }

        var harvests = (await _uow.CrabHarvestHistories.FindAsync(h => h.CrabId == crab.Id, ct)).ToList();
        foreach (var h in harvests)
        {
            events.Add(new CrabTimelineEventDto(
                h.HarvestedAt, "harvest", "Thu hoạch",
                h.Grade ?? h.Notes));
        }

        var deaths = (await _uow.CrabMortalityRecords.FindAsync(h => h.CrabId == crab.Id, ct)).ToList();
        foreach (var d in deaths)
        {
            events.Add(new CrabTimelineEventDto(
                d.MortalityDate, "mortality", "Ghi nhận chết",
                d.Notes ?? d.Cause.ToString()));
        }

        // Phiếu cho ăn ghi theo cua (FarmOperations.CrabIdsJson — tham chiếu mềm).
        var crabKey = crab.Id.ToString();
        var feedings = (await _uow.FarmOperations.FindAsync(
                o => o.CrabIdsJson.Contains(crabKey), ct))
            .OrderBy(o => o.Timestamp)
            .ToList();
        foreach (var f in feedings)
        {
            var title = string.IsNullOrWhiteSpace(f.Appetite)
                ? "Phiếu chăm sóc"
                : $"Cho ăn — {AppetiteVi(f.Appetite)}";
            events.Add(new CrabTimelineEventDto(
                f.Timestamp, "feeding", title, f.Notes));
        }

        return events.OrderBy(e => e.At).ToList();
    }

    private static string AppetiteVi(string? appetite) => (appetite ?? "").Trim().ToLowerInvariant() switch
    {
        "many" => "ăn nhiều",
        "little" => "ăn ít",
        "none" => "không ăn",
        _ => "chưa ghi"
    };

    private static IReadOnlyList<CrabProfileAlertDto> BuildCrabProfileAlerts(
        Crab crab, CrabAiAnalysis? latestAi, IReadOnlyList<CrabTimelineEventDto> timeline)
    {
        var alerts = new List<CrabProfileAlertDto>();
        if (crab.Condition == CrabCondition.Problem)
        {
            alerts.Add(new CrabProfileAlertDto(
                crab.UpdatedAt ?? crab.CreatedAt, "Cua có vấn đề", crab.Notes, "warning"));
        }
        if (latestAi is not null)
        {
            var activity = latestAi.ActivityLevel ?? "";
            if (activity.Contains("low", StringComparison.OrdinalIgnoreCase)
                || activity.Contains("thấp", StringComparison.OrdinalIgnoreCase))
            {
                alerts.Add(new CrabProfileAlertDto(
                    latestAi.AnalyzedAt, "Hoạt động thấp", latestAi.ActivityLevel, "warning"));
            }
            if (!string.IsNullOrWhiteSpace(latestAi.AnomalyNote))
            {
                alerts.Add(new CrabProfileAlertDto(
                    latestAi.AnalyzedAt, "AI phát hiện vấn đề", latestAi.AnomalyNote, "warning"));
            }
        }
        if (crab.Status == CrabStatus.Dead)
        {
            alerts.Add(new CrabProfileAlertDto(
                crab.UpdatedAt ?? crab.CreatedAt, "Cua đã chết", null, "critical"));
        }
        foreach (var e in timeline.Where(t => t.Kind == "molt" && t.Title.Contains("Lột xác:")))
            alerts.Add(new CrabProfileAlertDto(e.At, e.Title, e.Detail, "warning"));
        return alerts.OrderByDescending(a => a.At).ToList();
    }

    private static string ConditionTimelineTitle(CrabCondition condition, CrabStatus status)
    {
        if (status == CrabStatus.Harvested) return "Thu hoạch";
        if (status == CrabStatus.Sold) return "Đã bán";
        if (status == CrabStatus.Dead) return "Đã chết";
        if (status == CrabStatus.Missing) return "Thất lạc";
        return condition switch
        {
            CrabCondition.Normal => "Bình thường",
            CrabCondition.Premolt => "AI phát hiện sắp lột",
            CrabCondition.Molting => "Phát hiện đang lột",
            CrabCondition.Softshell => "Đã lột — cua mềm",
            CrabCondition.Problem => "Có vấn đề",
            CrabCondition.Weak => "Cua yếu",
            CrabCondition.Dead => "Đã chết",
            CrabCondition.Harvested => "Thu hoạch",
            _ => condition.ToString()
        };
    }

    private static string? RecommendFromPrediction(string? prediction)
    {
        var p = (prediction ?? "").Trim().ToLowerInvariant();
        if (p.Contains("premolt") || p.Contains("sắp lột"))
            return "Theo dõi cua trong 6 giờ tới";
        if (p.Contains("molting") || p.Contains("đang lột"))
            return "Tăng theo dõi softshell, hạn chế tác động";
        if (p.Contains("soft"))
            return "Cửa sổ thu hoạch — kiểm tra mai mềm";
        if (p.Contains("problem") || p.Contains("vấn đề") || p.Contains("dead"))
            return "Kiểm tra hộp và môi trường ngay";
        if (p.Contains("low") || p.Contains("thấp"))
            return "Hoạt động thấp — kiểm tra camera hộp";
        return null;
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var v in values)
        {
            if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
        }
        return null;
    }

    private Task<CrabLot> EnsureLotCapacityAsync(
            Guid lotId,
            int adding,
            CancellationToken ct)
        {
            return CrabLotRegistrationGuard.EnsureCanRegisterAsync(
                _uow,
                lotId,
                adding,
                ct);
        }

    private static bool IsBoxUnusable(string? status) => CrabRegistrationRules.IsBoxUnusable(status);

    private async Task<Crab> PersistNewCrabAsync(
        CreateCrabRequest req, Box box, bool autoAssign, CancellationToken ct, string? forcedCode = null)
    {
        var code = string.IsNullOrWhiteSpace(forcedCode)
            ? await AllocateCrabCodeAsync(ct)
            : forcedCode.Trim();
        var condition = string.IsNullOrWhiteSpace(req.Condition)
            ? CrabConditions.FromMoltingAndStatus(req.MoltingStage, CrabStatus.Alive)
            : CrabConditions.Parse(req.Condition);
        var status = CrabConditions.ToLifecycle(condition);
        if (status is not (CrabStatus.Alive or CrabStatus.Molting))
            throw AppException.BadRequest("Chỉ đăng ký cua sống hoặc đang lột.");
        var initialWeight = req.InitialWeightGram ?? req.WeightGram;

        var crab = new Crab
        {
            BoxId = box.Id,
            CrabLotId = req.CrabLotId,
            Code = code,
            QrCode = $"QR-{code}",
            Tag = string.IsNullOrWhiteSpace(req.Tag) ? code : req.Tag.Trim(),
            CrabType = string.IsNullOrWhiteSpace(req.CrabType) ? null : req.CrabType.Trim(),
            Gender = CrabConditions.ParseGender(req.Gender),
            WeightGram = req.WeightGram,
            InitialWeightGram = initialWeight,
            CarapaceWidthMm = req.CarapaceWidthMm,
            CarapaceLengthMm = req.CarapaceLengthMm,
            InitialCondition = string.IsNullOrWhiteSpace(req.InitialCondition)
                ? "Khỏe mạnh"
                : req.InitialCondition.Trim(),
            Notes = string.IsNullOrWhiteSpace(req.Notes) ? null : req.Notes.Trim(),
            MoltingStage = req.MoltingStage ?? "hard-shell",
            StockedAt = req.StockedAt ?? DateTime.UtcNow,
            Status = status,
            Condition = condition,
            ImageUrlsJson = JsonStringList.Serialize(req.ImageUrls)
        };
        await MediaReferenceGuard.BindCrabAsync(_uow, _areas, crab, JsonStringList.Parse(crab.ImageUrlsJson), ct);
        await _uow.Crabs.AddAsync(crab, ct);

        await CrabRegistrationRules.AddInitialHistoryAsync(_uow, _areas, crab,
            autoAssign ? "AUTO_ASSIGN" : "MANUAL_ASSIGN", ct);

        await _uow.QrCodes.AddAsync(new QrCode
        {
            Code = crab.QrCode!,
            EntityType = "crab",
            CrabId = crab.Id,
            BoxId = box.Id,
            IsActive = true,
            Payload =
                $"{{\"type\":\"crab\",\"crabId\":\"{crab.Id}\",\"crabCode\":\"{code}\",\"crabsense\":\"CRABSENSE:CRAB:{code}\"}}"
        }, ct);

        await _uow.CrabBoxAllocations.AddAsync(new CrabBoxAllocation
        {
            CrabId = crab.Id,
            BoxId = box.Id,
            StartTime = DateTime.UtcNow,
            Notes = autoAssign ? "Auto-assigned empty box" : "Initial placement"
        }, ct);

        box.IsOccupied = true;
        if (string.IsNullOrWhiteSpace(box.Status) || box.Status == "empty")
            box.Status = "active";
        _uow.Boxes.Update(box);
        return crab;
    }

    private async Task<string> AllocateCrabCodeAsync(CancellationToken ct)
        => await CrabCodeAllocator.AllocateAsync(_uow, ct);
}

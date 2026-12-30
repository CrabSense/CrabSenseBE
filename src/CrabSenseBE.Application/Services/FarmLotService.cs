using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.DTOs.Media;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

/// <summary>Phiếu nhập lô cua. Số cua đã thả (PlacedCount) tách khỏi Quantity khai báo.</summary>
public partial class FarmLotService : IFarmLotService
{
    private readonly IUnitOfWork _uow;
    private readonly IPublicImageStorage _images;
    private readonly IInboundMediaStorage? _inbound;
    private readonly FarmAreaScope _areas;

    public FarmLotService(IUnitOfWork uow, IPublicImageStorage images, ICurrentUserService? currentUser,
        IInboundMediaStorage? inbound = null)
    {
        _uow = uow;
        _images = images;
        _inbound = inbound;
        _areas = new FarmAreaScope(uow, currentUser);
    }


public Task<ApiResponse<IEnumerable<CrabLotDto>>> GetLotsAsync(
    CancellationToken ct = default)
{
    // This is a read-only, scoped list operation. Running it inside a
    // serializable transaction causes the request to hold unnecessary locks
    // while registration progress is assembled for each lot. Farm Staff's
    // mobile client times out at 30 seconds when those locks are contended.
    // Mutation endpoints keep their serializable transaction boundaries.
    return GetLotsCoreAsync(ct);
}

private async Task<ApiResponse<IEnumerable<CrabLotDto>>>
    GetLotsCoreAsync(
        CancellationToken ct)
{
    var lots =
        (await _uow.CrabLots.GetAllAsync(ct))
        .ToList();

    var links = await LoadLinksAsync(ct);

    var scope = await _areas.AreaIdsAsync(ct);

    if (scope is not null)
    {
        lots = lots
            .Where(lot =>
                LinksOverlap(
                    links,
                    lot.Id,
                    scope))
            .ToList();
    }

    var placed =
        await LoadPlacedCountsAsync(
            scope,
            ct);

    var result =
        new List<CrabLotDto>(lots.Count);

    var inspectionCounts = await LoadInspectionCountsAsync(lots.Select(lot => lot.Id).ToArray(), links, ct);

    foreach (var lot in lots
        .OrderByDescending(l => l.ImportDate))
    {
        ct.ThrowIfCancellationRequested();

        var response =
            MapLot(
                lot,
                placed,
                links,
                scope);

        response =
            await PopulateRegistrationProgressAsync(
                lot,
                response,
                links,
                ct);

        result.Add(ApplyInspectionCounts(response, inspectionCounts));
    }

    return ApiResponse<IEnumerable<CrabLotDto>>
        .Ok(result);
}



public Task<ApiResponse<CrabLotDto>> GetLotByIdAsync(
    Guid id,
    CancellationToken ct = default)
{
    return _uow.ExecuteSerializableAsync(
        transactionCt =>
            GetLotByIdCoreAsync(
                id,
                transactionCt),
        ct);
}

private async Task<ApiResponse<CrabLotDto>>
    GetLotByIdCoreAsync(
        Guid id,
        CancellationToken ct)
{
    var lot =
        await _uow.CrabLots.GetByIdAsync(
            id,
            ct)
        ?? throw AppException.NotFound("CrabLot");

    var links =
        await LoadLinksAsync(ct);

    var scope =
        await EnsureLotReadAsync(
            links,
            lot.Id,
            ct);

    var placed =
        await LoadPlacedCountsAsync(
            scope,
            ct);

    var response =
        MapLot(
            lot,
            placed,
            links,
            scope);

    response =
        await PopulateRegistrationProgressAsync(
            lot,
            response,
            links,
            ct);

    if (!response.IsPartialScope)
        response = ApplyInspectionCounts(response, await LoadInspectionCountsAsync([lot.Id], links, ct));

    return ApiResponse<CrabLotDto>.Ok(response);
}


    private async Task<Dictionary<Guid, (long Received, long Dead)>> LoadInspectionCountsAsync(
        Guid[] lotIds, IReadOnlyDictionary<Guid, List<Guid>> links, CancellationToken ct)
    {
        var result = new Dictionary<Guid, (long Received, long Dead)>();
        if (lotIds.Length == 0) return result;

        if (_uow.CrabLotAreaInspections is { } areaRepository)
        {
            var rows = await areaRepository.FindAsync(row => lotIds.Contains(row.CrabLotId), ct);
            foreach (var group in rows.GroupBy(row => row.CrabLotId))
            {
                if (!links.TryGetValue(group.Key, out var areas) ||
                    !areas.ToHashSet().SetEquals(group.Select(row => row.FarmingAreaId)) ||
                    group.Count() != areas.Distinct().Count() ||
                    group.Any(row => row.Status != "Accepted" ||
                        row.ActualQuantity == null || row.DeadQuantity == null))
                    continue;

                result[group.Key] = (group.Sum(row => (long)row.ActualQuantity!.Value),
                    group.Sum(row => (long)row.DeadQuantity!.Value));
            }
        }

        if (_uow.CrabLotInspectionAssignments is { } assignments &&
            _uow.CrabLotInspectionReports is { } reports)
        {
            var completed = (await assignments.FindAsync(row => lotIds.Contains(row.CrabLotId) &&
                row.Status == CrabLotInspectionAssignmentStatus.Completed, ct)).ToArray();
            if (completed.Length == 0) return result;
            var ids = completed.Select(row => row.Id).ToArray();
            var latest = (await reports.FindAsync(row => ids.Contains(row.InspectionAssignmentId), ct))
                .GroupBy(row => row.InspectionAssignmentId)
                .ToDictionary(group => group.Key, group => group.MaxBy(row => row.RevisionNumber)!);
            foreach (var assignment in completed)
            {
                if (!latest.TryGetValue(assignment.Id, out var report) ||
                    report.Status != CrabLotInspectionReportStatus.Accepted)
                    continue;

                result[assignment.CrabLotId] = (report.ActualQuantity, report.ActualDeadOnArrival);
            }
        }

        return result;
    }

    private static CrabLotDto ApplyInspectionCounts(
        CrabLotDto lot, IReadOnlyDictionary<Guid, (long Received, long Dead)> counts)
        => !lot.IsPartialScope && counts.TryGetValue(lot.Id, out var value)
            ? lot with { ActualReceivedQuantity = value.Received, InspectionDeadQuantity = value.Dead }
            : lot;

    public async Task<ApiResponse<List<CrabLotAreaCapacityDto>>> GetImportCapacityAsync(
        IReadOnlyList<Guid> areaIds, Guid? lotId = null, CancellationToken ct = default)
    {
        var areas = await RequireCreateAreasAsync(new CreateCrabLotRequest(FarmingAreaIds: areaIds), ct);
        if (lotId is Guid existingId)
        {
            if (await _uow.CrabLots.GetByIdAsync(existingId, ct) is null)
                throw AppException.NotFound("CrabLot");
            await EnsureLotManageAsync(await LoadLinksAsync(ct), existingId, ct);
        }
        return ApiResponse<List<CrabLotAreaCapacityDto>>.Ok(
            await CrabLotImportCapacity.ReadAsync(_uow, areas, lotId, ct));
    }

    public async Task<ApiResponse<int>> GetStockingCapacityAsync(
        Guid lotId, Guid areaId, CancellationToken ct = default)
    {
        if (await _uow.CrabLots.GetByIdAsync(lotId, ct) is null)
            throw AppException.NotFound("CrabLot");
        var links = await LoadLinksAsync(ct);
        await EnsureLotManageAsync(links, lotId, ct);
        var scope = await _areas.AreaIdsAsync(ct);
        if (scope is null || !scope.Contains(areaId) ||
            !links.TryGetValue(lotId, out var lotAreas) || !lotAreas.Contains(areaId))
            throw AppException.Forbidden("Bạn không được phân công khu này.");
        var guard = new CrabLotStockingCapacityGuard(_uow);
        await guard.RequireOperationalExecutionAreaAsync(lotId, areaId, ct);
        var capacity = await guard.GetAreaCapacityAsync(areaId, lotId, ct);
        return ApiResponse<int>.Ok(capacity.Available);
    }

    public async Task<ApiResponse<NextCrabLotCodeDto>> GetNextLotCodeAsync(
        DateTime? importDate = null, CancellationToken ct = default)
    {
        var scope = await _areas.AreaIdsAsync(ct);
        if (scope is { Count: 0 })
            throw AppException.Forbidden("Bạn chưa được phân công khu nuôi.");
        var code = await PeekNextLotCodeAsync(
            NormalizeImportDate(importDate),
            ct);
        return ApiResponse<NextCrabLotCodeDto>.Ok(new NextCrabLotCodeDto(code));
    }


    private const string TemporaryLotImage = "CrabLotTemporary";

    private static TimeSpan TemporaryImageLifetime
    {
        get
        {
            var value = Environment.GetEnvironmentVariable("CRABSENSE_LOT_IMAGE_TTL_HOURS");
            return int.TryParse(value, out var hours) && hours is >= 1 and <= 168
                ? TimeSpan.FromHours(hours) : TimeSpan.FromHours(24);
        }
    }

    public async Task<ApiResponse<Guid>> UploadTemporaryImageAsync(CrabImageFile file, CancellationToken ct = default)
    {
        var actor = await _areas.CurrentUserAsync(ct)
            ?? throw AppException.Unauthorized();
        if (actor.Role != UserRole.FarmManager || (await _areas.AreaIdsAsync(ct)) is not { Count: > 0 })
            throw AppException.Forbidden("Bạn chưa được phân công khu nuôi.");
        if (_inbound is null) throw AppException.Conflict("Kho ảnh nhập hàng chưa được cấu hình.");
        if (!file.Data.CanSeek || file.Data.Length is <= 0 or > 10485760)
            throw AppException.BadRequest("Ảnh phải có dung lượng từ 1 byte đến 10 MiB.");
        await CrabLotImageContentRules.ValidateAsync(file, ct);
        var uploaded = await _inbound.UploadAsync(file.Data, Path.GetFileName(file.FileName),
            file.ContentType, "CrabLots/temporary", ct, publicRead: false);
        var asset = new MediaAsset
        {
            Category = "image", FileName = Path.GetFileName(file.FileName),
            ContentType = file.ContentType, SizeBytes = uploaded.SizeBytes,
            Provider = _inbound.ProviderName, StorageKey = uploaded.StorageKey,
            UploadedBy = actor.Id, RelatedEntityType = TemporaryLotImage,
            RelatedEntityId = actor.OwningFarmAdministratorId ?? actor.Id, IsShared = false
        };
        try
        {
            await _uow.MediaAssets.AddAsync(asset, ct);
            await _uow.SaveChangesAsync(ct);
        }
        catch
        {
            await _inbound.DeleteAsync(uploaded.StorageKey, CancellationToken.None);
            throw;
        }
        return ApiResponse<Guid>.Ok(asset.Id);
    }

    public async Task<ApiResponse> RemoveTemporaryImageAsync(Guid id, CancellationToken ct = default)
    {
        await _uow.ExecuteSerializableAsync(async token =>
        {
            var actor = await _areas.CurrentUserAsync(token) ?? throw AppException.Unauthorized();
            var asset = await _uow.MediaAssets.GetByIdAsync(id, token);
            if (asset is null || asset.UploadedBy != actor.Id || asset.RelatedEntityType != TemporaryLotImage)
                throw AppException.NotFound("Temporary image");
            asset.RelatedEntityType = "CrabLotTemporaryDeleted";
            asset.RelatedEntityId = null;
            _uow.MediaAssets.Update(asset);
            await _uow.SaveChangesAsync(token);
            return true;
        }, ct);
        // The cleanup worker retries storage deletion after the metadata change commits.
        return ApiResponse.Ok();
    }

    private async Task<List<MediaAsset>> RequireTemporaryImagesAsync(
        IReadOnlyList<Guid> ids, AppUser owner, CancellationToken ct)
    {
        if (ids.Count is < 1 or > 10 || ids.Any(x => x == Guid.Empty) || ids.Distinct().Count() != ids.Count)
            throw AppException.BadRequest("Vui lòng chọn từ 1 đến 10 ảnh hợp lệ.");
        var assets = (await _uow.MediaAssets.FindAsync(a => ids.Contains(a.Id), ct)).ToList();
        var cutoff = DateTime.UtcNow - TemporaryImageLifetime;
        if (assets.Count != ids.Count || assets.Any(a => a.UploadedBy != owner.Id || a.RelatedEntityId != (owner.OwningFarmAdministratorId ?? owner.Id) ||
            a.RelatedEntityType != TemporaryLotImage || a.CreatedAt <= cutoff))
            throw AppException.Conflict("Ảnh tạm không còn hợp lệ hoặc đã hết hạn.");
        return assets;
    }
    public Task<ApiResponse<CrabLotDto>> CreateLotIdempotentAsync(
        CreateCrabLotRequest req, string key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(req);
        if (!Guid.TryParseExact(key, "D", out var parsed) || parsed == Guid.Empty)
            throw AppException.BadRequest("Idempotency-Key phải là UUID hợp lệ.");
        key = parsed.ToString("D");
        var canonical = req with
        {
            LotCode = null,
            ImportDate = req.ImportDate is { } selected && selected != default
                ? NormalizeImportDate(selected)
                : null,
            Name = req.Name?.Trim(), SupplierName = req.SupplierName?.Trim(),
            Notes = req.Notes?.Trim(),
            TemporaryAttachmentIds = req.TemporaryAttachmentIds?.OrderBy(x => x).ToArray(),
            FarmingAreaIds = req.FarmingAreaIds?.Distinct().OrderBy(x => x).ToArray(),
            AreaPlan = req.AreaPlan?.OrderBy(x => x.FarmingAreaId).ToArray()
        };
        var fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(canonical)));
        return _uow.ExecuteSerializableAsync(async transactionCt =>
        {
            var actor = await _areas.CurrentUserAsync(transactionCt)
                ?? throw AppException.Unauthorized("Không xác định người tạo lô.");
            await RequireCreateAreasAsync(req, transactionCt);
            var receipt = await _uow.CrabLotCreateReceipts.FirstOrDefaultAsync(
                r => r.OwnerId == actor.Id && r.RequestKey == key, transactionCt);
            if (receipt is not null)
            {
                if (receipt.Fingerprint != fingerprint)
                    throw AppException.Conflict("Khóa gửi đã được dùng cho nội dung khác.");
                await EnsureLotManageAsync(await LoadLinksAsync(transactionCt), receipt.CrabLotId, transactionCt);
                var saved = System.Text.Json.JsonSerializer.Deserialize<ApiResponse<CrabLotDto>>(receipt.ResponseJson);
                return saved ?? throw new InvalidOperationException("Invalid stored create receipt.");
            }
            if (req.TemporaryAttachmentIds is null || req.TemporaryAttachmentIds.Count == 0)
                throw AppException.BadRequest("Vui lòng chọn từ 1 đến 10 ảnh hợp lệ.");
            var response = await CreateLotCoreAsync(req, transactionCt);
            if (response.Data is null) throw new InvalidOperationException("Missing created lot.");
            await _uow.CrabLotCreateReceipts.AddAsync(new CrabLotCreateReceipt
            {
                OwnerId = actor.Id, RequestKey = key, Fingerprint = fingerprint,
                CrabLotId = response.Data.Id,
                ResponseJson = System.Text.Json.JsonSerializer.Serialize(response)
            }, transactionCt);
            await _uow.SaveChangesAsync(transactionCt);
            return response;
        }, ct);
    }
public Task<ApiResponse<CrabLotDto>> CreateLotAsync(
    CreateCrabLotRequest req,
    CancellationToken ct = default)
{
    ArgumentNullException.ThrowIfNull(req);

    return _uow.ExecuteSerializableAsync(
        transactionCt => CreateLotCoreAsync(
            req,
            transactionCt),
        ct);
}

    private async Task<ApiResponse<CrabLotDto>> CreateLotCoreAsync(
        CreateCrabLotRequest req,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // Validate required inbound information.
        if (req.Name?.Any(char.IsControl) == true)
            throw AppException.BadRequest("Tên lô không được chứa ký tự điều khiển.");
        var name = (req.Name ?? "").Trim();

        if (string.IsNullOrWhiteSpace(name))
        {
            throw AppException.BadRequest(
                "Vui lòng nhập tên lô.");
        }

        if (name.Length > 128)
        {
            throw AppException.BadRequest(
                "Tên lô không được vượt quá 128 ký tự.");
        }

        var supplierName = ValidateSupplierName(req.SupplierName);

        if (req.Quantity <= 0)
        {
            throw AppException.BadRequest(
                "Số lượng cua phải lớn hơn 0.");
        }

        if (req.DeadOnArrival < 0
            || req.DeadOnArrival > req.Quantity)
        {
            throw AppException.BadRequest(
                "DeadOnArrival must be between 0 and Quantity.");
        }

        // Workflow timestamps are controlled by dedicated operations.
        if (req.StockedAt.HasValue)
        {
            throw AppException.BadRequest(
                "StockedAt is managed by the stocking workflow.");
        }

        // Normalize inbound information before persistence.
        var importDate = NormalizeImportDate(req.ImportDate);

        const decimal maximumTotalWeight =
            999_999_999.999m;

        const decimal maximumIndividualWeight =
            99_999_999.99m;

        const decimal maximumCost =
            999_999_999_999.99m;

        // Reject excess precision before persistence; trailing zeroes are harmless.
        RequireCreateWeightPrecision(req.TotalWeightKg, 3, "Tổng trọng lượng");
        RequireCreateWeightPrecision(req.WeightMinGram, 2, "Trọng lượng tối thiểu");
        RequireCreateWeightPrecision(req.WeightMaxGram, 2, "Trọng lượng tối đa");
        if (req.WeightMinGram == 0m || req.WeightMaxGram == 0m)
            throw AppException.BadRequest("Trọng lượng mỗi con phải lớn hơn 0 hoặc để trống.");

        var (transport, otherTransport) = ValidateTransportation(req.TransportationMethod, req.OtherTransportationMethod);
        var notes = TrimOrNull(req.Notes);
        if (notes?.Length > 1000)
            throw AppException.BadRequest("Ghi chú không được vượt quá 1.000 ký tự.");

        var totalWeightKg = NormalizeInboundDecimal(
            req.TotalWeightKg,
            nameof(req.TotalWeightKg),
            scale: 3,
            maximum: maximumTotalWeight,
            zeroAsNull: true);

        var weightMinGram = NormalizeInboundDecimal(
            req.WeightMinGram,
            nameof(req.WeightMinGram),
            scale: 2,
            maximum: maximumIndividualWeight,
            zeroAsNull: true);

        var weightMaxGram = NormalizeInboundDecimal(
            req.WeightMaxGram,
            nameof(req.WeightMaxGram),
            scale: 2,
            maximum: maximumIndividualWeight,
            zeroAsNull: true);

        ValidateInboundWeightConsistency(
            req.Quantity, totalWeightKg, weightMinGram, weightMaxGram,
            requireTotal: true);

        if (req.WeightMinGram is > 0m
            && req.WeightMaxGram is > 0m
            && req.WeightMinGram.Value > req.WeightMaxGram.Value)
        {
            throw AppException.BadRequest(
                "WeightMinGram cannot exceed WeightMaxGram.");
        }

        var unitPriceVndPerKg = NormalizeInboundDecimal(
            req.UnitPriceVndPerKg,
            nameof(req.UnitPriceVndPerKg),
            scale: 2,
            maximum: maximumCost);

        var shippingCostVnd = NormalizeInboundDecimal(
            req.ShippingCostVnd,
            nameof(req.ShippingCostVnd),
            scale: 2,
            maximum: maximumCost);

        var otherCostVnd = NormalizeInboundDecimal(
            req.OtherCostVnd,
            nameof(req.OtherCostVnd),
            scale: 2,
            maximum: maximumCost);

        var condition = ParseCreateCondition(
            req.Condition);

        // Reuse STEP 03B.1 actor and area validation.
        var areaIds = await RequireCreateAreasAsync(
            req,
            ct);
        // An explicitly empty plan defers all area allocation until inspection.
        var deferPlan = req.AreaPlan is { Count: 0 };
        if (!deferPlan)
            CrabLotAreaPlanValidator.Validate(req.AreaPlan, areaIds, req.Quantity);

        if (areaIds.Count > 0
            && _uow.CrabLotAreas is null)
        {
            throw new InvalidOperationException(
                "Crab lot area persistence is unavailable.");
        }

        // The server owns the code. LotCode remains in the DTO for older clients.
        var code = await AllocateLotCodeAsync(importDate, ct);

        // Friendly duplicate validation.
        // The database unique index remains authoritative.
        if (await _uow.CrabLots.AnyAsync(
                lot => lot.LotCode == code,
                ct))
        {
            throw AppException.Conflict(
                $"LotCode '{code}' already exists.");
        }

        var actorForImages = await _areas.CurrentUserAsync(ct);
        var temporaryImages = req.TemporaryAttachmentIds is null ? new List<MediaAsset>() :
            await RequireTemporaryImagesAsync(req.TemporaryAttachmentIds,
                actorForImages ?? throw AppException.Unauthorized(), ct);
        // Initialize the canonical workflow state.
        var lot = new CrabLot
        {
            LotCode = code,
            Name = name,
            ImportDate = importDate,
            Quantity = req.Quantity,

            SupplierName = supplierName,

            TotalWeightKg = totalWeightKg,
            WeightMinGram = weightMinGram,
            WeightMaxGram = weightMaxGram,

            UnitPriceVndPerKg = unitPriceVndPerKg,
            ShippingCostVnd = shippingCostVnd,
            OtherCostVnd = otherCostVnd,

            Condition = condition,
            DeadOnArrival = req.DeadOnArrival,
            TransportationMethod = transport,
            OtherTransportationMethod = otherTransport,
            Notes = notes,

            Status = CrabLotStatuses.Pending,
            StockedAt = null,
            ClosedAt = null
        };

        if (temporaryImages.Count > 0)
        {
            foreach (var asset in temporaryImages)
            {
                asset.RelatedEntityType = "CrabLot";
                asset.RelatedEntityId = lot.Id;
                asset.Notes = "crab-lot-image";
                _uow.MediaAssets.Update(asset);
            }
            lot.ImageUrlsJson = JsonStringList.Serialize(
                temporaryImages.Select(a => MediaReferenceGuard.ContentUrl(a.Id)), ImageUploadRules.MaxFiles);
        }
        // Calculate and validate derived values before mutation.
        RecalcDerived(lot);

        ValidateDerivedAmounts(lot);

        var capacity = areaIds.Count == 0 || deferPlan ? new List<CrabLotAreaCapacityDto>() :
            await CrabLotImportCapacity.ReadAsync(_uow, areaIds, null, ct);
        var automaticPlan = deferPlan
            ? areaIds.Select(area => new CrabLotAreaPlanDto(area, 0)).ToList()
            : areaIds.Count == 0 ? new List<CrabLotAreaPlanDto>() :
            req.AreaPlan is { Count: > 0 }
                ? CrabLotImportCapacity.ValidatePlan(capacity, req.Quantity, req.AreaPlan)
                : CrabLotImportCapacity.AllocateMultiArea(capacity, req.Quantity);

        // Capture the validated actor for the existing audit mechanism.
        var actor = await _areas.CurrentUserAsync(ct);

        // Persist the lot and all required area associations
        // within the same serializable operation.
        await _uow.CrabLots.AddAsync(
            lot,
            ct);

        await AddAreaLinksAsync(
            lot.Id,
            areaIds,
            ct,
            automaticPlan);

        await ConfigAudit.WriteAsync(
            _uow,
            actor?.Id,
            "CreateCrabLot",
            "CrabLot",
            lot.Id,
            lot.LotCode,
            ct);

        await _uow.SaveChangesAsync(ct);

        // A newly created lot has no registered crabs.
        // Reuse validated area identifiers instead of
        // reloading the entire lot and crab datasets.
        var placed = new Dictionary<Guid, int>
        {
            [lot.Id] = 0
        };

        var links = new Dictionary<Guid, List<Guid>>
        {
            [lot.Id] = areaIds
        };

       var response = MapLot(
    lot,
    placed,
    links) with
{
    AreaPlan = automaticPlan,
    InboundStage = "PENDING_INSPECTION",
    RegistrationTargetQuantity = deferPlan ? null : Math.Max(0, lot.Quantity - lot.DeadOnArrival),
    RegisteredQuantity = 0,
    RemainingQuantity = deferPlan ? null : Math.Max(0, lot.Quantity - lot.DeadOnArrival)
};

        return ApiResponse<CrabLotDto>.Ok(
            response,
            $"Imported {lot.LotCode}. Pending inspection.");
    }



    public async Task<ApiResponse<CrabLotDto>> UpdateLotAsync(
        Guid id,
        UpdateCrabLotRequest req,
        CancellationToken ct = default)
    {
        try
        {
            return await _uow.ExecuteSerializableAsync(
                transactionCt => UpdateLotCoreAsync(
                    id,
                    req,
                    transactionCt),
                ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw AppException.Conflict(
                "The crab lot was concurrently modified. " +
                "Reload the current crab lot state before submitting again.");
        }
    }

    private async Task<ApiResponse<CrabLotDto>> UpdateLotCoreAsync(
        Guid id,
        UpdateCrabLotRequest req,
        CancellationToken ct)
    {
        var lot = await _uow.CrabLots.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("CrabLot");

        var links = await LoadLinksAsync(ct);
        await EnsureLotManageAsync(links, lot.Id, ct);
        if (lot.ClosedAt is not null)
        {
            throw AppException.Conflict(
                "Lô đã kết thúc, không sửa thông tin.");
        }

        EnsureWorkflowFieldsUnchanged(lot, req);

        if (!CrabLotStatuses.IsInspectionOpen(lot.Status) || lot.StockedAt.HasValue ||
            await HasInspectionAssignmentAsync(lot.Id, ct) ||
            await _uow.Crabs.CountAsync(c => c.CrabLotId == lot.Id, ct) > 0)
            throw AppException.Conflict("Chỉ sửa lô đang chờ, chưa phân công kiểm tra và chưa thả cua.");

        IReadOnlyList<Guid>? replacementAreas = null;

        if (req.FarmingAreaIds is not null)
        {
            replacementAreas =
                await ValidateAreaLinkReplacementAsync(
                    lot.Id,
                    req.FarmingAreaIds,
                    links,
                    ct);
        }

        if (req.Name is not null)
        {
            if (req.Name.Any(char.IsControl))
                throw AppException.BadRequest("Tên lô không được chứa ký tự điều khiển.");
            var name = req.Name.Trim();
            if (string.IsNullOrWhiteSpace(name))
                throw AppException.BadRequest("Vui lòng nhập tên lô.");
            if (name.Length > 128)
                throw AppException.BadRequest("Tên lô không được vượt quá 128 ký tự.");
            lot.Name = name;
        }
        if (req.ImportDate is { } d && d != default &&
            NormalizeImportDate(d) != NormalizeImportDate(lot.ImportDate))
            throw AppException.Conflict("Ngày giờ nhập đã được cố định khi tạo lô.");
        if (req.Quantity is int q)
        {
            if (q <= 0) throw AppException.BadRequest("Số lượng cua phải lớn hơn 0.");
            lot.Quantity = q;
        }
        if (req.SupplierName is not null) lot.SupplierName = ValidateSupplierName(req.SupplierName);
        if (req.Quantity is not null || req.TotalWeightKg is not null ||
            req.WeightMinGram is not null || req.WeightMaxGram is not null)
        {
            RequireCreateWeightPrecision(req.TotalWeightKg, 3, "Tổng trọng lượng");
            RequireCreateWeightPrecision(req.WeightMinGram, 2, "Trọng lượng tối thiểu");
            RequireCreateWeightPrecision(req.WeightMaxGram, 2, "Trọng lượng tối đa");
            // On update, zero explicitly clears an optional weight bound.
            var total = req.TotalWeightKg is null ? lot.TotalWeightKg :
                NormalizeInboundDecimal(req.TotalWeightKg, nameof(req.TotalWeightKg),
                    3, 999_999_999.999m, zeroAsNull: true);
            var minimum = req.WeightMinGram is null ? lot.WeightMinGram :
                NormalizeInboundDecimal(req.WeightMinGram, nameof(req.WeightMinGram),
                    2, 99_999_999.99m, zeroAsNull: true);
            var maximum = req.WeightMaxGram is null ? lot.WeightMaxGram :
                NormalizeInboundDecimal(req.WeightMaxGram, nameof(req.WeightMaxGram),
                    2, 99_999_999.99m, zeroAsNull: true);
            ValidateInboundWeightConsistency(lot.Quantity, total, minimum, maximum,
                requireTotal: req.TotalWeightKg is not null);
            lot.TotalWeightKg = total;
            lot.WeightMinGram = minimum;
            lot.WeightMaxGram = maximum;
        }
        if (req.UnitPriceVndPerKg is not null) lot.UnitPriceVndPerKg = NormalizeInboundDecimal(req.UnitPriceVndPerKg, nameof(req.UnitPriceVndPerKg), 2, 999_999_999_999.99m);
        if (req.ShippingCostVnd is not null) lot.ShippingCostVnd = NormalizeInboundDecimal(req.ShippingCostVnd, nameof(req.ShippingCostVnd), 2, 999_999_999_999.99m);
        if (req.OtherCostVnd is not null) lot.OtherCostVnd = NormalizeInboundDecimal(req.OtherCostVnd, nameof(req.OtherCostVnd), 2, 999_999_999_999.99m);
        if (req.Condition is not null) lot.Condition = ParseCondition(req.Condition);
        if (req.DeadOnArrival is int dead)
        {
            if (dead < 0 || dead > lot.Quantity)
                throw AppException.BadRequest("DeadOnArrival must be between 0 and Quantity.");
            lot.DeadOnArrival = dead;
        }

        if (lot.DeadOnArrival > lot.Quantity)
            throw AppException.BadRequest("DeadOnArrival cannot exceed Quantity.");

        if (req.Notes is not null)
        {
            var updatedNotes = TrimOrNull(req.Notes);
            if (updatedNotes?.Length > 1000)
                throw AppException.BadRequest("Ghi chú không được vượt quá 1.000 ký tự.");
            lot.Notes = updatedNotes;
        }
        if (req.TransportationMethod is not null || req.OtherTransportationMethod is not null)
        {
            var (method, other) = ValidateTransportation(req.TransportationMethod, req.OtherTransportationMethod);
            lot.TransportationMethod = method;
            lot.OtherTransportationMethod = other;
        }
        var finalAreas = replacementAreas ?? links.GetValueOrDefault(lot.Id) ?? new List<Guid>();
        RecalcDerived(lot);
        ValidateDerivedAmounts(lot);
        if (finalAreas.Count > 0)
        {
            await RequireCreateAreasAsync(new CreateCrabLotRequest(FarmingAreaIds: finalAreas), ct);
            var capacity = await CrabLotImportCapacity.ReadAsync(_uow, finalAreas.ToArray(), lot.Id, ct);
            var plan = CrabLotImportCapacity.Allocate(capacity, lot.Quantity);
            await ReplaceAreaLinksAsync(lot.Id, finalAreas, ct, plan);
        }
        lot.ConcurrencyVersion++;
        _uow.CrabLots.Update(lot);
        await ConfigAudit.WriteAsync(
            _uow, (await _areas.CurrentUserAsync(ct))?.Id,
            "UpdateCrabLot", "CrabLot", lot.Id, lot.LotCode, ct);

        await _uow.SaveChangesAsync(ct);

        links = await LoadLinksAsync(ct);

var placed =
    await LoadPlacedCountsAsync(ct);

var response =
    MapLot(
        lot,
        placed,
        links);

response =
    await PopulateRegistrationProgressAsync(
        lot,
        response,
        links,
        ct);

return ApiResponse<CrabLotDto>.Ok(response);
    }


public async Task<ApiResponse> SoftDeleteLotAsync(Guid id, string reason, CancellationToken ct = default)
{
    reason = reason?.Trim() ?? string.Empty;
    if (reason.Length is < 1 or > 1000 || reason.Any(c => char.IsControl(c) && c != '\r' && c != '\n'))
        throw AppException.BadRequest("Vui lòng nhập lý do xóa từ 1 đến 1000 ký tự.");

    try
    {
        return await _uow.ExecuteSerializableAsync(async token =>
        {
            var lot = await _uow.CrabLots.GetByIdAsync(id, token)
                ?? throw AppException.NotFound("CrabLot");
            var actor = await _areas.CurrentUserAsync(token) ?? throw AppException.Unauthorized();
            if (actor.Role != UserRole.FarmManager)
                throw AppException.Forbidden("Chỉ quản lý được xóa mềm lô.");
            await EnsureLotManageAsync(await LoadLinksAsync(token), id, token);
            if (!CrabLotStatuses.IsInspectionOpen(lot.Status) || lot.ClosedAt.HasValue || lot.StockedAt.HasValue ||
                await HasInspectionAssignmentAsync(id, token) ||
                await _uow.Crabs.AnyAsync(c => c.CrabLotId == id, token))
                throw AppException.Conflict("Chỉ xóa mềm lô đang chờ, chưa phân công kiểm tra và chưa thả cua.");

            // Preserve the lot, area links, media and audit history.
            lot.Status = CrabLotStatuses.Cancelled;
            lot.UpdatedAt = DateTime.UtcNow;
            lot.ConcurrencyVersion = checked(lot.ConcurrencyVersion + 1);
            _uow.CrabLots.Update(lot);
            await ConfigAudit.WriteAsync(_uow, actor.Id, "SoftDeleteCrabLot", "CrabLot", id,
                $"LotCode={lot.LotCode}; Reason={reason}", token);
            await _uow.SaveChangesAsync(token);
            return ApiResponse.Ok("Đã xóa mềm lô cua.");
        }, ct);
    }
    catch (DbUpdateConcurrencyException)
    {
        throw AppException.Conflict("Lô đã thay đổi. Vui lòng tải lại.");
    }
}

// Legacy hard deletion is disabled. Call SoftDeleteLotAsync with a reason.
public async Task<ApiResponse> DeleteLotAsync(Guid id, CancellationToken ct = default)
{
    var lot = await _uow.CrabLots.GetByIdAsync(id, ct)
        ?? throw AppException.NotFound("CrabLot");
    await EnsureLotManageAsync(await LoadLinksAsync(ct), id, ct);
    if (!CrabLotStatuses.IsInspectionOpen(lot.Status) || lot.ClosedAt.HasValue || lot.StockedAt.HasValue ||
        await HasInspectionAssignmentAsync(id, ct))
        throw AppException.Conflict("Lô không còn đủ điều kiện xóa mềm.");
    throw AppException.BadRequest("Vui lòng sử dụng xóa mềm và cung cấp lý do.");
}

    public async Task<ApiResponse<CrabLotDto>> CloseLotAsync(
        Guid id, CloseCrabLotRequest req, CancellationToken ct = default)
    {
        var lot = await _uow.CrabLots.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("CrabLot");
        var links = await LoadLinksAsync(ct);
        await EnsureLotManageAsync(links, lot.Id, ct);

if (lot.ClosedAt is not null)
    throw AppException.Conflict("Lô đã kết thúc.");

if (IsCancelled(lot.Status))
    throw AppException.Conflict("Lô đã hủy, không kết thúc.");

// Canonical inbound lots must complete stocking before
// the independent lot closure operation is permitted.
var registrationTarget =
    await ResolveStockingTargetForClosureAsync(
        lot,
        ct);

if (lot.StockedAt is null)
    throw AppException.BadRequest(
        "Lô chưa có ngày bắt đầu thả cua, không thể xác nhận ngày kết thúc.");

        var closedAt = req.ClosedAt is { } requested && requested != default
            ? requested
            : DateTime.UtcNow;
        if (closedAt < lot.StockedAt.Value)
            throw AppException.BadRequest("Ngày kết thúc không được trước ngày bắt đầu thả cua.");

        var crabs = (await _uow.Crabs.FindAsync(crab => crab.CrabLotId == id, ct)).ToList();
        var crabIds = crabs.Select(crab => crab.Id).ToHashSet();
        if (await HarvestLifecycleGuard.HasOpenReservationAsync(_uow, crabIds, ct))
            throw AppException.Conflict("Lô còn cua có nhiệm vụ hoặc phiếu thu hoạch chưa kết thúc. Cần xử lý trước khi đóng lô.");
        var successfullyMoltedIds = (await _uow.MoltingRecords.GetAllAsync(ct))
            .Where(record => crabIds.Contains(record.CrabId)
                && !record.IsVoided
                && string.Equals(record.Result, "success", StringComparison.OrdinalIgnoreCase))
            .Select(record => record.CrabId)
            .ToHashSet();
        successfullyMoltedIds.UnionWith(
            crabs.Where(crab => crab.MoltedAt is not null).Select(crab => crab.Id));

        var registered = crabs.Count;
        var alive = crabs.Count(crab => IsLiving(crab.Status));
        var unmolted = crabs.Count(
            crab => IsLiving(crab.Status) && !successfullyMoltedIds.Contains(crab.Id));
        var molted = successfullyMoltedIds.Count;
        var harvested = crabs.Count(
            crab => crab.Status is CrabStatus.Harvested or CrabStatus.Sold);
        var dead = crabs.Count(crab => crab.Status == CrabStatus.Dead);
        var missing = crabs.Count(crab => crab.Status == CrabStatus.Missing);
        var unstocked = Math.Max(
    0,
    registrationTarget - registered);
        var disposition = TrimOrNull(req.Disposition);
        if (unmolted > 0 && disposition is null)
            throw AppException.BadRequest("Lô còn cua chưa lột. Cần ghi phương án xử lý khi kết thúc.");
        // Validate version advancement before modifying
        // any persisted closure information.
        CrabLotStockingEligibilityGuard
            .EnsureLotVersionCanAdvance(lot);
        lot.ClosedAt = closedAt;
        lot.RegisteredCountAtClose = registered;
        lot.AliveCountAtClose = alive;
        lot.UnmoltedCountAtClose = unmolted;
        lot.MoltedCountAtClose = molted;
        lot.HarvestedCountAtClose = harvested;
        lot.DeadCountAtClose = dead;
        lot.MissingCountAtClose = missing;
        lot.UnstockedCountAtClose = unstocked;
        lot.CloseDisposition = disposition;

        lot.ConcurrencyVersion =
            checked(lot.ConcurrencyVersion + 1u);

        _uow.CrabLots.Update(lot);
        await ConfigAudit.WriteAsync(
            _uow, (await _areas.CurrentUserAsync(ct))?.Id,
            "CloseCrabLot", "CrabLot", lot.Id,
            $"{lot.LotCode}|registered={registered}|alive={alive}|unmolted={unmolted}"
            + $"|molted={molted}|harvested={harvested}|dead={dead}|missing={missing}|unstocked={unstocked}",
            ct);
        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw AppException.Conflict("Crab Lot đã được sửa hoặc đóng bởi request khác.");
        }

        var placed =
    await LoadPlacedCountsAsync(ct);

var response =
    MapLot(
        lot,
        placed,
        links) with
    {
        RegistrationTargetQuantity =
            registrationTarget,

        RegisteredQuantity =
            registered,

        RemainingQuantity =
            unstocked
    };

return ApiResponse<CrabLotDto>.Ok(
    response,
    "Lot closed.");
    }

    public async Task<ApiResponse<IReadOnlyList<CrabImageDto>>> UploadImagesAsync(
        Guid lotId,
        IReadOnlyList<CrabImageFile> files,
        Guid? uploadedBy,
        CancellationToken ct = default)
    {
        ImageUploadRules.ValidateBatch(files);
        var lot = await _uow.CrabLots.GetByIdAsync(lotId, ct)
            ?? throw AppException.NotFound("CrabLot");
        await EnsureLotManageAsync(await LoadLinksAsync(ct), lot.Id, ct);
        if (lot.ClosedAt.HasValue)
            throw AppException.Conflict("Không thể thêm ảnh cho Crab Lot đã kết thúc.");

        var existing = JsonStringList.Parse(lot.ImageUrlsJson);
        if (existing.Count + files.Count > ImageUploadRules.MaxFiles)
            throw AppException.BadRequest($"Mỗi lô chỉ được có tối đa {ImageUploadRules.MaxFiles} ảnh.");

        foreach (var file in files)
            await CrabLotImageContentRules.ValidateAsync(file, ct);

        var folder = MediaFolderPath.Join(MediaFolderPath.InboundRoot, lot.LotCode);
        var results = new List<CrabImageDto>(files.Count);
        var urls = new List<string>(files.Count);
        var localUploads = new List<string>();

        try
        {
        foreach (var file in files)
        {
            var uploaded = _inbound is null
                ? await _images.UploadAsync(file.Data, file.FileName, file.ContentType, folder, ct)
                : await _inbound.UploadAsync(file.Data, file.FileName, file.ContentType,
                    MediaStorageLayout.Canonicalize(folder), ct, publicRead: false);
            if (_inbound is not null) localUploads.Add(uploaded.StorageKey);
            var asset = new MediaAsset
            {
                Category = "image",
                FileName = file.FileName,
                ContentType = string.IsNullOrWhiteSpace(file.ContentType) ? "image/jpeg" : file.ContentType,
                SizeBytes = uploaded.SizeBytes,
                Provider = _inbound?.ProviderName ?? _images.ProviderName,
                StorageKey = uploaded.StorageKey,
                WebViewLink = uploaded.WebViewLink,
                WebContentLink = uploaded.WebContentLink,
                IsShared = _inbound is null,
                RelatedEntityType = "CrabLot",
                RelatedEntityId = lot.Id,
                Notes = "crab-lot-image",
                UploadedBy = uploadedBy
            };
            var url = _inbound is null
                ? MediaPhotoResolver.PublicUrl(uploaded)
                : MediaReferenceGuard.ContentUrl(asset.Id);
            if (_inbound is null) asset.ShareLink = url;

            await _uow.MediaAssets.AddAsync(asset, ct);

            results.Add(new CrabImageDto(url, string.Empty, file.FileName, asset.Provider, uploaded.SizeBytes));
            urls.Add(url);
        }


        // Register new images against the current lot generation.
        //
        // Advancing the same concurrency token used by inspection,
        // lot updates, and registration prevents competing operations
        // from silently overwriting each other's lot state.
        var nextConcurrencyVersion =
            checked(lot.ConcurrencyVersion + 1);

        lot.ImageUrlsJson = JsonStringList.Serialize(
            JsonStringList.Merge(
                lot.ImageUrlsJson,
                urls,
                ImageUploadRules.MaxFiles),
            ImageUploadRules.MaxFiles);

        lot.UpdatedAt = DateTime.UtcNow;

        lot.ConcurrencyVersion =
            nextConcurrencyVersion;

        _uow.CrabLots.Update(lot);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw AppException.Conflict(
                "The crab lot was concurrently modified. " +
                "Reload the current crab lot state before uploading again.");
        }
        }
        catch (Exception original) when (_inbound is not null && localUploads.Count > 0)
        {
            var errors = new List<Exception> { original };
            foreach (var key in localUploads)
                try { await _inbound.DeleteAsync(key, CancellationToken.None); }
                catch (Exception cleanup) { errors.Add(cleanup); }
            if (errors.Count > 1)
                throw new AggregateException("Image upload failed and cleanup was incomplete.", errors);
            throw;
        }

        return ApiResponse<IReadOnlyList<CrabImageDto>>.Ok(
            results,
            "Uploaded.");

    }

    public async Task<CrabImageContent?> GetPhotoAsync(Guid lotId, int index, CancellationToken ct = default)
    {
        if (index < 0) return null;
        var lot = await _uow.CrabLots.GetByIdAsync(lotId, ct);
        if (lot is null) return null;
        var links = await LoadLinksAsync(ct);
        var scope = await EnsureLotReadAsync(links, lot.Id, ct);
        if (scope is not null
            && links.TryGetValue(lot.Id, out var lotAreas)
            && lotAreas.Any(areaId => !scope.Contains(areaId)))
        {
            throw AppException.Forbidden(
                "Không thể xem ảnh toàn lô khi bạn không được phân công tất cả khu của lô.");
        }

        var urls = JsonStringList.Parse(lot.ImageUrlsJson).ToList();
        var assets = (await _uow.MediaAssets.FindAsync(
                m => m.RelatedEntityId == lotId && m.RelatedEntityType == "CrabLot",
                ct))
            .OrderBy(m => m.CreatedAt)
            .ToList();

        foreach (var asset in assets)
        {
            var link = asset.ShareLink ?? asset.WebContentLink ?? asset.WebViewLink;
            if (!string.IsNullOrWhiteSpace(link) && !urls.Contains(link, StringComparer.OrdinalIgnoreCase))
                urls.Add(link);
        }

        if (index >= urls.Count) return null;
        var url = urls[index];
        var assetMatch = assets.FirstOrDefault(a =>
            (MediaReferenceGuard.TryParseContentId(url, out var id) && a.Id == id) ||
            string.Equals(a.ShareLink, url, StringComparison.OrdinalIgnoreCase)
            || string.Equals(a.WebContentLink, url, StringComparison.OrdinalIgnoreCase)
            || string.Equals(a.WebViewLink, url, StringComparison.OrdinalIgnoreCase));

        if (_inbound is not null && assetMatch?.Provider == "Local" && !assetMatch.IsShared)
        {
            var stream = await _inbound.DownloadAsync(assetMatch.StorageKey, ct);
            return new CrabImageContent(stream, assetMatch.ContentType, assetMatch.FileName);
        }
        return await MediaPhotoResolver.OpenAsync(_images, url, assetMatch, ct);
    }


/// <summary>
/// Adds registration progress to a previously authorized
/// crab lot response.
///
/// Partial-scope callers must not receive whole-lot quantities.
/// Registration progress does not establish mutation eligibility.
/// </summary>
private async Task<CrabLotDto> PopulateRegistrationProgressAsync(
    CrabLot lot,
    CrabLotDto response,
    IReadOnlyDictionary<Guid, List<Guid>> links,
    CancellationToken ct)
{
    ArgumentNullException.ThrowIfNull(lot);
    ArgumentNullException.ThrowIfNull(response);

    ct.ThrowIfCancellationRequested();

    var visibleIds = response.FarmingAreaIds?.ToHashSet() ?? new HashSet<Guid>();
    if (_uow.CrabLotAreas is not null)
    {
        var planLinks = await _uow.CrabLotAreas.FindAsync(
            link => link.CrabLotId == lot.Id && link.PlannedQuantity.HasValue, ct);
        var plan = planLinks.Where(link => visibleIds.Contains(link.FarmingAreaId))
            .Select(link => new CrabLotAreaPlanDto(link.FarmingAreaId, link.PlannedQuantity!.Value))
            .ToList();
        if (plan.Count > 0) response = response with { AreaPlan = plan };
    }

    // Preserve existing partial-scope information boundaries.
    if (response.IsPartialScope)
    {
        return response;
    }

    response = response with { ApprovedStockingShortfallQuantity = 0 };

    // Count all registered crabs, independently of their
    // lifecycle status and current physical box assignment.
    var registeredQuantity =
        lot.ClosedAt.HasValue &&
        lot.RegisteredCountAtClose.HasValue
            ? lot.RegisteredCountAtClose.Value
            : await _uow.Crabs.CountAsync(
                crab => crab.CrabLotId == lot.Id,
                ct);

    var hasInspectionAssignment =
        await HasInspectionAssignmentAsync(
            lot.Id,
            ct);

    var stockingAssignments =
        (await _uow.CrabLotStockingAssignments.FindAsync(
            assignment => assignment.CrabLotId == lot.Id,
            ct))
        .ToList();

    if (CrabLotStatuses.Normalize(lot.Status) == CrabLotStatuses.Cancelled)
    {
        var inspectionAssignments = await _uow.CrabLotInspectionAssignments.FindAsync(
            assignment => assignment.CrabLotId == lot.Id, ct);
        var inspectionIds = inspectionAssignments.Select(assignment => assignment.Id).ToArray();
        if (inspectionIds.Length > 0)
        {
            var reports = await _uow.CrabLotInspectionReports.FindAsync(report =>
                inspectionIds.Contains(report.InspectionAssignmentId) &&
                report.Status == CrabLotInspectionReportStatus.Accepted, ct);
            var latest = reports.OrderByDescending(report => report.CreatedAt).FirstOrDefault();
            if (latest?.StockingQuantity == 0)
                response = response with { InboundStage = "REJECTED" };
        }
        if (response.InboundStage is null)
        {
            var areaInspections = (await _uow.CrabLotAreaInspections.FindAsync(
                inspection => inspection.CrabLotId == lot.Id, ct)).ToArray();
            if (areaInspections.Any(inspection => inspection.Disposition == "RejectLot") ||
                (areaInspections.Length > 0 && areaInspections.All(inspection =>
                    inspection.Status == "Accepted" && inspection.AcceptedLiveQuantity == 0)))
                response = response with { InboundStage = "REJECTED" };
        }
    }

    response = response with { InboundStage = response.InboundStage ?? InboundLotStage.Resolve(lot.Status) };

    // No stocking assignment exists yet.
    if (stockingAssignments.Count == 0)
    {
        if (lot.Status == CrabLotStatuses.PendingStocking)
        {
            var inspection = await new CrabLotAcceptedInspectionResolver(_uow).ResolveAsync(lot, ct);
            return response with
            {
                InboundStage = InboundLotStage.Resolve(lot.Status, response.AreaPlan, stockingAssignments, inspection.TargetQuantity),
                StockingAreasTotal = response.AreaPlan?.Count(area => area.Quantity > 0) ?? 0,
                StockingAreasCompleted = 0,
                RegistrationTargetQuantity = inspection.TargetQuantity,
                RegisteredQuantity = registeredQuantity,
                RemainingQuantity = inspection.TargetQuantity - registeredQuantity
            };
        }

        // Inspected lots must never fall back to their
        // declared quantity as a canonical stocking target.
        if (hasInspectionAssignment)
        {
            return response with
            {
                RegistrationTargetQuantity = null,
                RegisteredQuantity = registeredQuantity,
                RemainingQuantity = null
            };
        }

        var legacyProgress =
            CrabLotRegistrationProgress.CreateLegacy(
                lot.Quantity,
                lot.DeadOnArrival,
                registeredQuantity);

        return response with
        {
            RegistrationTargetQuantity =
                legacyProgress.TargetQuantity,

            RegisteredQuantity =
                legacyProgress.RegisteredQuantity,

            RemainingQuantity =
                legacyProgress.RemainingQuantity
        };
    }

    // A canonical stocking assignment must reference
    // an existing canonical inspection.
    if (!hasInspectionAssignment)
    {
        throw AppException.Conflict(
            "The stocking assignment does not have " +
            "a corresponding canonical inspection.");
    }

    // Reuse historical inspection validation without
    // requiring current mutation eligibility.
    var inspectionResolver =
        new CrabLotAcceptedInspectionResolver(_uow);

    var acceptedInspection =
        await inspectionResolver.ResolveAsync(
            lot,
            ct);

    if (!links.TryGetValue(
            lot.Id,
            out var lotAreaIds) ||
        lotAreaIds.Count == 0 ||
        lotAreaIds.Any(areaId => areaId == Guid.Empty))
    {
        throw AppException.Conflict(
            "The crab lot contains invalid farming " +
            "area associations.");
    }

    var areaTargets = await new CrabLotStockingEligibilityGuard(_uow)
        .ResolveAreaTargetsAsync(lot.Id, acceptedInspection, ct);
    var canonicalContext = new EligibleCrabLotStockingContext(
        lot, acceptedInspection, areaTargets);

    if ((areaTargets is null && stockingAssignments.Count > 1) ||
        stockingAssignments.Select(item => item.FarmingAreaId).Distinct().Count() !=
            stockingAssignments.Count)
    {
        throw AppException.Conflict(
            "The crab lot contains conflicting canonical stocking assignments.");
    }

    foreach (var assignment in stockingAssignments)
    {
        CrabLotStockingAuthorizationGuard.ValidateCanonicalAssignment(
            assignment, canonicalContext, lotAreaIds);
    }

    // Registration progress describes the whole lot, including areas awaiting assignment.
    var assignmentTargets = stockingAssignments.ToDictionary(item => item.Id, item => item.TargetQuantity);
    var assignmentIds = assignmentTargets.Keys.ToArray();
    var decisions = await _uow.OperationLogs.FindAsync(log => log.EntityId.HasValue &&
        assignmentIds.Contains(log.EntityId.Value) && log.EntityType == "CrabLotStockingAssignment" &&
        log.Action == "StockingShortfallApproved", ct);
    var reduction = decisions.GroupBy(log => log.EntityId!.Value).Sum(group =>
        assignmentTargets[group.Key] - group.Min(log =>
            System.Text.Json.JsonSerializer.Deserialize<CrabLotStockingService.ShortfallDecision>(log.Details!)!.TargetQuantity));
    var progress = CrabLotRegistrationProgress.CreateAdjusted(
        acceptedInspection.TargetQuantity - reduction, registeredQuantity);

    return response with
    {
        ApprovedStockingShortfallQuantity = reduction,
        InboundStage = InboundLotStage.Resolve(lot.Status, response.AreaPlan, stockingAssignments, acceptedInspection.TargetQuantity),
        StockingAreasTotal = InboundLotStage.RequiredAreas(response.AreaPlan, stockingAssignments, acceptedInspection.TargetQuantity).Count,
        StockingAreasCompleted = stockingAssignments.Count(assignment => assignment.Status == CrabLotStockingAssignmentStatus.Completed),
        RegistrationTargetQuantity =
            progress.TargetQuantity,

        RegisteredQuantity =
            progress.RegisteredQuantity,

        RemainingQuantity =
            progress.RemainingQuantity
    };
}


    private async Task<Dictionary<Guid, int>> LoadPlacedCountsAsync(CancellationToken ct) =>
        await LoadPlacedCountsAsync(null, ct);

    private async Task<Dictionary<Guid, int>> LoadPlacedCountsAsync(
        HashSet<Guid>? scope,
        CancellationToken ct)
    {
        var crabs = await _uow.Crabs.GetAllAsync(ct);
        if (scope is not null)
        {
            var rows = (await _uow.FarmingRows.GetAllAsync(ct))
                .Where(row => scope.Contains(row.FarmingAreaId))
                .Select(row => row.Id)
                .ToHashSet();
            var boxIds = (await _uow.Boxes.GetAllAsync(ct))
                .Where(box => rows.Contains(box.FarmingRowId))
                .Select(box => box.Id)
                .ToHashSet();
            crabs = crabs.Where(crab => crab.BoxId is Guid boxId && boxIds.Contains(boxId));
        }
        return crabs.GroupBy(c => c.CrabLotId).ToDictionary(g => g.Key, g => g.Count());
    }

    private static CrabLotDto MapLot(
        CrabLot l,
        IReadOnlyDictionary<Guid, int> placed,
        IReadOnlyDictionary<Guid, List<Guid>>? links = null,
        HashSet<Guid>? scope = null)
    {
        placed.TryGetValue(l.Id, out var count);
        IReadOnlyList<Guid> allAreas = links is not null && links.TryGetValue(l.Id, out var found)
            ? found
            : Array.Empty<Guid>();
        var partial = scope is not null && allAreas.Any(areaId => !scope.Contains(areaId));
        IReadOnlyList<Guid> areas = scope is null
            ? allAreas
            : allAreas.Where(scope.Contains).ToArray();
        var displayedCount = !partial && l.ClosedAt is not null
            ? l.RegisteredCountAtClose ?? count
            : count;
        return new(
            l.Id,
            l.LotCode,
            string.IsNullOrWhiteSpace(l.Name) ? l.LotCode : l.Name,
            l.ImportDate,
            partial ? displayedCount : l.Quantity,
            displayedCount,
            partial ? null : l.SupplierName,
            partial ? null : l.TotalWeightKg,
            partial ? null : l.AverageWeightGram,
            partial ? null : l.WeightMinGram,
            partial ? null : l.WeightMaxGram,
            partial ? null : l.UnitPriceVndPerKg,
            partial ? null : l.CrabCostVnd,
            partial ? null : l.ShippingCostVnd,
            partial ? null : l.OtherCostVnd,
            partial ? null : l.TotalCostVnd,
            string.IsNullOrWhiteSpace(l.Condition) ? "Good" : l.Condition,
            partial ? 0 : l.DeadOnArrival,
            partial ? null : l.Notes,
            l.ClosedAt is not null
            ? "Closed"
            : partial
                ? IsCancelled(l.Status)
                    ? CrabLotStatuses.Cancelled
                    : count > 0
                        ? CrabLotStatuses.Allocating
                        : CrabLotStatuses.Pending
                : ResolveWorkflowStatus(l.Status),
            partial ? Array.Empty<string>() : JsonStringList.Parse(l.ImageUrlsJson),
            l.StockedAt,
            l.ClosedAt,
            partial ? null : l.UnmoltedCountAtClose,
            partial ? null : l.CloseDisposition,
            areas,
            partial,
            partial ? null : l.RegisteredCountAtClose,
            partial ? null : l.AliveCountAtClose,
            partial ? null : l.MoltedCountAtClose,
            partial ? null : l.HarvestedCountAtClose,
            partial ? null : l.DeadCountAtClose,
            partial ? null : l.UnstockedCountAtClose,
            partial ? null : l.MissingCountAtClose,
            partial ? null : ResolveWorkflowStatus(l.Status),
            TransportationMethod: partial ? null : l.TransportationMethod,
            OtherTransportationMethod: partial ? null : l.OtherTransportationMethod,
              ConcurrencyVersion: partial ? null : l.ConcurrencyVersion);
    }

    private async Task<List<Guid>> RequireCreateAreasAsync(
        CreateCrabLotRequest req,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var user = await _areas.CurrentUserAsync(ct);

        if (user is not null
            && user.Role != UserRole.FarmManager)
        {
            throw AppException.Forbidden(
                "Only Farm Managers can create crab lots.");
        }

        if (req.FarmingAreaId == Guid.Empty
            || req.FarmingAreaIds?.Any(
                id => id == Guid.Empty) == true)
        {
            throw AppException.BadRequest(
                "Farming area identifiers must not be empty.");
        }

        var requested = NormalizeAreaIds(
            req.FarmingAreaIds,
            req.FarmingAreaId);

        // Preserve the explicitly enabled legacy unit test path.
        // FarmAreaScope denies missing authentication context
        // in normal production execution.
        if (user is null)
        {
            return requested;
        }

        if (requested.Count == 0)
        {
            throw AppException.BadRequest(
                "A crab lot must be associated with at least one farming area.");
        }

        // Reuse the existing ownership and assignment authorization.
        await _areas.EnsureAllAssignedAsync(
            requested,
            ct);

        var source = _uow.FarmingAreas.Query();

        if (source is null)
        {
            throw new InvalidOperationException(
                "Farming area validation is unavailable.");
        }

        var activeAreaQuery = source
            .Where(area =>
                requested.Contains(area.Id)
                && area.IsActive
                && area.Status == FarmStatus.Active)
            .Select(area => area.Id);

        var activeAreaIds =
            activeAreaQuery.Provider
                is Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider
            ? await activeAreaQuery.ToListAsync(ct)
            : activeAreaQuery.ToList();

        var activeAreaIdSet = activeAreaIds.ToHashSet();

        if (requested.Any(
            id => !activeAreaIdSet.Contains(id)))
        {
            throw AppException.Conflict(
                "All farming areas associated with a new crab lot must be active.");
        }

        return requested;
    }

    private async Task ReplaceAreaLinksAsync(Guid lotId, IReadOnlyList<Guid>? areaIds, CancellationToken ct,
        IReadOnlyList<CrabLotAreaPlanDto>? plan = null)
    {
        var requested = NormalizeAreaIds(areaIds, null);
        if (_uow.CrabLotAreas is null) return;
        var current = (await _uow.CrabLotAreas.GetAllAsync(ct)).Where(link => link.CrabLotId == lotId).ToList();
        foreach (var link in current.Where(link => !requested.Contains(link.FarmingAreaId)))
            _uow.CrabLotAreas.Remove(link);
        var existing = current.Select(link => link.FarmingAreaId).ToHashSet();
        foreach (var link in current.Where(link => requested.Contains(link.FarmingAreaId)))
        {
            link.PlannedQuantity = plan?.FirstOrDefault(p => p.FarmingAreaId == link.FarmingAreaId)?.Quantity;
            _uow.CrabLotAreas.Update(link);
        }
        await AddAreaLinksAsync(lotId, requested.Where(id => !existing.Contains(id)), ct, plan);
    }

    private async Task<IReadOnlyList<Guid>> ValidateAreaLinkReplacementAsync(
        Guid lotId,
        IReadOnlyList<Guid> areaIds,
        IReadOnlyDictionary<Guid, List<Guid>> links,
        CancellationToken ct)
    {
        var requested = NormalizeAreaIds(areaIds, null);
        if (requested.Count == 0)
            throw AppException.BadRequest("Lô cua phải gắn với ít nhất một khu nuôi.");

        await _areas.EnsureAllAssignedAsync(requested, ct);
        var current = links.TryGetValue(lotId, out var linked)
            ? linked
            : new List<Guid>();
        var removed = current.Where(areaId => !requested.Contains(areaId)).ToHashSet();
        if (removed.Count == 0)
            return requested;

        var removedRowIds = (await _uow.FarmingRows.GetAllAsync(ct))
            .Where(row => removed.Contains(row.FarmingAreaId))
            .Select(row => row.Id)
            .ToHashSet();
        var removedBoxIds = (await _uow.Boxes.GetAllAsync(ct))
            .Where(box => removedRowIds.Contains(box.FarmingRowId))
            .Select(box => box.Id)
            .ToHashSet();
        var lotCrabs = (await _uow.Crabs.FindAsync(crab => crab.CrabLotId == lotId, ct)).ToList();
        var crabIds = lotCrabs.Select(crab => crab.Id).ToHashSet();

        var hasCurrentCrab = lotCrabs.Any(
            crab => crab.BoxId is Guid boxId && removedBoxIds.Contains(boxId));
        var hasAllocationHistory = (await _uow.CrabBoxAllocations.GetAllAsync(ct)).Any(
            item => crabIds.Contains(item.CrabId) && removedBoxIds.Contains(item.BoxId));
        var hasMoltingHistory = (await _uow.MoltingRecords.GetAllAsync(ct)).Any(
            item => crabIds.Contains(item.CrabId)
                && item.BoxId is Guid boxId
                && removedBoxIds.Contains(boxId));
        var hasMortalityHistory = (await _uow.CrabMortalityRecords.GetAllAsync(ct)).Any(
            item => crabIds.Contains(item.CrabId)
                && item.BoxId is Guid boxId
                && removedBoxIds.Contains(boxId));
        var hasHarvestHistory = (await _uow.HarvestLines.GetAllAsync(ct)).Any(
            item => item.CrabId is Guid crabId
                && crabIds.Contains(crabId)
                && item.BoxId is Guid boxId
                && removedBoxIds.Contains(boxId));

        if (hasCurrentCrab
            || hasAllocationHistory
            || hasMoltingHistory
            || hasMortalityHistory
            || hasHarvestHistory)
        {
            throw AppException.Conflict(
                "Không thể bỏ khu khỏi lô vì khu còn cua hoặc lịch sử nghiệp vụ của lô.");
        }

        return requested;
    }

    private async Task AddAreaLinksAsync(Guid lotId, IEnumerable<Guid> areaIds, CancellationToken ct,
        IReadOnlyList<CrabLotAreaPlanDto>? plan = null)
    {
        if (_uow.CrabLotAreas is null) return;
        foreach (var areaId in areaIds.Distinct())
        {
            await _uow.CrabLotAreas.AddAsync(new CrabLotArea
            {
                CrabLotId = lotId,
                FarmingAreaId = areaId,
                PlannedQuantity = plan?.FirstOrDefault(item => item.FarmingAreaId == areaId)?.Quantity
            }, ct);
        }
    }

    private async Task<HashSet<Guid>?> EnsureLotReadAsync(
        IReadOnlyDictionary<Guid, List<Guid>> links,
        Guid lotId,
        CancellationToken ct)
    {
        var scope = await _areas.AreaIdsAsync(ct);
        if (scope is null) return null;
        if (!LinksOverlap(links, lotId, scope))
            throw AppException.Forbidden("Bạn không được phân công khu của lô này.");
        return scope;
    }

    private async Task EnsureLotManageAsync(
        IReadOnlyDictionary<Guid, List<Guid>> links,
        Guid lotId,
        CancellationToken ct)
    {
        var scope = await _areas.AreaIdsAsync(ct);
        if (scope is null) return;
        if (!links.TryGetValue(lotId, out var lotAreas) || lotAreas.Count == 0)
            throw AppException.Forbidden("Lô cua chưa có khu nuôi hợp lệ để quản lý.");
        if (lotAreas.Any(areaId => !scope.Contains(areaId)))
            throw AppException.Forbidden(
                "Bạn phải được phân công tất cả khu của Crab Lot để quản lý toàn lô.");
    }

    private static bool LinksOverlap(
        IReadOnlyDictionary<Guid, List<Guid>> links, Guid lotId, HashSet<Guid> scope) =>
        links.TryGetValue(lotId, out var areas) && areas.Any(scope.Contains);

    private async Task<Dictionary<Guid, List<Guid>>> LoadLinksAsync(CancellationToken ct)
    {
        if (_uow.CrabLotAreas is null)
            return new Dictionary<Guid, List<Guid>>();
        var rows = await _uow.CrabLotAreas.GetAllAsync(ct);
        return rows
            .GroupBy(link => link.CrabLotId)
            .ToDictionary(group => group.Key, group => group.Select(link => link.FarmingAreaId).Distinct().ToList());
    }

    private static List<Guid> NormalizeAreaIds(IReadOnlyList<Guid>? many, Guid? one)
    {
        var ids = new List<Guid>();
        if (many is not null)
            ids.AddRange(many.Where(id => id != Guid.Empty));
        if (one is Guid single && single != Guid.Empty && !ids.Contains(single))
            ids.Add(single);
        return ids.Distinct().ToList();
    }

    /// <summary>
    /// Prevents generic lot updates from changing workflow-controlled
    /// properties. Unchanged values are accepted for API compatibility.
    /// </summary>
    private static void EnsureWorkflowFieldsUnchanged(
        CrabLot lot,
        UpdateCrabLotRequest request)
    {
        if (request.Status is not null)
        {
            var currentStatus =
                CrabLotStatuses.Normalize(lot.Status);

            var requestedStatus =
                CrabLotStatuses.Normalize(request.Status);

            if (requestedStatus is null)
            {
                throw AppException.BadRequest(
                    "Invalid crab lot workflow status.");
            }

            if (currentStatus is null)
            {
                throw AppException.Conflict(
                    "The crab lot has an unsupported workflow status.");
            }

            if (!string.Equals(
                    currentStatus,
                    requestedStatus,
                    StringComparison.Ordinal))
            {
                throw AppException.Conflict(
                    "Crab lot status can only be changed " +
                    "through dedicated workflow operations.");
            }
        }

        if (request.StockedAt.HasValue
            && request.StockedAt != lot.StockedAt)
        {
            throw AppException.Conflict(
                "StockedAt can only be changed " +
                "through the stocking workflow.");
        }
    }


    /// <summary>
    /// Determines whether the crab lot already has an inspection
    /// assignment that must be preserved.
    ///
    /// The existence of an assignment is sufficient to protect
    /// inbound data and inspection responsibility.
    /// </summary>
    private async Task<bool> HasInspectionAssignmentAsync(
        Guid crabLotId,
        CancellationToken ct)
    {
        return await _uow.CrabLotInspectionAssignments.AnyAsync(
            assignment => assignment.CrabLotId == crabLotId, ct)
            || await _uow.CrabLotAreaInspections.AnyAsync(x => x.CrabLotId == crabLotId, ct);
    }


/// <summary>
/// Prevents canonical inbound crab lots from being closed
/// before their stocking workflow has completed.
///
/// Legacy lots without canonical inspection or stocking
/// assignments retain the existing closure behavior.
///
/// Completing stocking does not automatically close a lot.
/// Closure remains an independent lifecycle operation.
/// </summary>
private async Task<int> ResolveStockingTargetForClosureAsync(
    CrabLot lot,
    CancellationToken ct)
{
    ArgumentNullException.ThrowIfNull(lot);

    ct.ThrowIfCancellationRequested();

    if (lot.Id == Guid.Empty)
    {
        throw AppException.Conflict(
            "The crab lot contains an invalid identifier.");
    }

    // Resolve whether the lot participates in the
    // canonical inbound inspection workflow.
    var hasInspectionAssignment =
        await HasInspectionAssignmentAsync(
            lot.Id,
            ct);

    // Load stocking assignments independently so that
    // inconsistent stocking records cannot be treated
    // as ordinary legacy lots.
    var stockingAssignments =
        (await _uow.CrabLotStockingAssignments.FindAsync(
            assignment => assignment.CrabLotId == lot.Id,
            ct))
        .ToList();

    // Preserve existing closure behavior for legacy lots.
    // Legacy lots retain their declared live quantity target.
if (!hasInspectionAssignment &&
    stockingAssignments.Count == 0)
{
    // A summary without canonical workflow provenance
    // must not be accepted through the legacy fallback.
    var hasStockingSummary =
        await _uow.CrabLotStockingSummaries.AnyAsync(
            summary => summary.CrabLotId == lot.Id,
            ct);

    if (hasStockingSummary)
    {
        throw AppException.Conflict(
            "The legacy crab lot contains inconsistent " +
            "stocking summary records.");
    }

    return Math.Max(
        0,
        lot.Quantity - lot.DeadOnArrival);
}

    // A canonical stocking assignment requires an
    // existing canonical inspection assignment.
    if (!hasInspectionAssignment)
    {
        throw AppException.Conflict(
            "The stocking assignment does not have " +
            "a corresponding canonical inspection.");
    }

    // A lot participating in the inbound workflow
    // cannot be closed before stocking is assigned
    // and completed.
    if (stockingAssignments.Count == 0)
    {
        throw AppException.Conflict(
            "The crab lot stocking workflow must be " +
            "completed before the lot can be closed.");
    }

    // Direct confirmation has its own audit provenance; legacy lots retain
    // the original approved-summary requirement.
    if (lot.Status == CrabLotStatuses.Completed &&
        stockingAssignments.All(a => a.Status == CrabLotStockingAssignmentStatus.Completed) &&
        await _uow.OperationLogs.AnyAsync(log => log.EntityType == "CrabLot" &&
            log.EntityId == lot.Id && log.Action == "ConfirmStockingAreaCompletion" &&
            log.Details != null && log.Details.Contains("LotCompleted=True"), ct))
    {
        var accepted = await new CrabLotAcceptedInspectionResolver(_uow).ResolveAsync(lot, ct);
        var areaTargets = await new CrabLotStockingEligibilityGuard(_uow)
            .ResolveAreaTargetsAsync(lot.Id, accepted, ct);
        var areaIds = (await _uow.CrabLotAreas.FindAsync(x => x.CrabLotId == lot.Id, ct))
            .Select(link => link.FarmingAreaId).ToArray();
        var eligibility = new EligibleCrabLotStockingContext(lot, accepted, areaTargets);
        if (stockingAssignments.Select(x => x.FarmingAreaId).Distinct().Count() != stockingAssignments.Count ||
            stockingAssignments.Sum(x => (long)x.TargetQuantity) != accepted.TargetQuantity ||
            lot.StockedAt is null || stockingAssignments.Any(x => x.StartedAt is null) ||
            stockingAssignments.Min(x => x.StartedAt) != lot.StockedAt)
            throw AppException.Conflict("Dữ liệu hoàn thành thả cua không hợp lệ.");

        foreach (var item in stockingAssignments)
            CrabLotStockingAuthorizationGuard.ValidateCanonicalAssignment(item, eligibility, areaIds);
        return accepted.TargetQuantity;
    }

    if (stockingAssignments.Count > 1)
    {
        // A multi-area lot has one canonical assignment per area and one
        // lot-wide summary anchored to the assignment that generated it.
        var inspection = await new CrabLotAcceptedInspectionResolver(_uow)
            .ResolveAsync(lot, ct);
        var links = (await _uow.CrabLotAreas.FindAsync(x => x.CrabLotId == lot.Id, ct)).ToList();
        var areaIds = links.Select(x => x.FarmingAreaId).ToList();
        var eligibility = new EligibleCrabLotStockingContext(lot, inspection,
            links.Where(x => x.PlannedQuantity > 0).ToDictionary(x => x.FarmingAreaId, x => x.PlannedQuantity!.Value));
        if (areaIds.Count != stockingAssignments.Count ||
            areaIds.Distinct().Count() != areaIds.Count ||
            stockingAssignments.Select(x => x.FarmingAreaId).Distinct().Count() != stockingAssignments.Count ||
            links.Any(x => x.PlannedQuantity is null or <= 0) ||
            links.Sum(x => x.PlannedQuantity ?? 0) != inspection.TargetQuantity ||
            stockingAssignments.Any(x => x.Status != CrabLotStockingAssignmentStatus.Completed ||
                x.StartedAt is null || x.StartedAt.Value.Kind != DateTimeKind.Utc ||
                x.AssignedAt == default || x.AssignedAt.Kind != DateTimeKind.Utc ||
                x.StartedAt < x.AssignedAt) ||
            lot.Status != CrabLotStatuses.Completed ||
            lot.StockedAt is null || lot.StockedAt.Value.Kind != DateTimeKind.Utc ||
            stockingAssignments.Min(x => x.StartedAt) != lot.StockedAt)
            throw AppException.Conflict("The multi-area stocking completion is inconsistent.");

        foreach (var item in stockingAssignments)
            CrabLotStockingAuthorizationGuard.ValidateCanonicalAssignment(item, eligibility, areaIds);

        var summaries = (await _uow.CrabLotStockingSummaries.FindAsync(x => x.CrabLotId == lot.Id, ct)).ToArray();
        var anchor = stockingAssignments.SingleOrDefault(x =>
            summaries.Length > 0 && x.Id == summaries[0].StockingAssignmentId);
        if (anchor is null)
            throw AppException.Conflict("The crab lot requires a canonical approved stocking summary.");
        var multiAreaRevisions = CrabLotStockingSummaryRevisionResolver.Resolve(lot, anchor, summaries);
        if (multiAreaRevisions.ApprovedSummary is null)
            throw AppException.Conflict("The crab lot requires an approved stocking summary before it can be closed.");
        return stockingAssignments.Sum(x => x.TargetQuantity);
    }

    // Fail closed when persisted assignment uniqueness
    // is inconsistent.
    if (stockingAssignments.Count != 1)
    {
        throw AppException.Conflict(
            "The crab lot contains conflicting " +
            "canonical stocking assignments.");
    }

    var assignment = stockingAssignments[0];

    // Reject unfinished stocking workflows.
    if (assignment.Status !=
        CrabLotStockingAssignmentStatus.Completed)
    {
        throw AppException.Conflict(
            "The crab lot cannot be closed while " +
            "its stocking assignment is unfinished.");
    }

    // The completed assignment must correspond to
    // a completed inbound stocking workflow.
    if (!string.Equals(
            lot.Status,
            CrabLotStatuses.Completed,
            StringComparison.Ordinal))
    {
        throw AppException.Conflict(
            "The crab lot and stocking assignment " +
            "contain inconsistent completion states.");
    }

    // Revalidate the canonical accepted inspection.
    //
    // Do not use pre-start eligibility validation
    // because completed stocking may contain
    // registered crabs and populated start timestamps.
    var inspectionResolver =
        new CrabLotAcceptedInspectionResolver(_uow);

    var acceptedInspection =
        await inspectionResolver.ResolveAsync(
            lot,
            ct);

    var lotAreaLinks =
        (await _uow.CrabLotAreas.FindAsync(
            link => link.CrabLotId == lot.Id,
            ct))
        .ToList();

    if (lotAreaLinks.Count == 0 ||
        lotAreaLinks.Any(
            link =>
                link.CrabLotId != lot.Id ||
                link.FarmingAreaId == Guid.Empty))
    {
        throw AppException.Conflict(
            "The crab lot contains invalid farming " +
            "area associations.");
    }

    var lotAreaIds =
        lotAreaLinks
            .Select(link => link.FarmingAreaId)
            .Distinct()
            .ToList();

    // Reuse canonical stocking reference validation
    // without requiring pre-start eligibility.
    var canonicalContext =
        new EligibleCrabLotStockingContext(
            lot,
            acceptedInspection);

    CrabLotStockingAuthorizationGuard
        .ValidateCanonicalAssignment(
            assignment,
            canonicalContext,
            lotAreaIds);

    // A completed stocking assignment must have
    // valid and consistent actual start timestamps.
    if (assignment.StartedAt
            is not DateTime startedAt ||
        lot.StockedAt
            is not DateTime stockedAt ||
        startedAt == default ||
        stockedAt == default ||
        startedAt.Kind != DateTimeKind.Utc ||
        stockedAt.Kind != DateTimeKind.Utc ||
        assignment.AssignedAt == default ||
        assignment.AssignedAt.Kind != DateTimeKind.Utc ||
        startedAt < assignment.AssignedAt ||
        startedAt != stockedAt)
    {
        throw AppException.Conflict(
            "The crab lot and completed stocking " +
            "assignment contain inconsistent " +
            "stocking timestamps.");
    }

    ct.ThrowIfCancellationRequested();

    // Resolve every related summary revision, including
    // inconsistent lot or assignment references.
    var existingSummaries =
        (await _uow.CrabLotStockingSummaries.FindAsync(
            summary =>
                summary.CrabLotId == lot.Id ||
                summary.StockingAssignmentId == assignment.Id,
            ct))
        .ToArray();

    // Closure depends on the historical approval decision,
    // not the freshness of the original stocking payload
    // against subsequent operational data.
    var revisions =
        CrabLotStockingSummaryRevisionResolver.Resolve(
            lot,
            assignment,
            existingSummaries);

    if (revisions.ApprovedSummary is null)
    {
        throw AppException.Conflict(
            "The crab lot requires an approved stocking " +
            "summary before it can be closed.");
    }

    ct.ThrowIfCancellationRequested();

// The assignment target has already been validated
// against the canonical accepted inspection.
return assignment.TargetQuantity;
}


    private static DateTime NormalizeImportDate(DateTime? value)
    {
        if (!value.HasValue || value.Value == default)
            return DateTime.UtcNow;

        var importDate = value.Value;

        return importDate.Kind switch
        {
            DateTimeKind.Utc => importDate,

            DateTimeKind.Local => importDate.ToUniversalTime(),

            DateTimeKind.Unspecified =>
                DateTime.SpecifyKind(importDate, DateTimeKind.Utc),

            _ => throw AppException.BadRequest(
                "Invalid import date.")
        };
    }

    private static void ValidateInboundWeightConsistency(
        int quantity, decimal? totalKg, decimal? minimum, decimal? maximum,
        bool requireTotal)
    {
        const decimal maxGramPerCrab = 1000m;
        if (requireTotal && totalKg is not > 0m)
            throw AppException.BadRequest("Tổng trọng lượng phải lớn hơn 0.");

        if (minimum > maxGramPerCrab || maximum > maxGramPerCrab)
            throw AppException.BadRequest(
                "Trọng lượng mỗi cua không được vượt 1.000 g.");

        if (minimum is > 0m && maximum is > 0m && minimum > maximum)
            throw AppException.BadRequest(
                "Trọng lượng tối thiểu không được lớn hơn tối đa.");

        if (quantity <= 0 || totalKg is not > 0m) return;

        var totalGram = totalKg.Value * 1000m;
        if (totalGram > quantity * maxGramPerCrab)
            throw AppException.BadRequest(
                "Tổng trọng lượng không được vượt 1.000 g × số lượng cua.");
        if (minimum is > 0m && totalGram < quantity * minimum.Value)
            throw AppException.BadRequest(
                "Trọng lượng trung bình thấp hơn mức tối thiểu.");
        if (maximum is > 0m && totalGram > quantity * maximum.Value)
            throw AppException.BadRequest(
                "Trọng lượng trung bình cao hơn mức tối đa.");
    }

    private static (string? Method, string? Other) ValidateTransportation(string? method, string? other)
    {
        method = TrimOrNull(method);
        other = TrimOrNull(other);
        if (method is not null && method is not ("Xe lạnh" or "Xe thường" or "Xe bồn nước" or "Thuyền" or "Khác"))
            throw AppException.BadRequest("Phương thức vận chuyển không hợp lệ.");
        if (method != "Khác") return (method, null);
        if (other is null || other.Length > 128 || other.Any(char.IsControl))
            throw AppException.BadRequest("Nhập phương thức khác, tối đa 128 ký tự.");
        return (method, other);
    }

    private static void RequireCreateWeightPrecision(decimal? value, int scale, string label)
    {
        if (value.HasValue && decimal.Round(value.Value, scale) != value.Value)
            throw AppException.BadRequest($"{label} chỉ hỗ trợ tối đa {scale} chữ số thập phân.");
    }

    private static decimal? NormalizeInboundDecimal(
        decimal? value,
        string fieldName,
        int scale,
        decimal maximum,
        bool zeroAsNull = false)
    {
        if (!value.HasValue)
            return null;

        if (value.Value < 0m)
        {
            throw AppException.BadRequest(
                $"{fieldName} cannot be negative.");
        }

        if (zeroAsNull && value.Value == 0m)
            return null;

        var normalized = Math.Round(
            value.Value,
            scale,
            MidpointRounding.AwayFromZero);

        if (normalized > maximum)
        {
            throw AppException.BadRequest(
                $"{fieldName} exceeds the supported numeric range.");
        }

        if (zeroAsNull
            && value.Value > 0m
            && normalized == 0m)
        {
            throw AppException.BadRequest(
                $"{fieldName} is below the supported numeric precision.");
        }

        return normalized;
    }

    private static void RecalcDerived(CrabLot lot)
    {
        if (lot.TotalWeightKg is > 0 && lot.Quantity > 0)
            lot.AverageWeightGram = Math.Round(lot.TotalWeightKg.Value * 1000m / lot.Quantity, 2);

        lot.CrabCostVnd = lot.UnitPriceVndPerKg is > 0 && lot.TotalWeightKg is > 0
            ? Math.Round(lot.UnitPriceVndPerKg.Value * lot.TotalWeightKg.Value, 0)
            : null;
        lot.TotalCostVnd = (lot.CrabCostVnd ?? 0)
            + (lot.ShippingCostVnd ?? 0)
            + (lot.OtherCostVnd ?? 0);
        if (lot.TotalCostVnd == 0 && lot.CrabCostVnd is null)
            lot.TotalCostVnd = null;
    }

    private static void ValidateDerivedAmounts(CrabLot lot)
    {
        const decimal maximumAverageWeight =
            99_999_999.99m;

        const decimal maximumCost =
            999_999_999_999.99m;

        if (lot.AverageWeightGram > maximumAverageWeight)
        {
            throw AppException.BadRequest(
                "Calculated average weight exceeds the supported numeric range.");
        }

        if (lot.CrabCostVnd > maximumCost)
        {
            throw AppException.BadRequest(
                "Calculated crab cost exceeds the supported numeric range.");
        }

        if (lot.TotalCostVnd > maximumCost)
        {
            throw AppException.BadRequest(
                "Calculated total cost exceeds the supported numeric range.");
        }
    }

    private async Task<string> AllocateLotCodeAsync(DateTime importDate, CancellationToken ct)
    {
        for (var i = 0; i < 8; i++)
        {
            var code = await PeekNextLotCodeAsync(importDate, ct);
            if (!await _uow.CrabLots.AnyAsync(l => l.LotCode == code, ct))
                return code;
        }
        throw AppException.Conflict("Could not allocate a unique lot code. Retry.");
    }

    private async Task<string> PeekNextLotCodeAsync(
        DateTime importDate,
        CancellationToken ct)
    {
        var day = NormalizeImportDate(importDate).AddHours(7).Date;

        var prefix = $"LOT-{day:yyyyMMdd}-";

        var lots = await _uow.CrabLots.GetAllAsync(ct);

        var max = 0;

        foreach (var lot in lots)
        {
            if (!lot.LotCode.StartsWith(
                    prefix,
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var suffix = lot.LotCode[prefix.Length..];

            if (int.TryParse(suffix, out var number)
                && number > max)
            {
                max = number;
            }
        }

        if (max == int.MaxValue)
        {
            throw AppException.Conflict(
                "The lot code sequence for this import date is exhausted.");
        }

        return $"{prefix}{(max + 1):D3}";
    }

    /// <summary>
    /// Resolves the persisted workflow status without deriving
    /// completion from the number of registered crabs.
    /// </summary>
    private static string ResolveWorkflowStatus(string stored)
    {
        return CrabLotStatuses.Normalize(stored) ?? stored;
    }

    private static bool IsCancelled(string? raw) =>
    CrabLotStatuses.Normalize(raw)
        == CrabLotStatuses.Cancelled;

    private static bool IsLiving(CrabStatus status) =>
        status is CrabStatus.Alive or CrabStatus.Molting or CrabStatus.Quarantined;

    private static string ParseCreateCondition(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "Good";

        var key = raw.Trim()
            .ToLowerInvariant()
            .Replace(" ", "", StringComparison.Ordinal);

        return key switch
        {
            "good" or
            "tot" or
            "t\u1ED1t" => "Good",

            "average" or
            "medium" or
            "trungbinh" or
            "trungb\u00ECnh" => "Average",

            "problem" or
            "bad" or
            "covande" or
            "c\u00F3v\u1EA5n\u0111\u1EC1" => "Problem",

            _ => throw AppException.BadRequest(
                "Condition must be Good, Average, or Problem.")
        };
    }

    private static string ParseCondition(string? raw)
    {
        var key = (raw ?? "").Trim().ToLowerInvariant()
            .Replace(" ", "", StringComparison.Ordinal);
        return key switch
        {
            "average" or "medium" or "trungbinh" or "trungbình" => "Average",
            "problem" or "bad" or "covande" or "cóvấnđề" => "Problem",
            _ => "Good"
        };
    }

    private static string ValidateSupplierName(string? value)
    {
        if (value?.Any(char.IsControl) == true)
            throw AppException.BadRequest("Nhà cung cấp không được chứa ký tự điều khiển.");
        var name = value?.Trim() ?? "";
        if (name.Length == 0)
            throw AppException.BadRequest("Vui lòng nhập nhà cung cấp.");
        if (name.Length > 128)
            throw AppException.BadRequest("Tên nhà cung cấp không được vượt quá 128 ký tự.");
        return name;
    }

    private static string? TrimOrNull(string? v)
        => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

}

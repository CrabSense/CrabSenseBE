using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Services;

public sealed partial class CrabLotStockingService
{
    /// <summary>
    /// Registers one or more crabs atomically within the
    /// currently authorized stocking assignment.
    /// </summary>
    public async Task<ApiResponse<CrabLotRegistrationResultDto>>
        RegisterCrabsAsync(
            Guid crabLotId,
            RegisterCrabLotCrabsRequest request,
            CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        Guid registeredBy = Guid.Empty;
        Guid[] team = [];
        var response = await ExecuteStockingMutationAsync(
            transactionCt => RegisterCrabsCoreAsync(
                crabLotId,
                request,
                (actorId, staffIds) => { registeredBy = actorId; team = staffIds; },
                transactionCt),
            ct);

        if (response.Success && response.Data is { } result && team.Length > 1)
        {
            await NotifyStockingTeammatesAsync(
                NotificationTypeCodes.CrabLotStockingProgressUpdated,
                "Tiến độ phân hộp của khu đã cập nhật.",
                result.AssignmentId, result.FarmingAreaId, team, registeredBy);
        }

        return response;
    }

    private async Task<ApiResponse<CrabLotRegistrationResultDto>>
        RegisterCrabsCoreAsync(
            Guid crabLotId,
            RegisterCrabLotCrabsRequest request,
            Action<Guid, Guid[]> recordRegistrationTeam,
            CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // Validate the complete request before any mutation.
        var mode = ValidateRegistrationRequest(request);

        var items = request.Items.ToArray();

        // Resolve current authorization and registration progress.
        var context = await _registrationGuard
            .RequireRegistrationAsync(
                crabLotId,
                items.Length,
                request.ExpectedLotVersion!.Value,
                request.ExpectedAssignmentVersion!.Value,
                ct);

        var lot = context.Stocking.Lot;
        var assignment = context.Stocking.Assignment;
        var staff = context.Stocking.Staff;
        var decision = await GetShortfallDecisionAsync(assignment.Id, ct);
        var targetQuantity = decision?.TargetQuantity ?? context.TargetQuantity;
        var remainingAfterOperation = targetQuantity - context.RegisteredQuantityAfterOperation;
        if (remainingAfterOperation < 0)
            throw AppException.Conflict("Số cua đăng ký vượt chỉ tiêu đã điều chỉnh của khu.");

        // Resolve all required boxes before creating any crab.
        var boxes = await _boxAllocator.AllocateAsync(
            context,
            mode,
            items.Select(item => item.BoxId).ToArray(),
            request.FarmingRowId,
            ct, request.StockingHoldId);

        // Allocate distinct candidate identities for the entire batch.
        var codes = await CrabCodeAllocator
            .AllocateRegistrationBatchAsync(
                _uow,
                items.Length,
                ct);

        if (boxes.Count != items.Length ||
            codes.Count != items.Length)
        {
            throw AppException.Conflict(
                "The registration allocation result is inconsistent.");
        }

        var now = DateTime.UtcNow;

        var registeredCrabs = new List<RegisteredCrabDto>(
            items.Length);

        // Persist all registration records in the same transaction.
        for (var index = 0; index < items.Length; index++)
        {
            ct.ThrowIfCancellationRequested();

            var result = await PersistRegisteredCrabAsync(
                lot.Id,
                assignment.Id,
                staff,
                items[index],
                boxes[index],
                codes[index],
                mode,
                now,
                ct);

            registeredCrabs.Add(result);
        }

        // Advance both workflow versions exactly once per request.
        MarkRegistrationProgress(
            context,
            staff.Id,
            now);

        await WriteStockingAuditAsync(
            staff.Id,
            "REGISTER_STOCKING_CRABS",
            lot,
            assignment,
            $"AllocationMode={mode}; " +
            $"RegisteredInOperation={items.Length}; " +
            $"RegisteredBefore={context.RegisteredQuantity}; " +
            $"RegisteredAfter={context.RegisteredQuantityAfterOperation}; " +
            $"Remaining={remainingAfterOperation};",
            ct);

        // Save every tracked mutation together.
        await _uow.SaveChangesAsync(ct);

        recordRegistrationTeam(staff.Id, assignment.ActiveStaffUserIds ?? [assignment.AssignedStaffUserId]);
        return ApiResponse<CrabLotRegistrationResultDto>.Ok(
            new CrabLotRegistrationResultDto
            {
                CrabLotId = lot.Id,
                AssignmentId = assignment.Id,
                FarmingAreaId = assignment.FarmingAreaId,

                TargetQuantity = targetQuantity,

                RegisteredQuantity =
                    context.RegisteredQuantityAfterOperation,

                RemainingQuantity =
                    remainingAfterOperation,

                RegisteredInOperation = items.Length,

                LotStatus = lot.Status,

                AssignmentStatus =
                    assignment.Status.ToString(),

                StockedAt = lot.StockedAt,

                LotConcurrencyVersion =
                    lot.ConcurrencyVersion,

                AssignmentConcurrencyVersion =
                    assignment.ConcurrencyVersion,

                Crabs = registeredCrabs.AsReadOnly()
            },
            "Crab registration completed successfully.");
    }

    /// <summary>
    /// Validates registration input independently of API model validation.
    /// </summary>
    private static CrabLotBoxAllocationMode
        ValidateRegistrationRequest(
            RegisterCrabLotCrabsRequest request)
    {
        if (!request.ExpectedLotVersion.HasValue ||
            !request.ExpectedAssignmentVersion.HasValue)
        {
            throw AppException.BadRequest(
                "Both expected concurrency versions are required.");
        }

        if (request.ExpectedAssignmentVersion.Value < 0)
        {
            throw AppException.BadRequest(
                "The expected assignment version cannot be negative.");
        }

        if (request.Items is null ||
            request.Items.Count < 1 ||
            request.Items.Count >
                CrabLotStockingRegistrationGuard.MaxBatchSize)
        {
            throw AppException.BadRequest(
                $"Registration requires between 1 and " +
                $"{CrabLotStockingRegistrationGuard.MaxBatchSize} crabs.");
        }

        var mode = request.AllocationMode?
            .Trim()
            .ToLowerInvariant() switch
        {
            "manual" => CrabLotBoxAllocationMode.Manual,
            "automatic" => CrabLotBoxAllocationMode.Automatic,

            _ => throw AppException.BadRequest(
                "AllocationMode must be Manual or Automatic.")
        };

        var usedImages = new HashSet<Guid>();
        foreach (var item in request.Items)
        {
            if (item is null)
            {
                throw AppException.BadRequest(
                    "Registration items cannot be null.");
            }

            var condition = item.InitialCondition?.Trim();
            if (condition is not ("Khỏe" or "Yếu" or "Bị thương"))
                throw AppException.BadRequest("Chọn tình trạng lúc thả: Khỏe, Yếu hoặc Bị thương.");
            if (condition == "Bị thương" && string.IsNullOrWhiteSpace(item.Notes))
                throw AppException.BadRequest("Ghi rõ thương tích của cua trong ô Ghi chú.");

            if (item.ImageUrls is null || item.ImageUrls.Count is < 1 or > 5)
                throw AppException.BadRequest("Mỗi cua cần từ 1 đến 5 ảnh.");
            foreach (var url in item.ImageUrls)
            {
                if (!MediaReferenceGuard.TryParseContentId(url, out var imageId) ||
                    url != MediaReferenceGuard.ContentUrl(imageId) || !usedImages.Add(imageId))
                    throw AppException.BadRequest("Ảnh cua không hợp lệ hoặc bị trùng.");
            }

            if (item.WeightGram is null or <= 0)
                throw AppException.BadRequest("Trọng lượng phải lớn hơn 0.");
            if (item.WeightGram > 1000m)
                throw AppException.BadRequest("Trọng lượng không được vượt 1.000 g/con.");
            if (item.CarapaceWidthMm is null or <= 0)
                throw AppException.BadRequest("Chiều rộng mai phải lớn hơn 0.");
            if (item.CarapaceLengthMm is null or <= 0)
                throw AppException.BadRequest("Chiều dài mai phải lớn hơn 0.");
            if (item.CarapaceWidthMm > 500m || item.CarapaceLengthMm > 500m)
                throw AppException.BadRequest("Kích thước mai không được vượt 500 mm.");

            // Keep canonical registration and correction
            // measurement precision consistent.
            CrabLotRegistrationCorrectionRules
                .ValidateCanonicalMeasurementPrecision(
                    item.WeightGram!.Value,
                    item.CarapaceWidthMm!.Value,
                    item.CarapaceLengthMm!.Value);

            if (item.CrabType?.Trim().Length > 100 ||
                item.InitialCondition?.Trim().Length > 100 ||
                item.Notes?.Trim().Length > 1000)
            {
                throw AppException.BadRequest(
                    "Registration item text exceeds the permitted length.");
            }
        }

        return mode;
    }

    /// <summary>
    /// Creates one crab and its related persistence records.
    /// Does not save changes or open a transaction independently.
    /// </summary>
    private async Task<RegisteredCrabDto>
        PersistRegisteredCrabAsync(
            Guid crabLotId,
            Guid assignmentId,
            AppUser staff,
            CrabLotRegistrationItem item,
            Box box,
            string code,
            CrabLotBoxAllocationMode mode,
            DateTime now,
            CancellationToken ct)
    {
        // The allocator has already validated persisted occupancy.
        // Also reject inconsistent tracked box state.
        if (!CrabRegistrationRules.IsPhysicallyEmptyBox(box))
        {
            throw AppException.Conflict(
                "The selected registration box is no longer empty.");
        }
        // Allocate stable identities for the original registration
// history records before creating the crab.

var initialAllocationId = Guid.NewGuid();
var initialWeightHistoryId = Guid.NewGuid();

        var crab = new Crab
        {
            Id = Guid.NewGuid(),

            CrabLotId = crabLotId,
            InitialStockingAssignmentId = assignmentId,
            BoxId = box.Id,

            Code = code,
            QrCode = CrabRegistrationIdentity.CreateQrCode(code),
            Tag = code,

            CrabType = NormalizeRegistrationText(item.CrabType),
InitialCrabType = NormalizeRegistrationText(item.CrabType),

Gender = CrabConditions.ParseGender(item.Gender),
InitialGender = CrabConditions.ParseGender(item.Gender),

            WeightGram = item.WeightGram,
            InitialWeightGram = item.WeightGram,

            CarapaceWidthMm = item.CarapaceWidthMm,
            CarapaceLengthMm = item.CarapaceLengthMm,

            InitialCondition =
                NormalizeRegistrationText(item.InitialCondition),

            Notes = NormalizeRegistrationText(item.Notes),
InitialRegistrationNotes =
    NormalizeRegistrationText(item.Notes),

InitialBoxAllocationId = initialAllocationId,
InitialWeightHistoryId = initialWeightHistoryId,

InitialRegistrationDataVersion = 1,

            Status = CrabStatus.Alive,
            Condition = CrabCondition.Normal,
            MoltingStage = "hard-shell",

            StockedAt = now,
            CreatedAt = now
        };

        await _uow.Crabs.AddAsync(crab, ct);
        crab.ImageUrlsJson = JsonStringList.Serialize(item.ImageUrls);
        await MediaReferenceGuard.BindCrabAsync(_uow, _areas, crab, item.ImageUrls, ct, stockingPhotos: true);

        // Create the canonical traceability QR record.
        var qr = CrabRegistrationIdentity
            .CreateTraceabilityRecord(
                crab,
                box.Id);

        qr.CreatedAt = now;

        await _uow.QrCodes.AddAsync(qr, ct);

        await _uow.CrabBoxAllocations.AddAsync(new CrabBoxAllocation
        {
            Id = initialAllocationId,
            CrabId = crab.Id,
            BoxId = box.Id,
            StartTime = now,
            CreatedAt = now,
            Notes = "Initial stocking"
        }, ct);

        var previousBoxStatus = box.Status;
        box.Status = "active";
        ClearStockingHold(box);
        box.IsOccupied = true;
        box.UpdatedAt = now;
        _uow.Boxes.Update(box);

        await _uow.BoxStatusHistories.AddAsync(new BoxStatusHistory
        {
            BoxId = box.Id,
            OldStatus = previousBoxStatus,
            NewStatus = box.Status,
            OldIsOccupied = false,
            NewIsOccupied = true,
            ChangedAt = now,
            ChangedByUserId = staff.Id,
            Reason = "INITIAL_STOCKING"
        }, ct);

        // Create the initial crab lifecycle history.
        await _uow.CrabStatusHistories.AddAsync(
            new CrabStatusHistory
            {
                CrabId = crab.Id,

                NewStatus = crab.Status,
                NewCondition = crab.Condition,

                ChangedAt = now,
                ChangedByUserId = staff.Id,

                Source = mode ==
                    CrabLotBoxAllocationMode.Automatic
                        ? "AUTO_ASSIGN"
                        : "MANUAL_ASSIGN",

                Reason = "CRAB_CREATED"
            },
            ct);

        // Record the initial physical measurements.
        await _uow.CrabWeightHistories.AddAsync(
            new CrabWeightHistory
            {

                Id = initialWeightHistoryId,
                CrabId = crab.Id,

                WeightGram = item.WeightGram!.Value,

                CarapaceWidthMm = item.CarapaceWidthMm,
                CarapaceLengthMm = item.CarapaceLengthMm,

                MeasuredAt = now,
                CreatedAt = now,

                Source = "INITIAL",
                Notes = "Initial stocking measurements",

                RecordedByName =
                    string.IsNullOrWhiteSpace(staff.FullName)
                        ? staff.Username
                        : staff.FullName
            },
            ct);

        return new RegisteredCrabDto
        {
            CrabId = crab.Id,
            CrabCode = crab.Code,
            QrCode = crab.QrCode!,
            BoxId = box.Id,
            BoxCode = box.Code,
            RegisteredAt = now
        };
    }

    private static string? NormalizeRegistrationText(
        string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? null
            : value.Trim();
    }
}

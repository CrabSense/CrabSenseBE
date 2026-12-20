
using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Services;

public sealed partial class CrabLotStockingService
{
    private const string StockingRegistrationCorrectionEvent =
        "StockingRegistration";

    /// <summary>
    /// Corrects canonical initial registration information
    /// within the existing serializable stocking boundary.
    /// </summary>
    public Task<ApiResponse<CrabLotRegistrationCorrectionResultDto>>
        CorrectCrabRegistrationAsync(
            Guid crabLotId,
            Guid crabId,
            CorrectCrabLotRegistrationRequest request,
            CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return ExecuteStockingMutationAsync(
            transactionCt =>
                CorrectCrabRegistrationCoreAsync(
                    crabLotId,
                    crabId,
                    request,
                    transactionCt),
            ct);
    }

    private async Task<
        ApiResponse<CrabLotRegistrationCorrectionResultDto>>
        CorrectCrabRegistrationCoreAsync(
            Guid crabLotId,
            Guid crabId,
            CorrectCrabLotRegistrationRequest request,
            CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var requested =
            CrabLotRegistrationCorrectionRules.ValidateRequest(
                crabLotId,
                crabId,
                request);

        // Establish current persisted task authorization.
        var context =
            await _authorizationGuard
                .RequireActiveAssignedStaffAsync(
                    crabLotId,
                    ct);

        var lot = context.Lot;
        var assignment = context.Assignment;
        var staff = context.Staff;

        EnsureExpectedLotVersion(
            lot,
            request.ExpectedLotVersion!.Value);

        EnsureExpectedAssignmentVersion(
            assignment,
            request.ExpectedAssignmentVersion!.Value);

        // Scope the target lookup to the authorized lot.
        var matchingCrabs = (
            await _uow.Crabs.FindAsync(
                item =>
                    item.Id == crabId &&
                    item.CrabLotId == lot.Id,
                ct))
            .Take(2)
            .ToArray();

        if (matchingCrabs.Length != 1)
        {
            throw AppException.NotFound(
                "Registered crab");
        }

        var crab = matchingCrabs[0];

        CrabLotRegistrationCorrectionRules
            .EnsureCrabEligibility(
                lot,
                assignment,
                crab,
                request.ExpectedCrabVersion!.Value);

        // Stocking responsibility must not expand current
        // operational access to another farming area.
        await EnsureCorrectionCurrentAreaAsync(
            crab,
            assignment,
            ct);

        // Resolve and validate the complete canonical source.
        // This also verifies the original allocation and
        // original measurement identities.
        var sourceResolver =
            new CrabLotStockingSummarySourceResolver(_uow);

        var source =
            await sourceResolver.ResolveAsync(
                lot,
                assignment,
                ct);

        var previous = source.Crabs
            .SingleOrDefault(item => item.CrabId == crab.Id)
            ?? throw AppException.Conflict(
                "The crab is missing from the canonical " +
                "registration source.");

        // Resolve the existing working summary and validate
        // its expected concurrency version, when present.
        var existingSummaries = (
            await _uow.CrabLotStockingSummaries.FindAsync(
                item =>
                    item.StockingAssignmentId ==
                        assignment.Id ||
                    item.CrabLotId == lot.Id,
                ct))
            .ToArray();

        var summaryAssignment = assignment;
        if (existingSummaries.Length > 0)
        {
            var latest = existingSummaries.OrderByDescending(x => x.Revision).First();
            summaryAssignment = await _uow.CrabLotStockingAssignments.GetByIdAsync(
                latest.StockingAssignmentId, ct)
                ?? throw AppException.Conflict("Không tìm thấy phân công của tổng kết.");
            if (summaryAssignment.CrabLotId != lot.Id)
                throw AppException.Conflict("Tổng kết không thuộc lô hiện tại.");
        }
        var summary =
            ResolveWorkingSummaryForGeneration(
                existingSummaries,
                lot,
                summaryAssignment,
                request.ExpectedSummaryVersion);

        var changed =
            CrabLotRegistrationCorrectionRules
                .HasEffectiveChange(
                    previous,
                    requested);

        if (!changed)
        {
            return ApiResponse<
                CrabLotRegistrationCorrectionResultDto>.Ok(
                    MapRegistrationCorrectionResult(
                        lot,
                        assignment,
                        source,
                        previous,
                        crab,
                        summary,
                        correction: null,
                        changed: false),
                    "No registration correction was required.");
        }

        // Resolve the exact original measurement record
        // rather than the latest operational measurement.
        var measurement =
            await _uow.CrabWeightHistories.GetByIdAsync(
                previous.InitialMeasurementId,
                ct)
            ?? throw AppException.Conflict(
                "The canonical initial measurement " +
                "record is missing.");

        if (measurement.CrabId != crab.Id ||
            measurement.Id != crab.InitialWeightHistoryId ||
            measurement.MeasuredAt != crab.StockedAt ||
            !string.Equals(
                measurement.Source,
                "INITIAL",
                StringComparison.Ordinal) ||
            measurement.WeightGram !=
                previous.InitialWeightGram ||
            measurement.CarapaceWidthMm !=
                previous.InitialCarapaceWidthMm ||
            measurement.CarapaceLengthMm !=
                previous.InitialCarapaceLengthMm)
        {
            throw AppException.Conflict(
                "The canonical initial measurement " +
                "record is inconsistent.");
        }

        await EnsureInitialConditionCorrectionAllowedAsync(
            crab,
            previous,
            requested,
            ct);

        var now = DateTime.UtcNow;


// Preserve existing harvest reservation integrity.
// Effective registration corrections must not modify
// canonical source data while an open harvest
// reservation exists.
if (await HarvestLifecycleGuard.HasOpenReservationAsync(
        _uow,
        [crab.Id],
        ct))
{
    throw AppException.Conflict(
        "The crab has an open harvest reservation. " +
        "Registration correction is not permitted " +
        "until the reservation is resolved.");
}


        EnsureCorrectionTimestamp(
            lot,
            crab,
            summary,
            now);

        if (summary is not null)
        {
            EnsureSummaryVersionCanAdvance(summary);
        }

        // Build an immutable description of the requested
        // canonical source after correction.
        var corrected = previous with
        {
            InitialWeightGram =
                requested.WeightGram,

            InitialCarapaceWidthMm =
                requested.CarapaceWidthMm,

            InitialCarapaceLengthMm =
                requested.CarapaceLengthMm,

            InitialGender =
                requested.Gender,

            InitialCrabType =
                requested.CrabType,

            InitialCondition =
                requested.InitialCondition,

            InitialRegistrationNotes =
                requested.Notes
        };

        // Validate the aggregate that would result from
        // applying this correction before modifying entities.
        var correctedSource = source with
        {
            Crabs = Array.AsReadOnly(
                source.Crabs
                    .Select(item =>
                        item.CrabId == crab.Id
                            ? corrected
                            : item)
                    .ToArray())
        };

        var correctedSnapshot =
            CrabLotStockingSummaryFingerprint
                .CreateSnapshot(correctedSource);

        ValidateSummaryAggregatePrecision(
            correctedSnapshot);

        // Preserve original values in an append-only
        // correction record. Do not serialize EF graphs.
        var correction = new CrabEventCorrection
        {
            Id = Guid.NewGuid(),

            CrabId = crab.Id,

            EventType =
                StockingRegistrationCorrectionEvent,

            EventId = crab.Id,

            Action = "update",

            PreviousDataJson =
                JsonSerializer.Serialize(previous),

            NewDataJson =
                JsonSerializer.Serialize(corrected),

            Reason = requested.Reason,

            CorrectedByUserId = staff.Id,

            CorrectedAt = now,

            CreatedAt = now
        };

        // Modify canonical initial fields only.
        // Current operational values remain independent.
        crab.InitialWeightGram =
            corrected.InitialWeightGram;

        crab.InitialGender =
            corrected.InitialGender;

        crab.InitialCrabType =
            corrected.InitialCrabType;

        crab.InitialCondition =
            corrected.InitialCondition;

        crab.InitialRegistrationNotes =
            corrected.InitialRegistrationNotes;

        crab.UpdatedAt = now;

        // Keep the original measurement identity,
        // timestamp and provenance unchanged.
        if (measurement.WeightGram !=
                corrected.InitialWeightGram ||
            measurement.CarapaceWidthMm !=
                corrected.InitialCarapaceWidthMm ||
            measurement.CarapaceLengthMm !=
                corrected.InitialCarapaceLengthMm)
        {
            measurement.WeightGram =
                corrected.InitialWeightGram;

            measurement.CarapaceWidthMm =
                corrected.InitialCarapaceWidthMm;

            measurement.CarapaceLengthMm =
                corrected.InitialCarapaceLengthMm;

            measurement.UpdatedAt = now;

            _uow.CrabWeightHistories.Update(
                measurement);
        }

        // The existing PostgreSQL trigger owns the
        // Crab concurrency version.
        _uow.Crabs.Update(crab);

        await _uow.CrabEventCorrections.AddAsync(
            correction,
            ct);

        // Preserve the existing generated snapshot.
        // Explicit regeneration is a separate operation.
        if (summary is not null)
        {
            summary.InvalidatedAt = now;

            summary.UpdatedAt = now;

            summary.ConcurrencyVersion =
                checked(summary.ConcurrencyVersion + 1L);

            _uow.CrabLotStockingSummaries.Update(
                summary);
        }

        // Advance the lot version because a canonical
        // registration source has effectively changed.
        //
        // Assignment responsibility, target and status
        // are unchanged.
        MarkStockingLotMutation(
            lot,
            now);

        await WriteStockingAuditAsync(
            staff.Id,
            "CORRECT_STOCKING_REGISTRATION",
            lot,
            assignment,
            $"CrabId={crab.Id}; " +
            $"CorrectionId={correction.Id}; " +
            $"SummaryId={summary?.Id}; " +
            $"SummaryInvalidated={summary is not null};",
            ct);

        // Persist every correction-related mutation
        // together within the caller-owned transaction.
        await _uow.SaveChangesAsync(ct);

        return ApiResponse<
            CrabLotRegistrationCorrectionResultDto>.Ok(
                MapRegistrationCorrectionResult(
                    lot,
                    assignment,
                    correctedSource,
                    corrected,
                    crab,
                    summary,
                    correction,
                    changed: true),
                "Canonical registration corrected successfully.");
    }

    /// <summary>
    /// Prevents stocking-task authorization from granting
    /// correction access outside the assigned Staff area.
    /// </summary>
    private async Task EnsureCorrectionCurrentAreaAsync(
        Crab crab,
        CrabLotStockingAssignment assignment,
        CancellationToken ct)
    {
        var pending = crab.InitialRegistrationDataVersion == 2 && crab.BoxId is null;
        var effectiveBoxId = pending ? crab.PlannedStockingBoxId : crab.BoxId;
        if (effectiveBoxId is not Guid currentBoxId ||
            currentBoxId == Guid.Empty)
        {
            throw AppException.Conflict(
                "The crab has no verifiable current " +
                "operational box.");
        }

        var box =
            await _uow.Boxes.GetByIdAsync(
                currentBoxId,
                ct)
            ?? throw AppException.Conflict(
                "The crab's current box cannot be resolved.");

        var row =
            await _uow.FarmingRows.GetByIdAsync(
                box.FarmingRowId,
                ct)
            ?? throw AppException.Conflict(
                "The crab's current farming row " +
                "cannot be resolved.");

        if (row.FarmingAreaId !=
            assignment.FarmingAreaId)
        {
            throw AppException.Forbidden(
                "The crab is outside the assigned Staff's " +
                "current stocking execution area.");
        }

        var area =
            await _uow.FarmingAreas.GetByIdAsync(
                row.FarmingAreaId,
                ct)
            ?? throw AppException.Conflict(
                "The stocking execution area " +
                "cannot be resolved.");

        if (!row.IsActive || !area.IsActive)
        {
            throw AppException.Conflict(
                "The current operational farming area " +
                "or row is inactive.");
        }

        var openAllocations = (
            await _uow.CrabBoxAllocations.FindAsync(
                item =>
                    item.CrabId == crab.Id &&
                    item.EndTime == null,
                ct))
            .Take(2)
            .ToArray();

        if (pending ? openAllocations.Length != 0 :
            openAllocations.Length != 1 || openAllocations[0].BoxId != currentBoxId)
        {
            throw AppException.Conflict(
                "The crab's current box allocation " +
                "is inconsistent.");
        }
    }

    /// <summary>
    /// Allows an initial condition correction only when
    /// subsequent operational history cannot be affected.
    ///
    /// Other independent initial registration values may
    /// still be corrected after an authorized transfer.
    /// </summary>
    private async Task
        EnsureInitialConditionCorrectionAllowedAsync(
            Crab crab,
            CrabLotStockingSummaryCrabSource previous,
            ValidatedCrabRegistrationCorrection requested,
            CancellationToken ct)
    {
        if (string.Equals(
                previous.InitialCondition,
                requested.InitialCondition,
                StringComparison.Ordinal))
        {
            return;
        }

        if (crab.Status != CrabStatus.Alive ||
            crab.Condition != CrabCondition.Normal ||
            (crab.InitialRegistrationDataVersion == 2 && crab.BoxId is null
                ? crab.PlannedStockingBoxId : crab.BoxId) != previous.InitialBoxId)
        {
            throw AppException.Conflict(
                "The initial condition cannot be corrected " +
                "after the crab's operational condition " +
                "or allocation has changed.");
        }

        var hasSubsequentAllocations =
            await _uow.CrabBoxAllocations.AnyAsync(
                item =>
                    item.CrabId == crab.Id &&
                    item.Id != previous.InitialAllocationId,
                ct);

        var hasSubsequentMeasurements =
            await _uow.CrabWeightHistories.AnyAsync(
                item =>
                    item.CrabId == crab.Id &&
                    item.Id != previous.InitialMeasurementId,
                ct);

        var hasSubsequentLifecycleHistory =
            await _uow.CrabStatusHistories.AnyAsync(
                item =>
                    item.CrabId == crab.Id &&
                    (
                        item.Reason != "CRAB_CREATED" ||
                        item.ChangedAt != crab.StockedAt
                    ),
                ct);

        if (hasSubsequentAllocations ||
            hasSubsequentMeasurements ||
            hasSubsequentLifecycleHistory)
        {
            throw AppException.Conflict(
                "The initial condition cannot be corrected " +
                "after subsequent operational history exists.");
        }
    }

    private static void EnsureCorrectionTimestamp(
        CrabLot lot,
        Crab crab,
        CrabLotStockingSummary? summary,
        DateTime now)
    {
        if (now == default ||
            now.Kind != DateTimeKind.Utc ||
            now < crab.StockedAt ||
            (lot.UpdatedAt.HasValue &&
             now < lot.UpdatedAt.Value) ||
            (crab.UpdatedAt.HasValue &&
             now < crab.UpdatedAt.Value) ||
            (summary is not null &&
             now < summary.GeneratedAt) ||
            (summary?.UpdatedAt is DateTime summaryUpdatedAt &&
             now < summaryUpdatedAt) ||
            (summary?.InvalidatedAt is DateTime invalidatedAt &&
             now < invalidatedAt))
        {
            throw AppException.Conflict(
                "Registration correction cannot precede " +
                "the latest persisted source mutation.");
        }
    }

    private static CrabLotRegistrationCorrectionResultDto
        MapRegistrationCorrectionResult(
            CrabLot lot,
            CrabLotStockingAssignment assignment,
            CrabLotStockingSummarySource source,
            CrabLotStockingSummaryCrabSource crabSource,
            Crab crab,
            CrabLotStockingSummary? summary,
            CrabEventCorrection? correction,
            bool changed)
    {
        return new CrabLotRegistrationCorrectionResultDto
        {
            CrabLotId = lot.Id,

            StockingAssignmentId = assignment.Id,

            Changed = changed,

            CorrectionId = correction?.Id,

            CorrectedAt = correction?.CorrectedAt,

            SummaryId = summary?.Id,

            SummaryInvalidated =
                summary?.InvalidatedAt.HasValue == true,

            SummaryInvalidatedAt =
                summary?.InvalidatedAt,

            SummaryConcurrencyVersion =
                summary?.ConcurrencyVersion,

            TargetQuantity = source.TargetQuantity,

            RegisteredQuantity =
                source.RegisteredQuantity,

            RemainingQuantity =
                source.RemainingQuantity,

            LotStatus = lot.Status,

            AssignmentStatus =
                assignment.Status.ToString(),

            StockedAt = lot.StockedAt,

            ClosedAt = lot.ClosedAt,

            LotConcurrencyVersion =
                lot.ConcurrencyVersion,

            AssignmentConcurrencyVersion =
                assignment.ConcurrencyVersion,

            Crab = new CorrectedCrabRegistrationDto
            {
                CrabId = crabSource.CrabId,

                CrabCode = crabSource.CrabCode,

                QrCode = crabSource.QrCode,

                InitialBoxAllocationId =
                    crabSource.InitialAllocationId,

                InitialBoxId =
                    crabSource.InitialBoxId,

                InitialWeightHistoryId =
                    crabSource.InitialMeasurementId,

                WeightGram =
                    crabSource.InitialWeightGram,

                CarapaceWidthMm =
                    crabSource.InitialCarapaceWidthMm,

                CarapaceLengthMm =
                    crabSource.InitialCarapaceLengthMm,

                Gender =
                    crabSource.InitialGender.ToString(),

                CrabType =
                    crabSource.InitialCrabType,

                InitialCondition =
                    crabSource.InitialCondition,

                Notes =
                    crabSource.InitialRegistrationNotes,

                RegisteredAt =
                    crabSource.RegisteredAt,

                CrabConcurrencyVersion =
                    crab.ConcurrencyVersion
            }
        };
    }
}

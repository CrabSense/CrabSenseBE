
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Interfaces;

using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Resolves and validates canonical initial registration
/// data from persisted crab and history records.
///
/// This component does not authorize actors, modify data,
/// open transactions, or persist summary records.
///
/// Callers must establish the appropriate authorization
/// and consistency boundary before invoking the resolver.
/// </summary>
internal sealed class CrabLotStockingSummarySourceResolver
{
    private const int SupportedRegistrationDataVersion = 1;

    private readonly IUnitOfWork _uow;

    public CrabLotStockingSummarySourceResolver(
        IUnitOfWork uow)
    {
        _uow = uow
            ?? throw new ArgumentNullException(nameof(uow));
    }

    public async Task<CrabLotStockingSummarySource> ResolveAsync(
        CrabLot lot,
        CrabLotStockingAssignment assignment,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lot);
        ArgumentNullException.ThrowIfNull(assignment);

        ct.ThrowIfCancellationRequested();

        ValidateAssignmentIdentity(lot, assignment);

        var assignments = (await _uow.CrabLotStockingAssignments.FindAsync(
            a => a.CrabLotId == lot.Id, ct)).OrderBy(a => a.FarmingAreaId).ToArray();
        var planned = (await _uow.CrabLotAreas.FindAsync(
            a => a.CrabLotId == lot.Id && a.PlannedQuantity.HasValue, ct)).ToArray();
        if (planned.Length > 1 && (planned.Length != assignments.Length ||
            planned.Any(p => !assignments.Any(a => a.FarmingAreaId == p.FarmingAreaId &&
                a.TargetQuantity == p.PlannedQuantity))))
            throw AppException.Conflict("Còn khu chưa được phân công theo kế hoạch.");
        if (assignments.Length <= 1)
            return await ResolveAreaAsync(lot, assignment, allowLegacy: true, ct);

        if (!assignments.Any(a => a.Id == assignment.Id) ||
            assignments.Select(a => a.FarmingAreaId).Distinct().Count() != assignments.Length ||
            assignments.Any(a => a.InspectionReportId != assignment.InspectionReportId ||
                a.AssignedByUserId != assignment.AssignedByUserId))
            throw AppException.Conflict("Dữ liệu phân công theo khu không nhất quán.");

        if (await _uow.Crabs.AnyAsync(c => c.CrabLotId == lot.Id && c.InitialStockingAssignmentId == null, ct))
            throw AppException.Conflict("Có cua chưa xác định được khu phân công.");

        var sources = new List<CrabLotStockingSummarySource>();
        foreach (var areaAssignment in assignments)
        {
            if (areaAssignment.Status != CrabLotStockingAssignmentStatus.InProgress &&
                areaAssignment.Status != CrabLotStockingAssignmentStatus.SummarySubmitted &&
                areaAssignment.Status != CrabLotStockingAssignmentStatus.Completed)
                throw AppException.Conflict("Còn khu chưa hoàn thành đăng ký cua.");
            sources.Add(await ResolveAreaAsync(lot, areaAssignment, allowLegacy: false, ct));
        }
        var crabs = sources.SelectMany(s => s.Crabs).OrderBy(c => c.CrabId).ToArray();
        if (crabs.Select(c => c.CrabId).Distinct().Count() != crabs.Length ||
            crabs.Select(c => c.InitialBoxId).Distinct().Count() != crabs.Length)
            throw AppException.Conflict("Dữ liệu cua hoặc hộp bị trùng giữa các khu.");
        var anchor = sources.Single(s => s.StockingAssignmentId == assignment.Id);
        return anchor with {
            TargetQuantity = sources.Sum(s => s.TargetQuantity),
            RegisteredQuantity = crabs.Length, RemainingQuantity = 0, Crabs = crabs,
            Areas = sources.Select(s => new CrabLotStockingAreaSummarySource(
                s.StockingAssignmentId, s.FarmingAreaId, s.AssignedStaffUserId,
                assignments.Single(a => a.Id == s.StockingAssignmentId).StartedAt!.Value,
                s.TargetQuantity, s.RegisteredQuantity)).ToArray()
        };
    }

    private async Task<CrabLotStockingSummarySource> ResolveAreaAsync(
        CrabLot lot, CrabLotStockingAssignment assignment, bool allowLegacy, CancellationToken ct)
    {
        ValidateAssignmentIdentity(lot, assignment);
        var crabs = (
            await _uow.Crabs.FindAsync(
                crab => crab.CrabLotId == lot.Id &&
                    (crab.InitialStockingAssignmentId == assignment.Id ||
                     (allowLegacy && crab.InitialStockingAssignmentId == null)),
                ct))
            .OrderBy(crab => crab.Id)
            .ToArray();

        var progress =
            CrabLotRegistrationProgress.CreateCanonical(
                assignment.TargetQuantity,
                crabs.Length);

        if (crabs.Length != assignment.TargetQuantity)
        {
            throw AppException.Conflict(
                "A stocking summary requires the complete " +
                "canonical registration target.");
        }

        if (crabs.Select(crab => crab.Id)
                .Distinct().Count() != crabs.Length)
        {
            throw AppException.Conflict(
                "The registered crab source contains " +
                "duplicate identities.");
        }


        // Validate canonical identities before loading their
        // referenced history records.
        foreach (var crab in crabs)
        {
            ct.ThrowIfCancellationRequested();

            ValidateRegistrationIdentity(crab, lot);
        }

        var initialAllocationIds = crabs
            .Select(crab =>
                RequireReference(
                    crab.InitialBoxAllocationId,
                    "initial box allocation"))
            .ToArray();

        var initialMeasurementIds = crabs
            .Select(crab =>
                RequireReference(
                    crab.InitialWeightHistoryId,
                    "initial measurement"))
            .ToArray();

        if (initialAllocationIds.Distinct().Count() != crabs.Length ||
            initialMeasurementIds.Distinct().Count() != crabs.Length)
        {
            throw AppException.Conflict(
                "Canonical registration history references " +
                "are not unique.");
        }

        // Load only the exact canonical initial history records.
        // Subsequent operational history is not required.
        var allocations = (
            await _uow.CrabBoxAllocations.FindAsync(
                item => initialAllocationIds.Contains(item.Id),
                ct))
            .ToLookup(item => item.Id);

        var measurements = (
            await _uow.CrabWeightHistories.FindAsync(
                item => initialMeasurementIds.Contains(item.Id),
                ct))
            .ToLookup(item => item.Id);


        var sources =
            new List<CrabLotStockingSummaryCrabSource>(
                crabs.Length);

        foreach (var crab in crabs)
        {
            ct.ThrowIfCancellationRequested();

            ValidateRegistrationIdentity(crab, lot);

            var allocationId =
                RequireReference(
                    crab.InitialBoxAllocationId,
                    "initial box allocation");

            var measurementId =
                RequireReference(
                    crab.InitialWeightHistoryId,
                    "initial measurement");

            var planned = crab.InitialRegistrationDataVersion == 2;
            var allocation = planned && !allocations[allocationId].Any()
                ? null
                : RequireSingleSource(allocations[allocationId], "initial box allocation");

            var measurement =
                RequireSingleSource(
                    measurements[measurementId],
                    "initial measurement");

            if (allocation is not null) ValidateAllocation(crab, allocation);
            if (planned && (crab.PlannedStockingBoxId is null || crab.PlannedStockingBoxId == Guid.Empty ||
                (allocation is null && crab.BoxId is not null) ||
                (lot.Status == CrabLotStatuses.Completed && allocation is null) ||
                (lot.Status is CrabLotStatuses.Allocating or CrabLotStatuses.PendingApproval && allocation is not null) ||
                (allocation is not null && allocation.BoxId != crab.PlannedStockingBoxId)))
                throw AppException.Conflict("The planned stocking box is inconsistent.");

            ValidateMeasurement(crab, measurement);

            sources.Add(
                new CrabLotStockingSummaryCrabSource(
                    CrabId: crab.Id,
                    CrabCode: crab.Code,
                    QrCode: crab.QrCode!,
                    RegisteredAt: crab.StockedAt,

                    RegistrationDataVersion:
                        crab.InitialRegistrationDataVersion!.Value,

                    InitialAllocationId: allocationId,
                    InitialBoxId: planned ? crab.PlannedStockingBoxId!.Value : allocation!.BoxId,

                    InitialMeasurementId: measurement.Id,

                    InitialWeightGram:
                        measurement.WeightGram,

                    InitialCarapaceWidthMm:
                        measurement.CarapaceWidthMm!.Value,

                    InitialCarapaceLengthMm:
                        measurement.CarapaceLengthMm!.Value,

                    InitialGender:
                        crab.InitialGender!.Value,

                    InitialCrabType:
                        crab.InitialCrabType,

                    InitialCondition:
                        crab.InitialCondition,

                    InitialRegistrationNotes:
                        crab.InitialRegistrationNotes));
        }

        // Different crabs must not reference the same
        // original registration history record.

        if (sources.Select(x => x.InitialAllocationId)
                .Distinct().Count() != sources.Count ||
            sources.Select(x => x.InitialMeasurementId)
                .Distinct().Count() != sources.Count)
        {
            throw AppException.Conflict(
                "Canonical registration history references " +
                "are not unique.");
        }

        ct.ThrowIfCancellationRequested();

        return new CrabLotStockingSummarySource(
            CrabLotId: lot.Id,
            LotCode: lot.LotCode,

            StockingAssignmentId: assignment.Id,
            InspectionReportId: assignment.InspectionReportId,

            ResponsibleManagerId: assignment.AssignedByUserId,
            AssignedStaffUserId: assignment.AssignedStaffUserId,
            FarmingAreaId: assignment.FarmingAreaId,

            StockedAt: lot.StockedAt!.Value,

            TargetQuantity: assignment.TargetQuantity,
            RegisteredQuantity: crabs.Length,
            RemainingQuantity:
                assignment.TargetQuantity - crabs.Length,

            Crabs: sources.AsReadOnly());
    }

    private static void ValidateAssignmentIdentity(
        CrabLot lot,
        CrabLotStockingAssignment assignment)
    {
        if (lot.Id == Guid.Empty ||
            string.IsNullOrWhiteSpace(lot.LotCode) ||
            assignment.Id == Guid.Empty ||
            assignment.CrabLotId != lot.Id ||
            assignment.InspectionReportId == Guid.Empty ||
            assignment.AssignedByUserId == Guid.Empty ||
            assignment.AssignedStaffUserId == Guid.Empty ||
            assignment.FarmingAreaId == Guid.Empty ||
            assignment.AssignedByUserId ==
                assignment.AssignedStaffUserId ||
            assignment.TargetQuantity <= 0)
        {
            throw AppException.Conflict(
                "The canonical stocking assignment " +
                "contains invalid summary source information.");
        }

        if (lot.StockedAt is not DateTime stockedAt ||
            assignment.StartedAt is not DateTime startedAt ||
            stockedAt == default ||
            stockedAt.Kind != DateTimeKind.Utc ||
            startedAt.Kind != DateTimeKind.Utc ||
            stockedAt > startedAt)
        {
            throw AppException.Conflict(
                "The stocking start timestamps " +
                "are inconsistent.");
        }
    }

    private static void ValidateRegistrationIdentity(
        Crab crab,
        CrabLot lot)
    {
        if (crab.Id == Guid.Empty ||
            crab.CrabLotId != lot.Id ||
            string.IsNullOrWhiteSpace(crab.Code) ||
            string.IsNullOrWhiteSpace(crab.QrCode))
        {
            throw AppException.Conflict(
                "A registered crab contains invalid " +
                "canonical identity information.");
        }

        if (!string.Equals(
                crab.QrCode,
                CrabRegistrationIdentity.CreateQrCode(crab.Code),
                StringComparison.Ordinal))
        {
            throw AppException.Conflict(
                "A registered crab contains an inconsistent " +
                "canonical QR identity.");
        }

        if (crab.InitialRegistrationDataVersion != SupportedRegistrationDataVersion &&
            crab.InitialRegistrationDataVersion != 2)
        {
            throw AppException.Conflict(
                "Canonical initial registration data " +
                "has not been verified for every registered crab.");
        }

        if (crab.StockedAt == default ||
            crab.StockedAt.Kind != DateTimeKind.Utc ||
            crab.StockedAt < lot.StockedAt!.Value)
        {
            throw AppException.Conflict(
                "A registered crab contains an invalid " +
                "registration timestamp.");
        }

        if (!crab.InitialGender.HasValue ||
            !Enum.IsDefined(crab.InitialGender.Value))
        {
            throw AppException.Conflict(
                "A registered crab contains an invalid " +
                "initial gender value.");
        }

        if (crab.InitialCrabType?.Length > 100 ||
            crab.InitialCondition?.Length > 100 ||
            crab.InitialRegistrationNotes?.Length > 1000)
        {
            throw AppException.Conflict(
                "Canonical initial registration text " +
                "exceeds the permitted length.");
        }
    }

    private static Guid RequireReference(
        Guid? reference,
        string sourceName)
    {
        if (reference is not Guid id ||
            id == Guid.Empty)
        {
            throw AppException.Conflict(
                $"The canonical {sourceName} reference is missing.");
        }

        return id;
    }

    private static T RequireSingleSource<T>(
        IEnumerable<T> items,
        string sourceName)
    {
        var matches = items.Take(2).ToArray();

        if (matches.Length != 1)
        {
            throw AppException.Conflict(
                $"The canonical {sourceName} record " +
                "is missing or ambiguous.");
        }

        return matches[0];
    }

    private static void ValidateAllocation(
        Crab crab,
        CrabBoxAllocation allocation)
    {
        if (allocation.CrabId != crab.Id ||
            allocation.BoxId == Guid.Empty ||
            allocation.Id != crab.InitialBoxAllocationId)
        {
            throw AppException.Conflict(
                "The initial box allocation does not " +
                "match the registered crab.");
        }

        if (allocation.StartTime.Kind != DateTimeKind.Utc ||
            (crab.InitialRegistrationDataVersion == 2
                ? allocation.StartTime < crab.StockedAt
                : allocation.StartTime != crab.StockedAt))
        {
            throw AppException.Conflict(
                "The initial box allocation contains " +
                "inconsistent registration timestamps.");
        }

        if (allocation.EndTime is DateTime endedAt &&
            endedAt < allocation.StartTime)
        {
            throw AppException.Conflict(
                "The initial box allocation contains " +
                "an invalid end timestamp.");
        }
    }

    private static void ValidateMeasurement(
        Crab crab,
        CrabWeightHistory measurement)
    {
        if (measurement.CrabId != crab.Id ||
            measurement.Id != crab.InitialWeightHistoryId ||
            !string.Equals(
                measurement.Source,
                "INITIAL",
                StringComparison.Ordinal))
        {
            throw AppException.Conflict(
                "The initial measurement record does not " +
                "match the canonical registration.");
        }

        if (measurement.MeasuredAt.Kind != DateTimeKind.Utc ||
            measurement.MeasuredAt != crab.StockedAt)
        {
            throw AppException.Conflict(
                "The initial measurement timestamp " +
                "does not match the registration timestamp.");
        }

        if (measurement.WeightGram <= 0 ||
            measurement.CarapaceWidthMm is null or <= 0 ||
            measurement.CarapaceLengthMm is null or <= 0)
        {
            throw AppException.Conflict(
                "Canonical initial measurements " +
                "must contain positive values.");
        }

        if (crab.InitialWeightGram != measurement.WeightGram)
        {
            throw AppException.Conflict(
                "The initial crab weight conflicts with " +
                "its canonical measurement record.");
        }
    }
}

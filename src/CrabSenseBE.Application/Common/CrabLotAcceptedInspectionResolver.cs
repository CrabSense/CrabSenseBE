
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Represents the canonical accepted inspection that authorizes
/// subsequent stocking operations for an inbound crab lot.
///
/// This context does not establish current actor authorization
/// or guarantee available stocking capacity.
/// </summary>
internal sealed record AcceptedCrabLotInspectionContext(
    CrabLotInspectionAssignment Assignment,
    CrabLotInspectionReport Report)
{
    public Guid CrabLotId =>
        Assignment.CrabLotId;

    public Guid InspectionAssignmentId =>
        Assignment.Id;

    public Guid InspectionReportId =>
        Report.Id;

    public Guid ResponsibleManagerId =>
        Assignment.AssignedByUserId;

    public int TargetQuantity =>
        Report.StockingQuantity;
}

/// <summary>
/// Resolves and validates the canonical accepted inspection
/// associated with an inbound crab lot.
///
/// Supports both direct Manager inspection and delegated
/// Staff inspection.
///
/// Historical inspection integrity is independent from
/// the inspector's current employment or area membership.
///
/// Callers must establish current actor authorization and
/// execute mutation-related resolution inside the existing
/// serializable transaction boundary.
/// </summary>
internal sealed class CrabLotAcceptedInspectionResolver
{
    private readonly IUnitOfWork _uow;

    public CrabLotAcceptedInspectionResolver(
        IUnitOfWork uow)
    {
        _uow = uow
            ?? throw new ArgumentNullException(nameof(uow));
    }

    /// <summary>
    /// Resolves the single valid Completed inspection assignment
    /// and its latest Accepted Good report.
    ///
    /// Missing or conflicting inspection information must
    /// fail closed without modifying persisted state.
    /// </summary>
    public async Task<AcceptedCrabLotInspectionContext>
        ResolveAsync(
            CrabLot lot,
            CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lot);

        ct.ThrowIfCancellationRequested();

        if (lot.Id == Guid.Empty)
        {
            throw AppException.Conflict(
                "The crab lot identifier is invalid.");
        }

        EnsureValidDeclaredQuantities(
            lot.Quantity,
            lot.DeadOnArrival);

        var assignment =
            await ResolveCompletedAssignmentAsync(
                lot.Id,
                ct);

        await EnsureValidAssignmentAreaAsync(
            assignment,
            ct);

        var reports =
            (await _uow.CrabLotInspectionReports.FindAsync(
                report =>
                    report.InspectionAssignmentId ==
                        assignment.Id,
                ct))
            .OrderBy(report => report.RevisionNumber)
            .ToList();

        ct.ThrowIfCancellationRequested();

        EnsureValidReportHistory(
            lot,
            assignment,
            reports);

        var acceptedReport = reports[^1];

        EnsureAcceptedGoodReport(
            assignment,
            acceptedReport);

        return new AcceptedCrabLotInspectionContext(
            assignment,
            acceptedReport);
    }

    /// <summary>
    /// Requires exactly one canonical inspection assignment
    /// associated with the specified crab lot.
    /// </summary>
    private async Task<CrabLotInspectionAssignment>
        ResolveCompletedAssignmentAsync(
            Guid crabLotId,
            CancellationToken ct)
    {
        var assignments =
            (await _uow.CrabLotInspectionAssignments.FindAsync(
                item => item.CrabLotId == crabLotId,
                ct))
            .ToList();

        if (assignments.Count == 0)
        {
            throw AppException.Conflict(
                "Stocking requires a completed crab lot inspection.");
        }

        if (assignments.Count != 1)
        {
            throw AppException.Conflict(
                "The crab lot contains conflicting inspection assignments.");
        }

        var assignment = assignments[0];

        EnsureValidAssignment(
            assignment,
            crabLotId);

        return assignment;
    }

    /// <summary>
    /// Validates the structural and lifecycle integrity of
    /// the persisted inspection assignment.
    /// </summary>
    private static void EnsureValidAssignment(
        CrabLotInspectionAssignment assignment,
        Guid crabLotId)
    {
        if (assignment.Id == Guid.Empty ||
            assignment.CrabLotId != crabLotId ||
            assignment.AssignedByUserId == Guid.Empty ||
            assignment.InspectorUserId == Guid.Empty ||
            !IsValidUtcTimestamp(assignment.AssignedAt) ||
            assignment.ConcurrencyVersion < 0L)
        {
            throw AppException.Conflict(
                "The inspection assignment contains invalid persisted information.");
        }

        if (assignment.Status !=
            CrabLotInspectionAssignmentStatus.Completed)
        {
            throw AppException.Conflict(
                "Stocking requires a completed inspection assignment.");
        }

        if (assignment.UpdatedAt.HasValue &&
            (!IsValidUtcTimestamp(assignment.UpdatedAt.Value) ||
             assignment.UpdatedAt.Value < assignment.AssignedAt))
        {
            throw AppException.Conflict(
                "The inspection assignment contains invalid lifecycle timestamps.");
        }

        switch (assignment.InspectionMode)
        {
            case CrabLotInspectionMode.SelfInspection:

                if (assignment.FarmingAreaId.HasValue ||
                    assignment.AssignedByUserId !=
                        assignment.InspectorUserId)
                {
                    throw AppException.Conflict(
                        "The direct inspection assignment is inconsistent.");
                }

                break;

            case CrabLotInspectionMode.StaffInspection:

                if (assignment.FarmingAreaId is not Guid areaId ||
                    areaId == Guid.Empty ||
                    assignment.AssignedByUserId ==
                        assignment.InspectorUserId)
                {
                    throw AppException.Conflict(
                        "The delegated inspection assignment is inconsistent.");
                }

                break;

            default:

                throw AppException.Conflict(
                    "The inspection assignment has an unsupported inspection mode.");
        }
    }

    /// <summary>
    /// Validates the recorded inspection area without
    /// requiring the historical inspector to remain
    /// assigned to that area.
    /// </summary>
    private async Task EnsureValidAssignmentAreaAsync(
        CrabLotInspectionAssignment assignment,
        CancellationToken ct)
    {
        if (assignment.InspectionMode ==
            CrabLotInspectionMode.SelfInspection)
        {
            return;
        }

        if (assignment.FarmingAreaId is not Guid areaId ||
            areaId == Guid.Empty)
        {
            throw AppException.Conflict(
                "The delegated inspection area is invalid.");
        }

        var belongsToLot =
            await _uow.CrabLotAreas.AnyAsync(
                item =>
                    item.CrabLotId == assignment.CrabLotId &&
                    item.FarmingAreaId == areaId,
                ct);

        if (!belongsToLot)
        {
            throw AppException.Conflict(
                "The recorded inspection area does not belong to the crab lot.");
        }
    }

    /// <summary>
    /// Validates the complete persisted inspection report history.
    ///
    /// All previous revisions must represent correction
    /// requests and the latest revision must be Accepted.
    /// </summary>
    private static void EnsureValidReportHistory(
        CrabLot lot,
        CrabLotInspectionAssignment assignment,
        IReadOnlyList<CrabLotInspectionReport> reports)
    {
        if (reports.Count == 0)
        {
            throw AppException.Conflict(
                "The completed inspection assignment does not contain an inspection report.");
        }

        if (assignment.InspectionMode ==
                CrabLotInspectionMode.SelfInspection &&
            reports.Count != 1)
        {
            throw AppException.Conflict(
                "A direct inspection must contain exactly one report.");
        }

        var reportIds = new HashSet<Guid>();

        CrabLotInspectionReport? previousReport = null;

        for (var index = 0;
             index < reports.Count;
             index++)
        {
            var report = reports[index];

            if (report.Id == Guid.Empty ||
                !reportIds.Add(report.Id) ||
                report.InspectionAssignmentId != assignment.Id ||
                report.RevisionNumber != index + 1 ||
                report.InspectorUserId == Guid.Empty ||
                report.ConcurrencyVersion < 0L)
            {
                throw AppException.Conflict(
                    "The inspection report history contains invalid identities or revisions.");
            }

            var expectedStatus =
                index == reports.Count - 1
                    ? CrabLotInspectionReportStatus.Accepted
                    : CrabLotInspectionReportStatus.ChangesRequested;

            if (report.Status != expectedStatus)
            {
                throw AppException.Conflict(
                    "The inspection report history contains conflicting lifecycle states.");
            }

            EnsureValidReportQuantities(
                lot,
                report);

            EnsureValidReportMetadata(
                assignment,
                report);

            if (previousReport is not null)
            {
                if (!previousReport.ReviewedAt.HasValue ||
                    report.SubmittedAt <
                        previousReport.ReviewedAt.Value)
                {
                    throw AppException.Conflict(
                        "The inspection report revision history contains invalid timestamps.");
                }
            }

            previousReport = report;
        }
    }

    /// <summary>
    /// Validates immutable declared quantities and actual
    /// inspection quantities.
    /// </summary>
    private static void EnsureValidReportQuantities(
        CrabLot lot,
        CrabLotInspectionReport report)
    {
        EnsureValidDeclaredQuantities(
            report.DeclaredQuantity,
            report.DeclaredDeadOnArrival);

        if (report.DeclaredQuantity != lot.Quantity ||
            report.DeclaredDeadOnArrival != lot.DeadOnArrival)
        {
            throw AppException.Conflict(
                "The inspection report does not match the declared inbound quantities.");
        }

        if (report.ActualQuantity <= 0 ||
            report.ActualDeadOnArrival < 0 ||
            report.ActualDeadOnArrival > report.ActualQuantity)
        {
            throw AppException.Conflict(
                "The inspection report contains invalid actual quantities.");
        }

        if (report.Result is not (
            CrabLotInspectionResult.Good or
            CrabLotInspectionResult.Bad))
        {
            throw AppException.Conflict(
                "The inspection report has an unsupported result.");
        }

        if (report.Result == CrabLotInspectionResult.Good &&
            (report.ActualLiveQuantity <= 0 ||
             report.RejectionReason is not null))
        {
            throw AppException.Conflict(
                "The Good inspection report contains inconsistent result information.");
        }
    }

    /// <summary>
    /// Validates historical inspection and review metadata.
    ///
    /// Historical report authors may differ after a valid
    /// inspection reassignment.
    /// </summary>
    private static void EnsureValidReportMetadata(
        CrabLotInspectionAssignment assignment,
        CrabLotInspectionReport report)
    {
        if (report.ReviewedByUserId !=
                assignment.AssignedByUserId ||
            !report.ReviewedAt.HasValue)
        {
            throw AppException.Conflict(
                "The inspection report does not contain valid responsible Manager review metadata.");
        }

        if (!IsValidUtcTimestamp(report.InspectedAt) ||
            !IsValidUtcTimestamp(report.SubmittedAt) ||
            !IsValidUtcTimestamp(report.ReviewedAt.Value) ||
            report.SubmittedAt < report.InspectedAt ||
            report.ReviewedAt.Value < report.SubmittedAt)
        {
            throw AppException.Conflict(
                "The inspection report contains invalid lifecycle timestamps.");
        }

        if (assignment.InspectionMode ==
            CrabLotInspectionMode.SelfInspection)
        {
            if (report.InspectorUserId !=
                    assignment.AssignedByUserId ||
                report.RevisionNumber != 1 ||
                report.InspectedAt != assignment.AssignedAt ||
                report.SubmittedAt != report.InspectedAt ||
                report.ReviewedAt.Value != report.InspectedAt)
            {
                throw AppException.Conflict(
                    "The direct inspection report contains inconsistent inspection metadata.");
            }
        }
        else if (report.InspectorUserId ==
                    assignment.AssignedByUserId)
        {
            throw AppException.Conflict(
                "A delegated inspection report must be authored by Staff.");
        }
    }

    /// <summary>
    /// Validates the latest accepted report as the canonical
    /// source of stocking authorization and target quantity.
    /// </summary>
    private static void EnsureAcceptedGoodReport(
        CrabLotInspectionAssignment assignment,
        CrabLotInspectionReport report)
    {
        if (report.Status !=
                CrabLotInspectionReportStatus.Accepted ||
            report.StockingQuantity <= 0 || report.StockingQuantity > report.ActualLiveQuantity)
        {
            throw AppException.Conflict(
                "Stocking requires an accepted Good inspection report.");
        }

        if (report.InspectorUserId !=
            assignment.InspectorUserId)
        {
            throw AppException.Conflict(
                "The accepted report does not belong to the final assigned inspector.");
        }

        if (report.InspectedAt < assignment.AssignedAt)
        {
            throw AppException.Conflict(
                "The accepted inspection precedes the current inspection assignment.");
        }

        if (assignment.InspectionMode ==
            CrabLotInspectionMode.StaffInspection)
        {
            // Report.ReviewedAt is the authoritative business
            // timestamp for inspection acceptance.
            //
            // Historical assignment records may have a later
            // UpdatedAt because previous persistence behavior
            // automatically replaced explicit modification
            // timestamps during SaveChanges.
            //
            // Preserve chronological integrity without rejecting
            // otherwise valid historical inspection records.
            if (assignment.UpdatedAt is not DateTime updatedAt ||
                report.ReviewedAt is not DateTime reviewedAt ||
                !IsValidUtcTimestamp(updatedAt) ||
                !IsValidUtcTimestamp(reviewedAt) ||
                updatedAt < reviewedAt)
            {
                throw AppException.Conflict(
                    "The completed Staff inspection contains invalid acceptance timestamps.");
            }
        }

        if (report.ActualLiveQuantity <= 0)
        {
            throw AppException.Conflict(
                "The accepted inspection does not contain any live crabs for stocking.");
        }
    }

    private static void EnsureValidDeclaredQuantities(
        int quantity,
        int deadOnArrival)
    {
        if (quantity <= 0 ||
            deadOnArrival < 0 ||
            deadOnArrival > quantity)
        {
            throw AppException.Conflict(
                "The declared inbound quantities are invalid.");
        }
    }

    private static bool IsValidUtcTimestamp(
        DateTime value) =>
        value != default &&
        value.Kind == DateTimeKind.Utc;
}

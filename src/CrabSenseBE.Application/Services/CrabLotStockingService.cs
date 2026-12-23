
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CrabSenseBE.Application.Services;

/// <summary>
/// Implements independent crab lot stocking authorization
/// and pre-start stocking mutations.
///
/// Stocking operations preserve the canonical accepted
/// inspection, responsible Manager, registration target,
/// and current actor authorization.
///
/// All effective mutations must execute inside the existing
/// serializable transaction and authorization coordination
/// infrastructure.
///
/// This service does not reserve physical boxes, register
/// individual crabs, or submit stocking summaries.
/// </summary>
public sealed partial class CrabLotStockingService
    : ICrabLotStockingService
{
    private readonly IUnitOfWork _uow;
    private readonly FarmAreaScope _areas;
    private readonly INotificationService? _notifications;
    private readonly ILogger<CrabLotStockingService>? _logger;

    private readonly CrabLotStockingAuthorizationGuard
        _authorizationGuard;

    private readonly CrabLotStockingRegistrationGuard
    _registrationGuard;

    private readonly CrabLotStockingCapacityGuard
        _capacityGuard;

    private readonly CrabLotRegistrationBoxAllocator
    _boxAllocator;

    private readonly CrabLotStockingReadAuthorizationGuard
    _readAuthorizationGuard;

    private readonly
    CrabLotStockingSummaryReadAuthorizationGuard
        _summaryReadAuthorizationGuard;

    public CrabLotStockingService(
        IUnitOfWork uow,
        ICurrentUserService currentUser,
        INotificationService? notifications = null,
        ILogger<CrabLotStockingService>? logger = null)
    {
        _uow = uow
            ?? throw new ArgumentNullException(nameof(uow));

        _notifications = notifications;
        _logger = logger;

        ArgumentNullException.ThrowIfNull(currentUser);
        _areas = new FarmAreaScope(uow, currentUser);

        _authorizationGuard =
            new CrabLotStockingAuthorizationGuard(
                uow,
                currentUser);

        _registrationGuard =
    new CrabLotStockingRegistrationGuard(
        uow,
        _authorizationGuard);

        _capacityGuard =
            new CrabLotStockingCapacityGuard(uow);

        _boxAllocator =
    new CrabLotRegistrationBoxAllocator(
        uow,
        _capacityGuard);

        _summaryReadAuthorizationGuard =
    new CrabLotStockingSummaryReadAuthorizationGuard(
        uow,
        currentUser);

        _readAuthorizationGuard =
        new CrabLotStockingReadAuthorizationGuard(
            uow,
            currentUser);
    }

    /// <summary>
    /// Executes a complete stocking mutation inside
    /// the existing serializable transaction boundary.
    ///
    /// Authorization, eligibility, expected-version checks,
    /// capacity validation, domain mutation, audit logging,
    /// and persistence must execute inside this operation.
    ///
    /// Concurrency conflicts are exposed only after the
    /// UnitOfWork has completed rollback and cleanup.
    /// </summary>
    private async Task<ApiResponse<TResult>>
    ExecuteStockingMutationAsync<TResult>(
        Func<CancellationToken, Task<ApiResponse<TResult>>> operation,
        CancellationToken ct)
{
    ArgumentNullException.ThrowIfNull(operation);

    ct.ThrowIfCancellationRequested();

    try
    {
        return await _uow.ExecuteSerializableAsync(
            operation,
            ct);
    }
    catch (DbUpdateConcurrencyException)
    {
        throw AppException.Conflict(
            "The stocking operation conflicted with another " +
            "operation. Reload the current crab lot and " +
            "stocking assignment state before submitting again.");
    }
}

    /// <summary>
    /// Requires the persisted lot concurrency version
    /// to match the explicitly supplied client version.
    ///
    /// This method does not advance the lot version.
    /// </summary>
    private static void EnsureExpectedLotVersion(
        CrabLot lot,
        uint expectedVersion)
    {
        ArgumentNullException.ThrowIfNull(lot);

        if (lot.Id == Guid.Empty)
        {
            throw AppException.Conflict(
                "The crab lot identifier is invalid.");
        }

        if (lot.ConcurrencyVersion != expectedVersion)
        {
            throw AppException.Conflict(
                "The crab lot has changed since it was loaded. " +
                "Reload the current crab lot state before " +
                "submitting again.");
        }
    }

    /// <summary>
    /// Requires the persisted stocking assignment version
    /// to match the explicitly supplied client version.
    ///
    /// This method does not advance the assignment version.
    /// </summary>
    private static void EnsureExpectedAssignmentVersion(
        CrabLotStockingAssignment assignment,
        long expectedVersion)
    {
        ArgumentNullException.ThrowIfNull(assignment);

        if (expectedVersion < 0L)
        {
            throw AppException.BadRequest(
                "The expected stocking assignment " +
                "concurrency version cannot be negative.");
        }

        if (assignment.Id == Guid.Empty ||
            assignment.ConcurrencyVersion < 0L)
        {
            throw AppException.Conflict(
                "The stocking assignment contains " +
                "invalid concurrency information.");
        }

        if (assignment.ConcurrencyVersion !=
            expectedVersion)
        {
            throw AppException.Conflict(
                "The stocking assignment has changed since " +
                "it was loaded. Reload the current assignment " +
                "before submitting again.");
        }
    }

    /// <summary>
    /// Requires a canonical stocking assignment that
    /// has not started.
    ///
    /// Used by operations that may only modify
    /// pre-start stocking responsibility.
    /// </summary>
    private static void EnsurePreStartAssignmentState(
        CrabLotStockingAssignment assignment)
    {
        ArgumentNullException.ThrowIfNull(assignment);

        if (assignment.Status !=
                CrabLotStockingAssignmentStatus.Assigned ||
            assignment.StartedAt.HasValue)
        {
            throw AppException.Conflict(
                "This operation requires a stocking " +
                "assignment that has not started.");
        }

        if (assignment.ConcurrencyVersion < 0L)
        {
            throw AppException.Conflict(
                "The stocking assignment contains an " +
                "invalid concurrency version.");
        }
    }

    /// <summary>
    /// Ensures that an effective assignment mutation
    /// can advance its application-managed version.
    ///
    /// This validation must be performed before an
    /// effective mutation. Identical no-op requests
    /// do not need to advance the assignment version.
    /// </summary>
    private static void EnsureAssignmentVersionCanAdvance(
        CrabLotStockingAssignment assignment)
    {
        ArgumentNullException.ThrowIfNull(assignment);

        if (assignment.ConcurrencyVersion < 0L ||
            assignment.ConcurrencyVersion == long.MaxValue)
        {
            throw AppException.Conflict(
                "The stocking assignment concurrency " +
                "version cannot be advanced.");
        }
    }

    /// <summary>
    /// Registers an effective stocking mutation on the lot.
    ///
    /// This method advances the lot concurrency version
    /// and updates its modification timestamp.
    ///
    /// It does not change declared inbound quantities,
    /// workflow status, StockedAt, or ClosedAt.
    ///
    /// The caller must persist the lot mutation together
    /// with the stocking assignment and audit record.
    /// </summary>
    private void MarkStockingLotMutation(
        CrabLot lot,
        DateTime now)
    {
        ArgumentNullException.ThrowIfNull(lot);

        if (now == default ||
            now.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "A valid UTC mutation timestamp is required.",
                nameof(now));
        }

        CrabLotStockingEligibilityGuard
            .EnsureLotVersionCanAdvance(lot);

        var nextVersion =
            checked(lot.ConcurrencyVersion + 1u);

        lot.UpdatedAt = now;

        lot.ConcurrencyVersion = nextVersion;

        _uow.CrabLots.Update(lot);
    }

    /// <summary>
    /// Creates a tracked stocking operation audit record
    /// using the existing application audit infrastructure.
    ///
    /// The caller is responsible for persisting the audit
    /// record inside the same serializable transaction
    /// as the corresponding domain mutation.
    ///
    /// Client-supplied notes are not included in the
    /// generated audit details.
    /// </summary>
    private async Task WriteStockingAuditAsync(
        Guid actorUserId,
        string action,
        CrabLot lot,
        CrabLotStockingAssignment assignment,
        string details,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(lot);
        ArgumentNullException.ThrowIfNull(assignment);

        ct.ThrowIfCancellationRequested();

        if (actorUserId == Guid.Empty ||
            lot.Id == Guid.Empty ||
            assignment.Id == Guid.Empty ||
            assignment.CrabLotId != lot.Id)
        {
            throw new InvalidOperationException(
                "The stocking audit context is invalid.");
        }

        if (string.IsNullOrWhiteSpace(action))
        {
            throw new ArgumentException(
                "A valid stocking audit action is required.",
                nameof(action));
        }

        await ConfigAudit.WriteAsync(
            _uow,
            actorUserId,
            action,
            "CrabLot",
            lot.Id,
            $"AssignmentId={assignment.Id}; " +
            $"InspectionReportId={assignment.InspectionReportId}; " +
            $"ResponsibleManagerId={assignment.AssignedByUserId}; " +
            $"AssignedStaffUserId={assignment.AssignedStaffUserId}; " +
            $"FarmingAreaId={assignment.FarmingAreaId}; " +
            $"TargetQuantity={assignment.TargetQuantity}; " +
            $"AssignmentStatus={assignment.Status}; " +
            $"AssignmentVersion={assignment.ConcurrencyVersion}; " +
            $"LotVersion={lot.ConcurrencyVersion}; " +
            details,
            ct);
    }

    /// <summary>
    /// Maps a canonical stocking assignment to its
    /// public application response contract.
    ///
    /// Domain entities are not exposed directly.
    /// </summary>
    private static CrabLotStockingAssignmentDto
        MapAssignment(
            CrabLotStockingAssignment assignment)
    {
        ArgumentNullException.ThrowIfNull(assignment);

        return new CrabLotStockingAssignmentDto
        {
            Id = assignment.Id,

            CrabLotId = assignment.CrabLotId,

            InspectionReportId =
                assignment.InspectionReportId,

            FarmingAreaId =
                assignment.FarmingAreaId,

            AssignedByUserId =
                assignment.AssignedByUserId,

            AssignedStaffUserId = assignment.AssignedStaffUserId,
            ActiveStaffUserIds = assignment.ActiveStaffUserIds ?? [assignment.AssignedStaffUserId],

            TargetQuantity =
                assignment.TargetQuantity,

            Status =
                assignment.Status.ToString(),

            AssignedAt =
                assignment.AssignedAt,

            StartedAt =
                assignment.StartedAt,

            Notes =
                assignment.Notes,

            ConcurrencyVersion =
                assignment.ConcurrencyVersion,

            CreatedAt =
                assignment.CreatedAt,

            UpdatedAt =
                assignment.UpdatedAt
        };
    }

    /// <summary>
    /// Maps a validated point-in-time capacity observation.
    ///
    /// The response does not represent physical reservation
    /// or a guarantee of future box availability.
    /// </summary>
    private static CrabLotStockingCapacityDto
        MapCapacity(
            CrabLotStockingCapacityContext capacity)
    {
        ArgumentNullException.ThrowIfNull(capacity);

        return new CrabLotStockingCapacityDto
        {
            FarmingAreaId =
                capacity.FarmingAreaId,

            TargetQuantity =
                capacity.TargetQuantity,

            AvailableBoxCount =
                capacity.AvailableBoxCount,

            RemainingCapacity =
                capacity.RemainingCapacity,

            ShortageQuantity =
                capacity.ShortageQuantity,

            HasSufficientCapacity =
                capacity.HasSufficientCapacity
        };
    }

    /// <summary>
    /// Maps the result of a successful stocking operation.
    ///
    /// Lot, assignment, and capacity information must
    /// refer to the same canonical stocking context.
    /// </summary>
    private static CrabLotStockingOperationDto
        MapOperation(
            CrabLot lot,
            CrabLotStockingAssignment assignment,
            CrabLotStockingCapacityContext capacity,
            bool changed)
    {
        ArgumentNullException.ThrowIfNull(lot);
        ArgumentNullException.ThrowIfNull(assignment);
        ArgumentNullException.ThrowIfNull(capacity);

        if (lot.Id == Guid.Empty ||
            assignment.CrabLotId != lot.Id ||
            capacity.CrabLotId != lot.Id ||
            capacity.FarmingAreaId !=
                assignment.FarmingAreaId ||
            capacity.TargetQuantity !=
                assignment.TargetQuantity ||
            capacity.AvailableBoxCount <= 0)
        {
            throw new InvalidOperationException(
                "The stocking operation response contains " +
                "inconsistent canonical information.");
        }

        return new CrabLotStockingOperationDto
        {
            CrabLotId =
                lot.Id,

            LotCode =
                lot.LotCode,

            LotStatus =
                lot.Status,

            StockedAt =
                lot.StockedAt,

            ClosedAt =
                lot.ClosedAt,

            LotConcurrencyVersion =
                lot.ConcurrencyVersion,

            Assignment =
                MapAssignment(assignment),

            Capacity =
                MapCapacity(capacity),

            Changed =
                changed
        };
    }

    /// <summary>
    /// Creates a successful application response for
    /// a completed stocking operation.
    ///
    /// The enclosing UnitOfWork transaction must
    /// successfully commit before the response is
    /// returned to the external caller.
    /// </summary>
    private static ApiResponse<CrabLotStockingOperationDto>
        CreateOperationResponse(
            CrabLot lot,
            CrabLotStockingAssignment assignment,
            CrabLotStockingCapacityContext capacity,
            bool changed,
            string message)
    {
        var response =
            MapOperation(
                lot,
                assignment,
                capacity,
                changed);

        return ApiResponse<CrabLotStockingOperationDto>.Ok(
            response,
            message);
    }
}

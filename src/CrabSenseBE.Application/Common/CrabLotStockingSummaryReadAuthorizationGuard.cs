
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Represents an authorized read context for a canonical
/// stocking summary.
///
/// This context does not grant mutation permissions or
/// authorize subsequent summary submission.
/// </summary>
internal sealed record
    AuthorizedCrabLotStockingSummaryReadContext(
        AppUser Actor,
        Guid FarmAdministratorId,
        CrabLot Lot,
        CrabLotStockingAssignment Assignment,
        AcceptedCrabLotInspectionContext AcceptedInspection)
{
    public Guid CrabLotId =>
        Lot.Id;

    public Guid FarmingAreaId =>
        Assignment.FarmingAreaId;

    public Guid ResponsibleManagerId =>
        Assignment.AssignedByUserId;

    public Guid AssignedStaffUserId =>
        Assignment.AssignedStaffUserId;

    public int TargetQuantity =>
        Assignment.TargetQuantity;

    public bool IsAssignedStaff =>
        Actor.Role == UserRole.FarmStaff &&
        Actor.Id == Assignment.AssignedStaffUserId;

    public bool IsResponsibleManager =>
        Actor.Role == UserRole.FarmManager &&
        Actor.Id == Assignment.AssignedByUserId;

    public bool IsOwningFarmAdministrator =>
        Actor.Role == UserRole.FarmAdministrator &&
        Actor.Id == FarmAdministratorId;
}

/// <summary>
/// Establishes dedicated read authorization for canonical
/// stocking summaries.
///
/// Existing stocking task authorization is preserved.
/// Farm Administrator access is limited to summary reads
/// within exclusively owned farming areas.
///
/// All operations must execute inside the caller's
/// consistent-read and authorization coordination boundary.
/// </summary>
internal sealed class
    CrabLotStockingSummaryReadAuthorizationGuard
{
    private readonly IUnitOfWork _uow;

    private readonly FarmAreaScope _areaScope;

    private readonly FarmOwnershipGuard _ownershipGuard;

    private readonly CrabLotInspectionAuthorizationGuard
        _inspectionAuthorization;

    private readonly CrabLotStockingAuthorizationGuard
        _stockingAuthorization;

    private readonly CrabLotStockingReadAuthorizationGuard
        _stockingReadAuthorization;

    private readonly CrabLotAcceptedInspectionResolver
        _inspectionResolver;

    public CrabLotStockingSummaryReadAuthorizationGuard(
        IUnitOfWork uow,
        ICurrentUserService currentUser)
    {
        _uow = uow
            ?? throw new ArgumentNullException(nameof(uow));

        ArgumentNullException.ThrowIfNull(currentUser);

        _areaScope =
            new FarmAreaScope(
                uow,
                currentUser);

        _ownershipGuard =
            new FarmOwnershipGuard(uow);

        _inspectionAuthorization =
            new CrabLotInspectionAuthorizationGuard(
                uow,
                currentUser);

        _stockingAuthorization =
            new CrabLotStockingAuthorizationGuard(
                uow,
                currentUser);

        _stockingReadAuthorization =
            new CrabLotStockingReadAuthorizationGuard(
                uow,
                currentUser);

        _inspectionResolver =
            new CrabLotAcceptedInspectionResolver(uow);
    }

    /// <summary>
    /// Requires current persisted authorization to read
    /// the canonical stocking summary of a crab lot.
    /// </summary>
    internal async Task<
        AuthorizedCrabLotStockingSummaryReadContext>
        RequireReadAccessAsync(
            Guid crabLotId,
            CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot identifier is required.");
        }

        var actor =
            await _areaScope.CurrentUserAsync(ct);

        if (actor is null ||
            actor.Id == Guid.Empty ||
            !actor.IsActive)
        {
            throw AppException.Unauthorized(
                "An active authenticated account is required.");
        }

        switch (actor.Role)
        {
            case UserRole.FarmManager:
            case UserRole.FarmStaff:

                return await RequireOperationalReadAccessAsync(
                    actor,
                    crabLotId,
                    ct);

            case UserRole.FarmAdministrator:

                return await RequireAdministratorReadAccessAsync(
                    actor,
                    crabLotId,
                    ct);

            default:

                throw AppException.Forbidden(
                    "The current account cannot access " +
                    "stocking summaries.");
        }
    }

    /// <summary>
    /// Reuses the existing task-specific read authorization
    /// for the responsible Manager and assigned Staff.
    ///
    /// No existing operational permission is expanded.
    /// </summary>
    private async Task<
        AuthorizedCrabLotStockingSummaryReadContext>
        RequireOperationalReadAccessAsync(
            AppUser actor,
            Guid crabLotId,
            CancellationToken ct)
    {
        Guid? summaryArea = null;
        if (actor.Role == UserRole.FarmManager)
        {
            summaryArea = (await _uow.CrabLotStockingSummaries.FindAsync(s => s.CrabLotId == crabLotId, ct))
                .OrderByDescending(s => s.Revision).Select(s => (Guid?)s.FarmingAreaId).FirstOrDefault();
            if (!summaryArea.HasValue)
                summaryArea = (await _uow.CrabLotStockingAssignments.FindAsync(a => a.CrabLotId == crabLotId, ct))
                    .Where(a => a.AssignedByUserId == actor.Id)
                    .OrderBy(a => a.FarmingAreaId).Select(a => (Guid?)a.FarmingAreaId).FirstOrDefault();
        }
        var context =
            await _stockingReadAuthorization
                .RequireReadAccessAsync(crabLotId, ct, summaryArea);

        if (context.Actor.Id != actor.Id ||
            context.Actor.Role != actor.Role ||
            context.FarmAdministratorId == Guid.Empty)
        {
            throw AppException.Forbidden(
                "The stocking summary authorization " +
                "context is inconsistent.");
        }

        if (!context.IsAssignedStaff &&
            !context.IsResponsibleManager)
        {
            throw AppException.Forbidden(
                "The current account is not responsible " +
                "for this stocking assignment.");
        }

        ct.ThrowIfCancellationRequested();

        return new
            AuthorizedCrabLotStockingSummaryReadContext(
                context.Actor,
                context.FarmAdministratorId,
                context.Lot,
                context.Assignment,
                context.AcceptedInspection);
    }

    /// <summary>
    /// Requires exclusive ownership of every persisted
    /// farming area associated with the requested lot.
    ///
    /// Historical Manager and Staff employment activity
    /// is not an independent requirement for an owning
    /// Farm Administrator to read a summary.
    /// </summary>
    private async Task<
        AuthorizedCrabLotStockingSummaryReadContext>
        RequireAdministratorReadAccessAsync(
            AppUser actor,
            Guid crabLotId,
            CancellationToken ct)
    {
        var administrator =
            await _ownershipGuard
                .RequireFarmAdministratorAsync(
                    actor.Id,
                    ct);

        if (administrator.Id != actor.Id)
        {
            throw AppException.Forbidden(
                "The Farm Administrator authorization " +
                "context is inconsistent.");
        }

        // Establish persisted area ownership before
        // reading stocking assignment or summary data.
        var lotAreaIds =
            await _inspectionAuthorization
                .RequirePersistedLotAreaIdsAsync(
                    crabLotId,
                    ct);

        await _ownershipGuard.RequireOwnedAreasAsync(
            administrator.Id,
            lotAreaIds,
            ct);

        var lot =
            await _uow.CrabLots.GetByIdAsync(
                crabLotId,
                ct)
            ?? throw AppException.NotFound(
                "CrabLot");

        var summaryArea = (await _uow.CrabLotStockingSummaries.FindAsync(s => s.CrabLotId == crabLotId, ct))
            .OrderByDescending(s => s.Revision).Select(s => (Guid?)s.FarmingAreaId).FirstOrDefault();
        var assignment =
            await _stockingAuthorization
                .LoadSingleAssignmentAsync(
                    crabLotId,
                    ct, summaryArea)
            ?? throw AppException.NotFound(
                "CrabLotStockingAssignment");

        if (assignment.FarmingAreaId == Guid.Empty ||
            !lotAreaIds.Contains(
                assignment.FarmingAreaId))
        {
            throw AppException.Conflict(
                "The stocking assignment execution area " +
                "does not match the authorized crab lot.");
        }

        // Verify employee ownership without requiring
        // the historical participants to remain active.
        var responsibleManager =
            await _ownershipGuard.RequireOwnedEmployeeAsync(
                administrator.Id,
                assignment.AssignedByUserId,
                UserRole.FarmManager,
                ct);

        var assignedStaff =
            await _ownershipGuard.RequireOwnedEmployeeAsync(
                administrator.Id,
                assignment.AssignedStaffUserId,
                UserRole.FarmStaff,
                ct);

        if (responsibleManager.Id !=
                assignment.AssignedByUserId ||
            assignedStaff.Id !=
                assignment.AssignedStaffUserId ||
            responsibleManager.Id == assignedStaff.Id)
        {
            throw AppException.Conflict(
                "The stocking assignment participant " +
                "identities are inconsistent.");
        }

        // Validate canonical accepted inspection
        // provenance independently of the current actor.
        var acceptedInspection =
            await _inspectionResolver.ResolveAsync(
                lot,
                ct);

        if (acceptedInspection.ResponsibleManagerId !=
            responsibleManager.Id)
        {
            throw AppException.Conflict(
                "The stocking assignment does not match " +
                "the responsible inspection Manager.");
        }

        // Reuse existing canonical assignment and
        // lifecycle validation without impersonating
        // the responsible Manager or assigned Staff.
        CrabLotStockingReadAuthorizationGuard
            .ValidateReadableAssignment(
                lot,
                assignment,
                acceptedInspection,
                lotAreaIds);

        ct.ThrowIfCancellationRequested();

        return new
            AuthorizedCrabLotStockingSummaryReadContext(
                administrator,
                administrator.Id,
                lot,
                assignment,
                acceptedInspection);
    }
}

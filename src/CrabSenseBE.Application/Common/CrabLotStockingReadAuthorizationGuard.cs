
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Represents an authorized read context for a
/// canonical crab lot stocking assignment.
///
/// This context permits task-specific read access only.
/// It does not establish mutation authorization or
/// expand the actor's general farming area permissions.
/// </summary>
internal sealed record AuthorizedCrabLotStockingReadContext(
    AppUser Actor,
    AppUser ResponsibleManager,
    Guid FarmAdministratorId,
    CrabLot Lot,
    CrabLotStockingAssignment Assignment,
    AcceptedCrabLotInspectionContext AcceptedInspection)
{
    public Guid CrabLotId =>
        Lot.Id;

    public Guid FarmingAreaId =>
        Assignment.FarmingAreaId;

    public int TargetQuantity =>
        Assignment.TargetQuantity;

    public bool IsResponsibleManager =>
        Actor.Role == UserRole.FarmManager &&
        Actor.Id == ResponsibleManager.Id;

    public bool IsAssignedStaff =>
        Actor.Role == UserRole.FarmStaff &&
        Assignment.HasActiveStaff(Actor.Id);
}

/// <summary>
/// Enforces task-specific read authorization for
/// independent crab lot stocking assignments.
///
/// Unlike mutation authorization, this guard supports
/// both unstarted and started stocking assignments.
///
/// Capacity availability, expected concurrency versions,
/// and pre-start lot eligibility are not read requirements.
///
/// This guard does not modify domain entities, create
/// audit records, or persist changes.
/// </summary>
internal sealed class CrabLotStockingReadAuthorizationGuard
{
    private readonly IUnitOfWork _uow;

    private readonly FarmAreaScope _areaScope;

    private readonly CrabLotInspectionAuthorizationGuard
        _inspectionAuthorization;

    private readonly CrabLotStockingAuthorizationGuard
        _stockingAuthorization;

    private readonly CrabLotAcceptedInspectionResolver
        _inspectionResolver;
    private readonly CrabLotStockingEligibilityGuard _eligibility;

    public CrabLotStockingReadAuthorizationGuard(
        IUnitOfWork uow,
        ICurrentUserService currentUser)
    {
        _uow = uow
            ?? throw new ArgumentNullException(nameof(uow));

        ArgumentNullException.ThrowIfNull(currentUser);

        _areaScope = new FarmAreaScope(
            uow,
            currentUser);

        _inspectionAuthorization =
            new CrabLotInspectionAuthorizationGuard(
                uow,
                currentUser);

        _stockingAuthorization =
            new CrabLotStockingAuthorizationGuard(
                uow,
                currentUser);

        _inspectionResolver =
            new CrabLotAcceptedInspectionResolver(uow);
        _eligibility = new CrabLotStockingEligibilityGuard(uow);
    }

    /// <summary>
    /// Resolves the authenticated persisted actor
    /// for stocking read operations.
    ///
    /// Only active Farm Managers and Farm Staff
    /// may access stocking assignments.
    /// </summary>
    public async Task<AppUser> RequireReadActorAsync(
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var actor =
            await _areaScope.CurrentUserAsync(ct);

        if (actor is null ||
            actor.Id == Guid.Empty ||
            !actor.IsActive)
        {
            throw AppException.Unauthorized(
                "An active authenticated account is required.");
        }

        if (actor.Role != UserRole.FarmManager &&
            actor.Role != UserRole.FarmStaff)
        {
            throw AppException.Forbidden(
                "Only Farm Managers and Farm Staff " +
                "may access stocking assignments.");
        }

        if (actor.OwningFarmAdministratorId
                is not Guid ownerId ||
            ownerId == Guid.Empty)
        {
            throw AppException.Forbidden(
                "The current account does not have valid " +
                "Farm Administrator ownership.");
        }

        // Validate current operational authorization.
        // A stocking assignment must not bypass the
        // existing farming area ownership boundary.
        var allowedAreaIds =
            await _areaScope.AreaIdsAsync(ct);

        if (allowedAreaIds is null ||
            allowedAreaIds.Count == 0)
        {
            throw AppException.Forbidden(
                "The current account does not have valid " +
                "farming area authorization.");
        }

        if (actor.Role == UserRole.FarmStaff &&
            allowedAreaIds.Count != 1)
        {
            throw AppException.Forbidden(
                "The Farm Staff must have exactly one " +
                "authorized farming area.");
        }

        ct.ThrowIfCancellationRequested();

        return actor;
    }

    /// <summary>
    /// Requires authorized read access to the canonical
    /// stocking assignment associated with a crab lot.
    ///
    /// The caller must execute this operation inside
    /// the appropriate consistent-read transaction
    /// and authorization coordination boundary.
    /// </summary>
    public async Task<AuthorizedCrabLotStockingReadContext>
        RequireReadAccessAsync(
            Guid crabLotId,
            CancellationToken ct = default, Guid? areaId = null)
    {
        ct.ThrowIfCancellationRequested();

        if (crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot identifier is required.");
        }

        var actor =
            await RequireReadActorAsync(ct);

        if (actor.Role == UserRole.FarmManager)
        {
            return await RequireManagerReadAccessAsync(
                actor,
                crabLotId,
                ct, areaId);
        }

        if (actor.Role == UserRole.FarmStaff)
        {
            return await RequireStaffReadAccessAsync(
                actor,
                crabLotId,
                ct, areaId);
        }

        throw AppException.Forbidden(
            "The current account cannot access " +
            "stocking assignments.");
    }

    /// <summary>
    /// Requires the authenticated Manager to remain
    /// the responsible Manager with whole-lot access.
    ///
    /// The historical assigned Staff member is not
    /// required to remain active or eligible.
    /// </summary>
    private async Task<AuthorizedCrabLotStockingReadContext>
        RequireManagerReadAccessAsync(
            AppUser actor,
            Guid crabLotId,
            CancellationToken ct, Guid? areaId)
    {
        var lotContext =
            await _inspectionAuthorization
                .RequireWholeLotManagerAsync(
                    crabLotId,
                    ct);

        if (lotContext.Manager.Id != actor.Id ||
            actor.OwningFarmAdministratorId !=
                lotContext.FarmAdministratorId)
        {
            throw AppException.Forbidden(
                "The current Manager authorization " +
                "context is inconsistent.");
        }

        var assignment =
            await _stockingAuthorization
                .LoadSingleAssignmentAsync(
                    crabLotId,
                    ct, areaId);

        if (assignment is null)
        {
            throw AppException.NotFound(
                "CrabLotStockingAssignment");
        }

        if (assignment.AssignedByUserId !=
            actor.Id)
        {
            throw AppException.Forbidden(
                "Only the responsible inspection Manager " +
                "may access this stocking assignment.");
        }

        // Resolve the canonical inspection without
        // requiring the lot to remain unstocked.
        var acceptedInspection =
            await _inspectionResolver.ResolveAsync(
                lotContext.Lot,
                ct);

        if (acceptedInspection.ResponsibleManagerId !=
            actor.Id)
        {
            throw AppException.Forbidden(
                "The current Manager is not the " +
                "responsible inspection Manager.");
        }

        ValidateReadableAssignment(
            lotContext.Lot,
            assignment,
            acceptedInspection,
            lotContext.FarmingAreaIds,
            await _eligibility.ResolveAreaTargetsAsync(crabLotId, acceptedInspection.TargetQuantity, ct));

        ct.ThrowIfCancellationRequested();

        return new AuthorizedCrabLotStockingReadContext(
            actor,
            lotContext.Manager,
            lotContext.FarmAdministratorId,
            lotContext.Lot,
            assignment,
            acceptedInspection);
    }

    /// <summary>
    /// Requires the authenticated Staff member to
    /// remain assigned to the stocking operation.
    ///
    /// Historical inspection responsibility does not
    /// establish stocking read authorization.
    ///
    /// The current membership and responsible Manager
    /// must continue to satisfy ownership requirements.
    /// </summary>
    private async Task<AuthorizedCrabLotStockingReadContext>
        RequireStaffReadAccessAsync(
            AppUser actor,
            Guid crabLotId,
            CancellationToken ct, Guid? areaId)
    {
        var ownerId =
            actor.OwningFarmAdministratorId
            ?? throw AppException.Forbidden(
                "The Farm Staff does not have valid ownership.");

        var allowed = await _areaScope.AreaIdsAsync(ct);
        if (allowed is null || allowed.Count != 1 || (areaId.HasValue && areaId != allowed.Single()))
            throw AppException.Forbidden("Khu không thuộc nhân viên hiện tại.");

        var assignment =
            await _stockingAuthorization
                .LoadSingleAssignmentAsync(
                    crabLotId,
                    ct, allowed.Single());

        // Do not disclose whether an unrelated Staff
        // member's requested stocking task exists.
        if (assignment is null ||
            !assignment.HasActiveStaff(actor.Id))
        {
            throw AppException.Forbidden(
                "The current Farm Staff is not authorized " +
                "for this stocking assignment.");
        }

        var allowedAreaIds =
            await _areaScope.AreaIdsAsync(ct);

        if (allowedAreaIds is null ||
            allowedAreaIds.Count != 1 ||
            assignment.FarmingAreaId == Guid.Empty ||
            !allowedAreaIds.Contains(
                assignment.FarmingAreaId))
        {
            throw AppException.Forbidden(
                "The stocking assignment does not match " +
                "the Staff's current farming area.");
        }

        var lot =
            await _uow.CrabLots.GetByIdAsync(
                crabLotId,
                ct)
            ?? throw AppException.NotFound("CrabLot");

        var lotAreaIds =
            await _inspectionAuthorization
                .RequirePersistedLotAreaIdsAsync(
                    crabLotId,
                    ct);

        // Validate current Staff membership against
        // the stocking task rather than inspection Staff.
        var membership =
            await _inspectionAuthorization
                .RequireValidStaffMembershipAsync(
                    actor,
                    assignment.AssignedByUserId,
                    ownerId,
                    lotAreaIds,
                    ct);

        if (membership.StaffUserId != actor.Id ||
            membership.ManagerUserId !=
                assignment.AssignedByUserId ||
            membership.FarmingAreaId !=
                assignment.FarmingAreaId)
        {
            throw AppException.Forbidden(
                "The current Staff membership does not " +
                "match the stocking assignment.");
        }

        // Validate the responsible Manager without
        // impersonating the Manager as the current actor.
        var responsibleManager =
            await _inspectionAuthorization
                .RequirePersistedWholeLotManagerAsync(
                    assignment.AssignedByUserId,
                    ownerId,
                    lotAreaIds,
                    ct);

        var acceptedInspection =
            await _inspectionResolver.ResolveAsync(
                lot,
                ct);

        ValidateReadableAssignment(
            lot,
            assignment,
            acceptedInspection,
            lotAreaIds,
            await _eligibility.ResolveAreaTargetsAsync(crabLotId, acceptedInspection.TargetQuantity, ct));

        if (responsibleManager.Id !=
                acceptedInspection.ResponsibleManagerId ||
            responsibleManager.Id !=
                assignment.AssignedByUserId)
        {
            throw AppException.Conflict(
                "The stocking assignment does not match " +
                "the responsible inspection Manager.");
        }

        ct.ThrowIfCancellationRequested();

        return new AuthorizedCrabLotStockingReadContext(
            actor,
            responsibleManager,
            ownerId,
            lot,
            assignment,
            acceptedInspection);
    }

    /// <summary>
    /// Validates canonical assignment references
    /// and persisted stocking lifecycle consistency.
    ///
    /// This validation intentionally does not require
    /// pre-start eligibility, available capacity,
    /// or the absence of registered crabs.
    /// </summary>
    internal static void ValidateReadableAssignment(
        CrabLot lot,
        CrabLotStockingAssignment assignment,
        AcceptedCrabLotInspectionContext acceptedInspection,
        IReadOnlyList<Guid> lotAreaIds,
        IReadOnlyDictionary<Guid, int>? areaTargets = null)
    {
        ArgumentNullException.ThrowIfNull(lot);
        ArgumentNullException.ThrowIfNull(assignment);
        ArgumentNullException.ThrowIfNull(acceptedInspection);
        ArgumentNullException.ThrowIfNull(lotAreaIds);

        if (lot.Id == Guid.Empty ||
            acceptedInspection.CrabLotId != lot.Id ||
            acceptedInspection.TargetQuantity <= 0)
        {
            throw AppException.Conflict(
                "The accepted inspection contains invalid " +
                "stocking information.");
        }

        // Reuse the canonical reference validation.
        //
        // Constructing this context does not execute
        // the mutation-only pre-start eligibility guard.
        var canonicalContext =
            new EligibleCrabLotStockingContext(
                lot,
                acceptedInspection, areaTargets);

        CrabLotStockingAuthorizationGuard
            .ValidateCanonicalAssignment(
                assignment,
                canonicalContext,
                lotAreaIds);

        if (assignment.CreatedAt == default ||
            assignment.AssignedAt == default ||
            assignment.CreatedAt.Kind != DateTimeKind.Utc ||
            assignment.AssignedAt.Kind != DateTimeKind.Utc ||
            assignment.AssignedAt < assignment.CreatedAt)
        {
            throw AppException.Conflict(
                "The stocking assignment contains invalid " +
                "assignment timestamps.");
        }

        if (assignment.UpdatedAt is DateTime updatedAt &&
            (
                updatedAt == default ||
                updatedAt.Kind != DateTimeKind.Utc ||
                updatedAt < assignment.AssignedAt
            ))
        {
            throw AppException.Conflict(
                "The stocking assignment contains an " +
                "invalid modification timestamp.");
        }

        switch (assignment.Status)
        {
            case CrabLotStockingAssignmentStatus.Assigned:

                if (assignment.StartedAt.HasValue ||
                    (areaTargets is null && lot.StockedAt.HasValue))
                {
                    throw AppException.Conflict(
                        "An unstarted stocking assignment " +
                        "contains inconsistent start information.");
                }

                break;

            case CrabLotStockingAssignmentStatus.InProgress:

            case CrabLotStockingAssignmentStatus.SummarySubmitted:

            case CrabLotStockingAssignmentStatus.Completed:

                if (assignment.StartedAt
                        is not DateTime startedAt ||
                    lot.StockedAt
                        is not DateTime stockedAt ||
                    startedAt == default ||
                    stockedAt == default ||
                    startedAt.Kind != DateTimeKind.Utc ||
                    stockedAt.Kind != DateTimeKind.Utc ||
                    startedAt < assignment.AssignedAt ||
                    (areaTargets is null ? startedAt != stockedAt : startedAt < stockedAt))
                {
                    throw AppException.Conflict(
                        "The stocking assignment and crab lot " +
                        "contain inconsistent start timestamps.");
                }

                if (assignment.UpdatedAt
                        is not DateTime lastUpdatedAt ||
                    lastUpdatedAt < startedAt)
                {
                    throw AppException.Conflict(
                        "The started stocking assignment " +
                        "contains invalid modification metadata.");
                }

                break;

            default:

                throw AppException.Conflict(
                    "The stocking assignment contains " +
                    "an unsupported lifecycle status.");
        }
    }
}

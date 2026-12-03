
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Represents the authorized context for a whole-lot
/// Farm Manager inspection.
/// </summary>
internal sealed record AuthorizedCrabLotInspectionContext(
    AppUser Manager,
    Guid FarmAdministratorId,
    CrabLot Lot,
    IReadOnlyList<Guid> FarmingAreaIds);

/// <summary>
/// Represents an eligible Staff member selected
/// for a delegated whole-lot inspection.
/// </summary>
internal sealed record EligibleCrabLotInspectionStaffContext(
    AppUser Staff,
    FarmStaffAssignment Membership,
    Guid FarmingAreaId);

/// <summary>
/// Represents the authorized responsible Manager
/// of an existing inspection assignment.
/// </summary>
internal sealed record AuthorizedCrabLotInspectionManagerContext(
    AuthorizedCrabLotInspectionContext LotContext,
    CrabLotInspectionAssignment Assignment);

/// <summary>
/// Represents an authenticated Staff member authorized
/// to operate on a specific delegated inspection task.
///
/// This context does not grant general operational
/// access to other farming areas of the crab lot.
/// </summary>
internal sealed record AuthorizedCrabLotInspectionStaffContext(
    AppUser Staff,
    AppUser ResponsibleManager,
    Guid FarmAdministratorId,
    CrabLot Lot,
    CrabLotInspectionAssignment Assignment,
    FarmStaffAssignment Membership,
    IReadOnlyList<Guid> FarmingAreaIds);

/// <summary>
/// Enforces strict actor, ownership, and whole-lot area authorization
/// for inbound crab lot inspections.
///
/// This guard does not permit unscoped execution,
/// including legacy unscoped test execution.
///
/// Authorization must be evaluated inside the transaction
/// that persists the inspection and crab lot transition.
/// </summary>
internal sealed class CrabLotInspectionAuthorizationGuard
{
    private readonly IUnitOfWork _uow;

    private readonly FarmAreaScope _areaScope;
    private readonly FarmOwnershipGuard _ownershipGuard;

    /// <summary>
    /// Represents an authorized Manager read context.
    ///
    /// An inspection assignment may not exist yet.
    /// Existing assignments are visible only to their
    /// responsible Manager.
    /// </summary>
    internal sealed record AuthorizedCrabLotInspectionManagerReadContext(
        AuthorizedCrabLotInspectionContext LotContext,
        CrabLotInspectionAssignment? Assignment);

    public CrabLotInspectionAuthorizationGuard(
        IUnitOfWork uow,
        ICurrentUserService currentUser)
    {
        _uow = uow
            ?? throw new ArgumentNullException(nameof(uow));

        ArgumentNullException.ThrowIfNull(currentUser);

        _areaScope = new FarmAreaScope(
            uow,
            currentUser);
            _ownershipGuard = new FarmOwnershipGuard(uow);
    }

    /// <summary>
    /// Requires an active Farm Manager with valid ownership
    /// and operational authorization.
    ///
    /// The persisted account role is authoritative.
    /// </summary>
    private async Task<AppUser> RequireActiveManagerAsync(
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var manager = await _areaScope.CurrentUserAsync(ct);

        // Never permit the unscoped execution path.
        if (manager is null)
        {
            throw AppException.Unauthorized(
                "Authentication is required.");
        }

        if (manager.Id == Guid.Empty ||
            !manager.IsActive)
        {
            throw AppException.Unauthorized(
                "The current account is invalid or inactive.");
        }

        if (manager.Role != UserRole.FarmManager)
        {
            throw AppException.Forbidden(
                "Only an active Farm Manager may perform a direct crab lot inspection.");
        }

        if (manager.OwningFarmAdministratorId is not Guid ownerId ||
            ownerId == Guid.Empty)
        {
            throw AppException.Forbidden(
                "The Farm Manager does not have valid Farm Administrator ownership.");
        }

        return manager;
    }

    /// <summary>
    /// Requires authorization over every farming area
    /// associated with the specified crab lot.
    ///
    /// Lot and area information is loaded from persistence.
    /// Client-supplied area identifiers are never used
    /// as authorization evidence.
    /// </summary>
    public async Task<AuthorizedCrabLotInspectionContext>
        RequireWholeLotManagerAsync(
            Guid crabLotId,
            CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot identifier is required.");
        }

        // Resolve the authenticated persisted Manager
        // before accessing the requested crab lot.
        var manager = await RequireActiveManagerAsync(ct);

        var ownerId =
            manager.OwningFarmAdministratorId
            ?? throw AppException.Forbidden(
                "The Farm Manager does not have valid Farm Administrator ownership.");

        // Reuse the existing operational scope resolver.
        //
        // For Farm Managers, this validates explicit ownership,
        // Manager assignments, area ownership, and the active
        // owning Farm Administrator.
        var allowedAreaIds =
            await _areaScope.AreaIdsAsync(ct);

        if (allowedAreaIds is null ||
            allowedAreaIds.Count == 0)
        {
            throw AppException.Forbidden(
                "The Farm Manager does not have valid farming area authorization.");
        }

        // Load the lot using its server-side identifier.
        var lot = await _uow.CrabLots.GetByIdAsync(
            crabLotId,
            ct);

        if (lot is null)
        {
            throw AppException.NotFound("CrabLot");
        }

        // Load the complete persisted area scope of the lot.
        var areaLinks =
            (await _uow.CrabLotAreas.FindAsync(
                link => link.CrabLotId == crabLotId,
                ct))
            .ToList();

        if (areaLinks.Count == 0)
        {
            throw AppException.Forbidden(
                "The crab lot does not have valid farming area assignments.");
        }

        // Fail closed for inconsistent relationship data.
        if (areaLinks.Any(link =>
                link.CrabLotId != crabLotId ||
                link.FarmingAreaId == Guid.Empty))
        {
            throw AppException.Forbidden(
                "The crab lot contains invalid farming area assignments.");
        }

        var lotAreaIds = areaLinks
            .Select(link => link.FarmingAreaId)
            .Distinct()
            .OrderBy(areaId => areaId)
            .ToArray();

        if (lotAreaIds.Length == 0)
        {
            throw AppException.Forbidden(
                "The crab lot does not have valid farming area assignments.");
        }

        // Partial area access does not authorize
        // an operation affecting the entire lot.
        if (lotAreaIds.Any(areaId =>
                !allowedAreaIds.Contains(areaId)))
        {
            throw AppException.Forbidden(
                "The Farm Manager must be authorized to manage every farming area associated with the crab lot.");
        }

        return new AuthorizedCrabLotInspectionContext(
            manager,
            ownerId,
            lot,
            Array.AsReadOnly(lotAreaIds));
    }

    /// <summary>
    /// Requires an eligible Staff member for a delegated
    /// whole-lot inspection.
    ///
    /// The Manager must already have an authorized whole-lot context.
    ///
    /// The selected Staff must belong to the same Farm Administrator,
    /// have exactly one current membership, report to the responsible
    /// Manager, and belong to a farming area associated with the lot.
    ///
    /// This method does not create or modify an inspection assignment.
    /// </summary>
    public async Task<EligibleCrabLotInspectionStaffContext>
        RequireEligibleStaffAsync(
            AuthorizedCrabLotInspectionContext managerContext,
            Guid staffUserId,
            CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(managerContext);

        ct.ThrowIfCancellationRequested();

        if (staffUserId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "A valid Staff user identifier is required.");
        }

        if (staffUserId == managerContext.Manager.Id)
        {
            throw AppException.BadRequest(
                "The responsible Manager cannot be assigned as Staff.");
        }

        var staff = await _ownershipGuard.RequireOwnedEmployeeAsync(
            managerContext.FarmAdministratorId,
            staffUserId,
            UserRole.FarmStaff,
            ct);

        if (staff.Id != staffUserId ||
            !staff.IsActive)
        {
            throw AppException.Forbidden(
                "The selected Farm Staff is invalid or inactive.");
        }

        var membership =
            await RequireValidStaffMembershipAsync(
                staff,
                managerContext.Manager.Id,
                managerContext.FarmAdministratorId,
                managerContext.FarmingAreaIds,
                ct);

        return new EligibleCrabLotInspectionStaffContext(
            staff,
            membership,
            membership.FarmingAreaId);
    }

    /// <summary>
    /// Requires the authenticated Manager to remain authorized
    /// over the entire lot and to be the responsible Manager
    /// of the existing inspection assignment.
    ///
    /// Existing Staff membership is intentionally not revalidated
    /// by this operation.
    ///
    /// This allows the responsible Manager to review a previously
    /// valid submitted report after the inspector's account
    /// has been reassigned or deactivated.
    /// </summary>
    public async Task<AuthorizedCrabLotInspectionManagerContext>
        RequireResponsibleManagerAsync(
            Guid crabLotId,
            CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var managerContext =
            await RequireWholeLotManagerAsync(
                crabLotId,
                ct);

        var assignment =
            await RequireExistingInspectionAssignmentAsync(
                crabLotId,
                ct);

        if (assignment.AssignedByUserId !=
            managerContext.Manager.Id)
        {
            throw AppException.Forbidden(
                "Only the responsible Manager may operate on this inspection assignment.");
        }

        ValidatePersistedInspectionAssignment(
            assignment,
            crabLotId,
            managerContext.FarmingAreaIds);

        return new AuthorizedCrabLotInspectionManagerContext(
            managerContext,
            assignment);
    }

    /// <summary>
    /// Requires the authenticated Staff member to remain
    /// authorized for a specific delegated inspection task.
    ///
    /// The current Staff membership must match the persisted
    /// inspection assignment's inspector, farming area,
    /// and responsible Manager.
    ///
    /// The responsible Manager must retain valid authorization
    /// over every farming area associated with the crab lot.
    ///
    /// This method grants inspection-task authorization only.
    /// </summary>
    public async Task<AuthorizedCrabLotInspectionStaffContext>
        RequireAssignedStaffAsync(
            Guid crabLotId,
            CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot identifier is required.");
        }

        var staff = await _areaScope.CurrentUserAsync(ct);

        if (staff is null ||
            staff.Id == Guid.Empty ||
            !staff.IsActive)
        {
            throw AppException.Unauthorized(
                "An active authenticated account is required.");
        }

        if (staff.Role != UserRole.FarmStaff)
        {
            throw AppException.Forbidden(
                "Only the assigned Farm Staff may perform this inspection operation.");
        }

        if (staff.OwningFarmAdministratorId
            is not Guid ownerId ||
            ownerId == Guid.Empty)
        {
            throw AppException.Forbidden(
                "The Farm Staff does not have valid Farm Administrator ownership.");
        }

        // Preserve the global Staff operational authorization
        // contract without expanding the Staff's area scope.
        var allowedAreaIds =
            await _areaScope.AreaIdsAsync(ct);

        if (allowedAreaIds is null ||
            allowedAreaIds.Count != 1)
        {
            throw AppException.Forbidden(
                "The Farm Staff does not have a valid current farming area assignment.");
        }

        var assignment =
            await RequireExistingInspectionAssignmentAsync(
                crabLotId,
                ct);

        if (assignment.InspectionMode !=
                CrabLotInspectionMode.StaffInspection ||
            assignment.InspectorUserId != staff.Id)
        {
            throw AppException.Forbidden(
                "The current Farm Staff is not assigned to this inspection.");
        }

        if (assignment.FarmingAreaId is not Guid assignedAreaId ||
            assignedAreaId == Guid.Empty ||
            !allowedAreaIds.Contains(assignedAreaId))
        {
            throw AppException.Forbidden(
                "The inspection assignment no longer matches the Staff's current farming area.");
        }

        var lot =
            await _uow.CrabLots.GetByIdAsync(
                crabLotId,
                ct)
            ?? throw AppException.NotFound("CrabLot");

        var lotAreaIds =
            await RequirePersistedLotAreaIdsAsync(
                crabLotId,
                ct);

        ValidatePersistedInspectionAssignment(
            assignment,
            crabLotId,
            lotAreaIds);

        var membership =
            await RequireValidStaffMembershipAsync(
                staff,
                assignment.AssignedByUserId,
                ownerId,
                lotAreaIds,
                ct);

        if (membership.FarmingAreaId != assignedAreaId)
        {
            throw AppException.Forbidden(
                "The current Staff membership does not match the inspection assignment.");
        }

        var responsibleManager =
            await RequirePersistedWholeLotManagerAsync(
                assignment.AssignedByUserId,
                ownerId,
                lotAreaIds,
                ct);

        return new AuthorizedCrabLotInspectionStaffContext(
            staff,
            responsibleManager,
            ownerId,
            lot,
            assignment,
            membership,
            lotAreaIds);
    }

    /// <summary>
    /// Requires exactly one valid current Staff membership.
    ///
    /// Staff ownership, Manager identity, and farming area
    /// must match the authorized inspection context.
    ///
    /// Conflicting Manager or supervisory assignments
    /// invalidate Staff eligibility.
    /// </summary>
    internal async Task<FarmStaffAssignment>
        RequireValidStaffMembershipAsync(
            AppUser staff,
            Guid responsibleManagerId,
            Guid farmAdministratorId,
            IReadOnlyList<Guid> lotAreaIds,
            CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (staff.Id == Guid.Empty ||
            staff.Role != UserRole.FarmStaff ||
            !staff.IsActive ||
            staff.OwningFarmAdministratorId !=
                farmAdministratorId)
        {
            throw AppException.Forbidden(
                "The Farm Staff does not satisfy the required ownership and account conditions.");
        }

        if (responsibleManagerId == Guid.Empty ||
            farmAdministratorId == Guid.Empty ||
            responsibleManagerId == staff.Id)
        {
            throw AppException.Forbidden(
                "The inspection participant identities are invalid.");
        }

        var memberships =
            (await _uow.FarmStaffAssignments.FindAsync(
                item => item.StaffUserId == staff.Id,
                ct))
            .ToList();

        if (memberships.Count != 1)
        {
            throw AppException.Forbidden(
                "The Farm Staff must have exactly one current farming area assignment.");
        }

        var membership = memberships[0];

        if (membership.StaffUserId != staff.Id ||
            membership.ManagerUserId !=
                responsibleManagerId ||
            membership.FarmingAreaId == Guid.Empty)
        {
            throw AppException.Forbidden(
                "The Farm Staff does not belong to the responsible Manager.");
        }

        if (!lotAreaIds.Contains(
                membership.FarmingAreaId))
        {
            throw AppException.Forbidden(
                "The Farm Staff must belong to a farming area associated with the crab lot.");
        }

        var hasManagerAssignments =
            await _uow.FarmManagerAssignments.AnyAsync(
                item => item.ManagerUserId == staff.Id,
                ct);

        if (hasManagerAssignments)
        {
            throw AppException.Forbidden(
                "The Farm Staff account contains conflicting Manager assignments.");
        }

        var hasSubordinateStaff =
            await _uow.FarmStaffAssignments.AnyAsync(
                item => item.ManagerUserId == staff.Id,
                ct);

        if (hasSubordinateStaff)
        {
            throw AppException.Forbidden(
                "The Farm Staff account contains conflicting supervisory assignments.");
        }

        return membership;
    }

    /// <summary>
    /// Requires a persisted responsible Manager to remain
    /// active and authorized over the complete lot scope.
    ///
    /// This method is used during Staff task authorization,
    /// where the authenticated actor is not the Manager.
    ///
    /// Manager ownership and operational assignments are
    /// validated without impersonating the Manager.
    /// </summary>
    internal async Task<AppUser>
        RequirePersistedWholeLotManagerAsync(
            Guid managerUserId,
            Guid farmAdministratorId,
            IReadOnlyList<Guid> lotAreaIds,
            CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (managerUserId == Guid.Empty ||
            farmAdministratorId == Guid.Empty ||
            lotAreaIds.Count == 0 ||
            lotAreaIds.Any(id => id == Guid.Empty))
        {
            throw AppException.Forbidden(
                "The responsible Manager authorization context is invalid.");
        }

        var manager =
            await _ownershipGuard.RequireOwnedEmployeeAsync(
                farmAdministratorId,
                managerUserId,
                UserRole.FarmManager,
                ct);

        if (manager.Id != managerUserId ||
            !manager.IsActive)
        {
            throw AppException.Forbidden(
                "The responsible Manager is invalid or inactive.");
        }

        var managerAssignments =
            (await _uow.FarmManagerAssignments.FindAsync(
                item => item.ManagerUserId == manager.Id,
                ct))
            .ToList();

        if (managerAssignments.Count == 0 ||
            managerAssignments.Any(item =>
                item.ManagerUserId != manager.Id ||
                item.FarmingAreaId == Guid.Empty))
        {
            throw AppException.Forbidden(
                "The responsible Manager has invalid farming area assignments.");
        }

        var managerAreaIds = managerAssignments
            .Select(item => item.FarmingAreaId)
            .ToHashSet();

        if (lotAreaIds.Any(
                areaId => !managerAreaIds.Contains(areaId)))
        {
            throw AppException.Forbidden(
                "The responsible Manager must remain authorized over every farming area associated with the crab lot.");
        }

        var hasStaffAssignment =
            await _uow.FarmStaffAssignments.AnyAsync(
                item => item.StaffUserId == manager.Id,
                ct);

        if (hasStaffAssignment)
        {
            throw AppException.Forbidden(
                "The responsible Manager contains conflicting Staff assignments.");
        }

        // Validate every Manager area, not only the lot areas.
        // This preserves the global Manager ownership contract.
        await _ownershipGuard.RequireOwnedAreasAsync(
            farmAdministratorId,
            managerAreaIds,
            ct);

        return manager;
    }

    /// <summary>
    /// Loads the single persisted inspection assignment
    /// associated with the requested crab lot.
    ///
    /// Missing or conflicting assignments must not be
    /// silently resolved to an arbitrary inspection task.
    /// </summary>
    private async Task<CrabLotInspectionAssignment>
        RequireExistingInspectionAssignmentAsync(
            Guid crabLotId,
            CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot identifier is required.");
        }

        var assignments =
            (await _uow.CrabLotInspectionAssignments.FindAsync(
                item => item.CrabLotId == crabLotId,
                ct))
            .ToList();

        if (assignments.Count == 0)
        {
            throw AppException.NotFound(
                "CrabLotInspectionAssignment");
        }

        if (assignments.Count != 1)
        {
            throw AppException.Conflict(
                "The crab lot contains conflicting inspection assignments.");
        }

        var assignment = assignments[0];

        if (assignment.Id == Guid.Empty ||
            assignment.CrabLotId != crabLotId)
        {
            throw AppException.Conflict(
                "The persisted inspection assignment is invalid.");
        }

        return assignment;
    }

    /// <summary>
    /// Loads the complete persisted farming area scope
    /// of a crab lot.
    ///
    /// Client-supplied farming area identifiers must never
    /// be used as authorization evidence.
    /// </summary>
    internal async Task<IReadOnlyList<Guid>>
        RequirePersistedLotAreaIdsAsync(
            Guid crabLotId,
            CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot identifier is required.");
        }

        var areaLinks =
            (await _uow.CrabLotAreas.FindAsync(
                link => link.CrabLotId == crabLotId,
                ct))
            .ToList();

        if (areaLinks.Count == 0)
        {
            throw AppException.Forbidden(
                "The crab lot does not have valid farming area assignments.");
        }

        if (areaLinks.Any(link =>
                link.CrabLotId != crabLotId ||
                link.FarmingAreaId == Guid.Empty))
        {
            throw AppException.Forbidden(
                "The crab lot contains invalid farming area assignments.");
        }

        var areaIds = areaLinks
            .Select(link => link.FarmingAreaId)
            .Distinct()
            .OrderBy(areaId => areaId)
            .ToArray();

        if (areaIds.Length == 0)
        {
            throw AppException.Forbidden(
                "The crab lot does not have valid farming area assignments.");
        }

        return Array.AsReadOnly(areaIds);
    }

    /// <summary>
    /// Validates the structural integrity of a persisted
    /// inspection assignment against its complete lot scope.
    ///
    /// Both direct Manager and delegated Staff inspection
    /// modes are supported.
    ///
    /// This method does not validate the historical
    /// inspector's current account membership.
    /// </summary>
    private static void ValidatePersistedInspectionAssignment(
        CrabLotInspectionAssignment assignment,
        Guid crabLotId,
        IReadOnlyList<Guid> lotAreaIds)
    {
        ArgumentNullException.ThrowIfNull(assignment);

        if (assignment.Id == Guid.Empty ||
            assignment.CrabLotId != crabLotId ||
            assignment.AssignedByUserId == Guid.Empty ||
            assignment.InspectorUserId == Guid.Empty ||
            assignment.AssignedAt == default ||
            assignment.AssignedAt.Kind != DateTimeKind.Utc ||
            assignment.ConcurrencyVersion < 0L)
        {
            throw AppException.Conflict(
                "The inspection assignment contains invalid persisted information.");
        }

        if (assignment.Status is not (
            CrabLotInspectionAssignmentStatus.Assigned or
            CrabLotInspectionAssignmentStatus.Completed))
        {
            throw AppException.Conflict(
                "The inspection assignment has an unsupported lifecycle status.");
        }

        switch (assignment.InspectionMode)
        {
            case CrabLotInspectionMode.SelfInspection:

                if (assignment.FarmingAreaId.HasValue ||
                    assignment.AssignedByUserId !=
                        assignment.InspectorUserId ||
                    assignment.Status !=
                        CrabLotInspectionAssignmentStatus.Completed)
                {
                    throw AppException.Conflict(
                        "The direct inspection assignment contains invalid persisted information.");
                }

                break;

            case CrabLotInspectionMode.StaffInspection:

                if (assignment.AssignedByUserId ==
                        assignment.InspectorUserId ||
                    assignment.FarmingAreaId is not Guid areaId ||
                    areaId == Guid.Empty ||
                    !lotAreaIds.Contains(areaId))
                {
                    throw AppException.Conflict(
                        "The Staff inspection assignment contains invalid persisted information.");
                }

                break;

            default:

                throw AppException.Conflict(
                    "The inspection assignment has an unsupported inspection mode.");
        }
    }

    /// <summary>
    /// Requires an authenticated and active inspection actor.
    ///
    /// Only Farm Managers and Farm Staff participate
    /// in the delegated inspection workflow.
    /// </summary>
    public async Task<AppUser> RequireInspectionActorAsync(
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

        if (actor.Role is not (
            UserRole.FarmManager or
            UserRole.FarmStaff))
        {
            throw AppException.Forbidden(
                "Only Farm Managers and Farm Staff may access inspection tasks.");
        }

        if (actor.OwningFarmAdministratorId
                is not Guid ownerId ||
            ownerId == Guid.Empty)
        {
            throw AppException.Forbidden(
                "The current account does not have valid Farm Administrator ownership.");
        }

        await _ownershipGuard.RequireFarmAdministratorAsync(
            ownerId,
            ct);

        return actor;
    }

    /// <summary>
    /// Authorizes a Manager to read inspection details.
    ///
    /// Before an assignment exists, the Manager must have
    /// full authorization over the lot.
    ///
    /// Once an assignment exists, only its responsible
    /// Manager may access its inspection details.
    /// </summary>
    public async Task<AuthorizedCrabLotInspectionManagerReadContext>
        RequireManagerInspectionReadAsync(
            Guid crabLotId,
            CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var lotContext =
            await RequireWholeLotManagerAsync(
                crabLotId,
                ct);

        var assignments =
            (await _uow.CrabLotInspectionAssignments.FindAsync(
                item => item.CrabLotId == crabLotId,
                ct))
            .ToList();

        if (assignments.Count == 0)
        {
            return new
                AuthorizedCrabLotInspectionManagerReadContext(
                    lotContext,
                    null);
        }

        if (assignments.Count != 1)
        {
            throw AppException.Conflict(
                "The crab lot contains conflicting inspection assignments.");
        }

        var assignment =
            assignments[0];

        if (assignment.AssignedByUserId !=
            lotContext.Manager.Id)
        {
            throw AppException.Forbidden(
                "Only the responsible Manager may access this inspection.");
        }

        ValidatePersistedInspectionAssignment(
            assignment,
            crabLotId,
            lotContext.FarmingAreaIds);

        return new
            AuthorizedCrabLotInspectionManagerReadContext(
                lotContext,
                assignment);
    }
}

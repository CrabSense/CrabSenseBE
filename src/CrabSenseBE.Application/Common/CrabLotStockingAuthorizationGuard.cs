
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Represents an authorized responsible Manager
/// for a pre-start stocking operation.
///
/// The context combines current whole-lot authorization
/// with canonical accepted inspection eligibility.
/// </summary>
internal sealed record AuthorizedCrabLotStockingManagerContext(
    AuthorizedCrabLotInspectionContext LotContext,
    EligibleCrabLotStockingContext Eligibility)
{
    public AppUser Manager =>
        LotContext.Manager;

    public Guid FarmAdministratorId =>
        LotContext.FarmAdministratorId;

    public CrabLot Lot =>
        LotContext.Lot;

    public IReadOnlyList<Guid> FarmingAreaIds =>
        LotContext.FarmingAreaIds;

    public Guid ResponsibleManagerId =>
        Eligibility.ResponsibleManagerId;

    public Guid InspectionReportId =>
        Eligibility.InspectionReportId;

    public int TargetQuantity =>
        Eligibility.TargetQuantity;
}

/// <summary>
/// Represents an eligible Staff member selected for
/// an independent stocking assignment.
///
/// The execution area is derived from persisted Staff
/// membership, not from client authorization claims.
/// </summary>
internal sealed record EligibleCrabLotStockingStaffContext(
    AppUser Staff,
    FarmStaffAssignment? Membership,
    Guid FarmingAreaId);

/// <summary>
/// Represents an authenticated Staff member authorized
/// for a specific stocking operation.
///
/// This context grants stocking-task authorization only.
/// It does not expand operational access to other farming
/// areas associated with the crab lot.
///
/// The issuing authorization method determines whether
/// pre-start or active stocking requirements are enforced.
/// </summary>
internal sealed record AuthorizedCrabLotStockingStaffContext(
    AppUser Staff,
    AppUser ResponsibleManager,
    Guid FarmAdministratorId,
    EligibleCrabLotStockingContext Eligibility,
    CrabLotStockingAssignment Assignment,
    FarmStaffAssignment? Membership,
    IReadOnlyList<Guid> FarmingAreaIds)
{
    public CrabLot Lot =>
        Eligibility.Lot;

    public Guid CrabLotId =>
        Eligibility.CrabLotId;

    public Guid FarmingAreaId =>
        Assignment.FarmingAreaId;

    public Guid InspectionReportId =>
        Eligibility.InspectionReportId;

    public int TargetQuantity =>
        Assignment.TargetQuantity;
}

/// <summary>
/// Enforces dedicated actor and ownership authorization
/// for crab lot stocking operations.
///
/// Stocking responsibility is independent from historical
/// inspection Staff responsibility.
///
/// This guard performs read-only validation. It does not
/// modify assignments, reserve boxes, advance concurrency
/// versions, or persist changes.
///
/// Mutation-related authorization must execute inside
/// the caller's serializable transaction and authorization
/// coordination boundary.
/// </summary>
internal sealed class CrabLotStockingAuthorizationGuard
{
    private readonly IUnitOfWork _uow;
    private readonly FarmAreaScope _areaScope;

    private readonly CrabLotInspectionAuthorizationGuard
        _inspectionAuthorization;

    private readonly CrabLotStockingEligibilityGuard
        _eligibilityGuard;


    public CrabLotStockingAuthorizationGuard(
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

        _eligibilityGuard =
            new CrabLotStockingEligibilityGuard(uow);
    }


    /// <summary>
    /// Requires the authenticated Manager to retain
    /// authorization over every farming area of the lot
    /// and to be its responsible inspection Manager.
    ///
    /// The lot must satisfy canonical pre-start stocking
    /// eligibility requirements.
    ///
    /// Historical inspector employment and membership
    /// are intentionally not revalidated.
    /// </summary>
    public async Task<AuthorizedCrabLotStockingManagerContext>
        RequireResponsibleManagerAsync(
            Guid crabLotId,
            CancellationToken ct = default,
            bool allowActive = false)
    {
        ct.ThrowIfCancellationRequested();

        if (crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot identifier is required.");
        }

        // Establish current whole-lot authorization
        // before resolving stocking eligibility.
        var lotContext =
            await _inspectionAuthorization
                .RequireWholeLotManagerAsync(
                    crabLotId,
                    ct);

        var eligibility = allowActive && lotContext.Lot.StockedAt.HasValue
            ? await _eligibilityGuard.RequireActiveEligibilityAsync(lotContext.Lot, ct)
            : await _eligibilityGuard.RequirePreStartEligibilityAsync(lotContext.Lot, ct);

        if (eligibility.CrabLotId != crabLotId ||
            lotContext.Lot.Id != crabLotId)
        {
            throw AppException.Conflict(
                "The stocking eligibility context " +
                "does not match the requested crab lot.");
        }

        // Stocking responsibility cannot be transferred
        // to another Manager with overlapping area access.
        if (lotContext.Manager.Id !=
            eligibility.ResponsibleManagerId)
        {
            throw AppException.Forbidden(
                "Only the responsible inspection Manager " +
                "may assign or reassign stocking responsibility.");
        }

        ct.ThrowIfCancellationRequested();

        return new AuthorizedCrabLotStockingManagerContext(
            lotContext,
            eligibility);
    }


    /// <summary>
    /// Requires an eligible Staff member for a new or
    /// reassigned stocking responsibility.
    ///
    /// Staff must belong to the responsible Manager,
    /// have exactly one valid current membership, and
    /// belong to an area associated with the crab lot.
    ///
    /// Historical inspection Staff responsibility does
    /// not restrict stocking Staff selection.
    ///
    /// The execution area must match persisted membership.
    /// </summary>
    public async Task<EligibleCrabLotStockingStaffContext>
        RequireEligibleStaffAsync(
            AuthorizedCrabLotStockingManagerContext managerContext,
            Guid staffUserId,
            Guid farmingAreaId,
            CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(managerContext);

        ct.ThrowIfCancellationRequested();

        if (staffUserId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "A valid Stocking Staff identifier is required.");
        }

        if (farmingAreaId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "A valid stocking execution area is required.");
        }

        if (managerContext.Manager.Id !=
            managerContext.ResponsibleManagerId)
        {
            throw AppException.Forbidden(
                "Only the responsible inspection Manager " +
                "may select Stocking Staff.");
        }

        if (!managerContext.FarmingAreaIds.Contains(
                farmingAreaId))
        {
            throw AppException.Forbidden(
                "The selected stocking execution area " +
                "does not belong to the crab lot.");
        }

        if (staffUserId == managerContext.Manager.Id)
            return new(managerContext.Manager, null, farmingAreaId);

        // Reuse the existing ownership and membership
        // validation without requiring the selected Staff
        // to be the historical inspection Staff.
        var eligibleStaff =
            await _inspectionAuthorization
                .RequireEligibleStaffAsync(
                    managerContext.LotContext,
                    staffUserId,
                    ct);

        if (eligibleStaff.Staff.Id != staffUserId ||
            eligibleStaff.Membership.StaffUserId !=
                staffUserId ||
            eligibleStaff.Membership.ManagerUserId !=
                managerContext.ResponsibleManagerId)
        {
            throw AppException.Forbidden(
                "The selected Staff does not satisfy " +
                "stocking authorization requirements.");
        }

        if (eligibleStaff.FarmingAreaId !=
                farmingAreaId ||
            eligibleStaff.Membership.FarmingAreaId !=
                farmingAreaId)
        {
            throw AppException.Forbidden(
                "The selected execution area must match " +
                "the Staff member's current farming area.");
        }

        ct.ThrowIfCancellationRequested();

        return new EligibleCrabLotStockingStaffContext(
            eligibleStaff.Staff,
            eligibleStaff.Membership,
            eligibleStaff.FarmingAreaId);
    }



    /// <summary>
    /// Finds the canonical stocking assignment for
    /// the authorized responsible Manager.
    ///
    /// A missing assignment is permitted for assignment
    /// creation operations.
    /// </summary>
    public async Task<CrabLotStockingAssignment?>
        FindExistingAssignmentAsync(
            AuthorizedCrabLotStockingManagerContext context,
            CancellationToken ct = default,
            Guid? areaId = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        ct.ThrowIfCancellationRequested();

        var assignment =
            await LoadSingleAssignmentAsync(
                context.Lot.Id,
                ct, context.Eligibility.AreaTargets is null ? null : areaId);

        if (assignment is null)
        {
            return null;
        }

        ValidateCanonicalAssignment(
            assignment,
            context.Eligibility,
            context.FarmingAreaIds);

        return assignment;
    }



    /// <summary>
    /// Loads the single persisted stocking assignment
    /// associated with the specified crab lot.
    ///
    /// This method does not establish actor authorization.
    /// Callers must perform the appropriate authorization
    /// and canonical inspection validation.
    /// </summary>
    internal async Task<CrabLotStockingAssignment?>
    LoadSingleAssignmentAsync(
        Guid crabLotId,
        CancellationToken ct,
        Guid? areaId = null)
    {
        ct.ThrowIfCancellationRequested();

        if (crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot identifier is required.");
        }

        var assignments =
            (await _uow.CrabLotStockingAssignments.FindAsync(
                item => item.CrabLotId == crabLotId && (!areaId.HasValue || item.FarmingAreaId == areaId.Value),
                ct))
            .ToList();

        if (assignments.Count == 0)
        {
            return null;
        }

        if (assignments.Count != 1)
        {
            throw AppException.Conflict(
                "The crab lot contains conflicting " +
                "stocking assignments.");
        }

        var assignment = assignments[0];

        if (assignment.Id == Guid.Empty ||
            assignment.CrabLotId != crabLotId)
        {
            throw AppException.Conflict(
                "The persisted stocking assignment is invalid.");
        }

        return assignment;
    }


    /// <summary>
    /// Requires an existing canonical stocking assignment
    /// for the authorized responsible Manager.
    /// </summary>
    public async Task<CrabLotStockingAssignment>
        RequireExistingAssignmentAsync(
            AuthorizedCrabLotStockingManagerContext context,
            CancellationToken ct = default)
    {
        var assignment =
            await FindExistingAssignmentAsync(
                context,
                ct);

        return assignment
            ?? throw AppException.NotFound(
                "CrabLotStockingAssignment");
    }

    /// <summary>
    /// Validates immutable stocking assignment references
    /// against the canonical accepted inspection.
    ///
    /// The existing Staff member's current employment
    /// and membership are intentionally not checked here.
    ///
    /// This allows the responsible Manager to replace
    /// an ineligible Staff member before stocking starts.
    ///
    /// Lifecycle and expected-version validation remain
    /// the responsibility of the mutation service.
    /// </summary>
    internal static void ValidateCanonicalAssignment(
        CrabLotStockingAssignment assignment,
        EligibleCrabLotStockingContext eligibility,
        IReadOnlyList<Guid> lotAreaIds)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        ArgumentNullException.ThrowIfNull(eligibility);
        ArgumentNullException.ThrowIfNull(lotAreaIds);

        if (assignment.Id == Guid.Empty ||
            assignment.CrabLotId == Guid.Empty ||
            assignment.InspectionReportId == Guid.Empty ||
            assignment.AssignedByUserId == Guid.Empty ||
            assignment.AssignedStaffUserId == Guid.Empty ||
            assignment.FarmingAreaId == Guid.Empty ||
            assignment.TargetQuantity <= 0 ||
            assignment.ConcurrencyVersion < 0L)
        {
            throw AppException.Conflict(
                "The stocking assignment contains " +
                "invalid persisted information.");
        }

        if (assignment.CrabLotId !=
            eligibility.CrabLotId)
        {
            throw AppException.Conflict(
                "The stocking assignment does not " +
                "belong to the requested crab lot.");
        }

        if (assignment.InspectionReportId !=
            eligibility.InspectionReportId)
        {
            throw AppException.Conflict(
                "The stocking assignment does not " +
                "reference the canonical accepted " +
                "inspection report.");
        }

        if (assignment.AssignedByUserId !=
            eligibility.ResponsibleManagerId)
        {
            throw AppException.Conflict(
                "The stocking assignment does not " +
                "match the responsible inspection Manager.");
        }

        if (assignment.TargetQuantity !=
            eligibility.TargetForArea(assignment.FarmingAreaId))
        {
            throw AppException.Conflict(
                "The stocking assignment target does not " +
                "match the accepted inspection quantity.");
        }

        if (lotAreaIds.Count == 0 ||
            !lotAreaIds.Contains(
                assignment.FarmingAreaId))
        {
            throw AppException.Conflict(
                "The stocking execution area does not " +
                "belong to the crab lot.");
        }
    }


    /// <summary>
    /// Requires the authenticated Staff member to remain
    /// authorized for the persisted stocking assignment.
    ///
    /// The current Staff membership must match the
    /// assigned Staff, execution area, responsible Manager,
    /// and Farm Administrator ownership.
    ///
    /// The responsible Manager must retain active ownership
    /// and authorization over the complete crab lot scope.
    ///
    /// Historical inspection Staff responsibility is not
    /// used to authorize stocking execution.
    ///
    /// This method is intended for pre-start stocking
    /// authorization. It does not start stocking or
    /// persist changes.
    /// </summary>
    public Task<AuthorizedCrabLotStockingStaffContext>
    RequireAssignedStaffAsync(
        Guid crabLotId,
        CancellationToken ct = default)
{
    return RequireAssignedStaffCoreAsync(
        crabLotId,
        requireActiveStocking: false,
        ct: ct);
}

/// <summary>
/// Requires the currently assigned and authorized Staff
/// member for an active stocking registration operation.
///
/// The caller must execute this validation inside the
/// existing serializable transaction and authorization
/// coordination boundary.
///
/// This method does not register crabs, reserve boxes,
/// advance concurrency versions, or persist changes.
/// </summary>
    public Task<AuthorizedCrabLotStockingStaffContext>
        RequireActiveAssignedStaffAsync(
            Guid crabLotId,
            CancellationToken ct = default)
    {
        return RequireAssignedStaffCoreAsync(
            crabLotId,
            requireActiveStocking: true,
            ct: ct);
    }

    /// <summary>
    /// Shares persisted Staff and ownership validation
    /// between pre-start and active stocking operations.
    ///
    /// Lifecycle requirements remain explicitly separated.
    /// </summary>
    private async Task<AuthorizedCrabLotStockingStaffContext>
        RequireAssignedStaffCoreAsync(
            Guid crabLotId,
            bool requireActiveStocking,
            CancellationToken ct)
    {

        ct.ThrowIfCancellationRequested();

        if (crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot identifier is required.");
        }

        // Resolve the authenticated persisted account.
        // Never permit unscoped execution.
        var staff =
            await _areaScope.CurrentUserAsync(ct);

        if (staff is null ||
            staff.Id == Guid.Empty ||
            !staff.IsActive)
        {
            throw AppException.Unauthorized(
                "An active authenticated account is required.");
        }

        if (staff.Role == UserRole.FarmManager)
        {
            var manager = await RequireResponsibleManagerAsync(crabLotId, ct, allowActive: true);
            var areaId = _areaScope.StockingAreaId
                ?? throw AppException.Forbidden("Chọn khu đã tự phân công để thực hiện thả cua.");
            if (!manager.FarmingAreaIds.Contains(areaId))
                throw AppException.Forbidden("Khu không thuộc lô cua.");

            var ownTask = await LoadSingleAssignmentAsync(crabLotId, ct, areaId);
            if (ownTask is null || ownTask.AssignedByUserId != staff.Id || !ownTask.HasActiveStaff(staff.Id))
                throw AppException.Forbidden("Quản lý chưa tự phân công tại khu này.");

            ValidateCanonicalAssignment(ownTask, manager.Eligibility, manager.FarmingAreaIds);
            if (requireActiveStocking)
                EnsureActiveAssignmentState(manager.Lot, ownTask, manager.Eligibility);
            else if (ownTask.Status != CrabLotStockingAssignmentStatus.Assigned || ownTask.StartedAt.HasValue)
                throw AppException.Conflict("Khu đã bắt đầu thả cua.");

            return new(staff, staff, manager.FarmAdministratorId, manager.Eligibility,
                ownTask, null, manager.FarmingAreaIds);
        }

        if (staff.Role != UserRole.FarmStaff)
{
    throw AppException.Forbidden(
        requireActiveStocking
            ? "Only the assigned Farm Staff may register crabs."
            : "Only the assigned Farm Staff may start stocking.");
}

        if (staff.OwningFarmAdministratorId
                is not Guid ownerId ||
            ownerId == Guid.Empty)
        {
            throw AppException.Forbidden(
                "The Farm Staff does not have valid " +
                "Farm Administrator ownership.");
        }

        // Preserve existing global Staff area authorization.
        // A stocking assignment cannot expand Staff scope.
        var allowedAreaIds =
            await _areaScope.AreaIdsAsync(ct);

        if (allowedAreaIds is null ||
            allowedAreaIds.Count != 1)
        {
            throw AppException.Forbidden(
                "The Farm Staff does not have a valid " +
                "current farming area assignment.");
        }

        // Stocking responsibility is independent from
        // the persisted inspection assignment.
        var assignment =
            await LoadSingleAssignmentAsync(
                crabLotId, ct, allowedAreaIds.Single());

        if (assignment is null ||
            !assignment.HasActiveStaff(staff.Id))
        {
            throw AppException.Forbidden(
                "The current Farm Staff is not assigned " +
                "to this stocking operation.");
        }

        if (assignment.FarmingAreaId == Guid.Empty ||
            !allowedAreaIds.Contains(
                assignment.FarmingAreaId))
        {
            throw AppException.Forbidden(
                "The stocking assignment no longer matches " +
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

        // Validate current Staff membership independently
        // from the historical inspection Staff.
        var membership =
            await _inspectionAuthorization
                .RequireValidStaffMembershipAsync(
                    staff,
                    assignment.AssignedByUserId,
                    ownerId,
                    lotAreaIds,
                    ct);

        if (membership.StaffUserId != staff.Id ||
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
        // impersonating that Manager as the current actor.
        var responsibleManager =
            await _inspectionAuthorization
                .RequirePersistedWholeLotManagerAsync(
                    assignment.AssignedByUserId,
                    ownerId,
                    lotAreaIds,
                    ct);

        // Resolve canonical accepted inspection only
        // after current task authorization is established.
        var eligibility =
    requireActiveStocking
        ? await _eligibilityGuard
            .RequireActiveEligibilityAsync(
                lot,
                ct)
        : await _eligibilityGuard
            .RequirePreStartEligibilityAsync(
                lot,
                ct);

        ValidateCanonicalAssignment(
            assignment,
            eligibility,
            lotAreaIds);

        if (responsibleManager.Id !=
                eligibility.ResponsibleManagerId ||
            responsibleManager.Id !=
                assignment.AssignedByUserId)
        {
            throw AppException.Conflict(
                "The stocking assignment does not match " +
                "the responsible inspection Manager.");
        }

        // A pre-start authorization context must not be
        // returned for an assignment that already started.
        if (requireActiveStocking)
        {
            EnsureActiveAssignmentState(
                lot,
                assignment,
                eligibility);
        }
        else
        {
            // Preserve the existing STEP 06 authorization boundary.
            if (assignment.Status !=
                    CrabLotStockingAssignmentStatus.Assigned ||
                assignment.StartedAt.HasValue)
            {
                throw AppException.Conflict(
                    "This operation requires a stocking " +
                    "assignment that has not started.");
            }
        }


        ct.ThrowIfCancellationRequested();

        return new AuthorizedCrabLotStockingStaffContext(
            staff,
            responsibleManager,
            ownerId,
            eligibility,
            assignment,
            membership,
            lotAreaIds);
    }

    /// <summary>
/// Validates the persisted lifecycle information required
/// for active crab registration.
///
/// This validation does not advance concurrency versions
/// or modify the assignment or crab lot.
/// </summary>
private static void EnsureActiveAssignmentState(
    CrabLot lot,
    CrabLotStockingAssignment assignment,
    EligibleCrabLotStockingContext eligibility)
{
    ArgumentNullException.ThrowIfNull(lot);
    ArgumentNullException.ThrowIfNull(assignment);
    ArgumentNullException.ThrowIfNull(eligibility);

    if (assignment.Status !=
        CrabLotStockingAssignmentStatus.InProgress)
    {
        throw AppException.Conflict(
            "Registration requires an InProgress " +
            "stocking assignment.");
    }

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

    if (assignment.StartedAt is not DateTime startedAt ||
        lot.StockedAt is not DateTime stockedAt ||
        startedAt == default ||
        stockedAt == default ||
        startedAt.Kind != DateTimeKind.Utc ||
        stockedAt.Kind != DateTimeKind.Utc ||
        startedAt < stockedAt ||
        startedAt < assignment.AssignedAt)
    {
        throw AppException.Conflict(
            "The stocking assignment and crab lot contain " +
            "inconsistent start timestamps.");
    }

    if (eligibility.AcceptedInspection.Report.ReviewedAt
            is not DateTime reviewedAt ||
        assignment.AssignedAt < reviewedAt)
    {
        throw AppException.Conflict(
            "The stocking assignment precedes the " +
            "canonical inspection acceptance.");
    }

    if (assignment.UpdatedAt is not DateTime updatedAt ||
        updatedAt == default ||
        updatedAt.Kind != DateTimeKind.Utc ||
        updatedAt < startedAt)
    {
        throw AppException.Conflict(
            "The active stocking assignment contains " +
            "invalid modification metadata.");
    }
}


}

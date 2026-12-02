using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Validates Farm Administrator ownership of farming areas
/// and employee accounts.
///
/// This guard performs read-only validation. It does not create,
/// update, remove, or transfer ownership or assignments.
/// </summary>
internal sealed class FarmOwnershipGuard
{
    private readonly IUnitOfWork _uow;

    public FarmOwnershipGuard(IUnitOfWork uow)
    {
        _uow = uow
            ?? throw new ArgumentNullException(nameof(uow));
    }

    /// <summary>
    /// Requires an existing and active Farm Administrator.
    /// </summary>
    public async Task<AppUser> RequireFarmAdministratorAsync(
        Guid administratorId,
        CancellationToken ct = default)
    {
        if (administratorId == Guid.Empty)
        {
            throw AppException.Forbidden(
                "A valid Farm Administrator is required.");
        }

        var administrator = await _uow.Users.GetByIdAsync(
            administratorId,
            ct);

        if (administrator is null
            || administrator.Role != UserRole.FarmAdministrator
            || !administrator.IsActive)
        {
            throw AppException.Forbidden(
                "An active Farm Administrator is required.");
        }

        return administrator;
    }

    /// <summary>
    /// Requires every requested farming area to belong exclusively
    /// to the specified Farm Administrator.
    /// </summary>
    public async Task RequireOwnedAreasAsync(
        Guid administratorId,
        IEnumerable<Guid> areaIds,
        CancellationToken ct = default)
    {
        await RequireFarmAdministratorAsync(
            administratorId,
            ct);

        if (areaIds is null)
        {
            throw AppException.BadRequest(
                "Farming areas are required.");
        }

        var requestedAreaIds = areaIds
            .Distinct()
            .ToArray();

        if (requestedAreaIds.Length == 0
            || requestedAreaIds.Any(id => id == Guid.Empty))
        {
            throw AppException.BadRequest(
                "At least one valid farming area is required.");
        }

        var source = _uow.FarmingAreas.Query();

        if (source is null)
        {
            throw AppException.Forbidden(
                "Farming area ownership cannot be verified.");
        }

        var query = source
            .Where(area =>
                requestedAreaIds.Contains(area.Id)
                && area.Administrators.Count == 1
                && area.Administrators.Any(admin =>
                    admin.Id == administratorId
                    && admin.Role == UserRole.FarmAdministrator
                    && admin.IsActive))
            .Select(area => area.Id);

        var ownedAreaIds =
            query.Provider is IAsyncQueryProvider
                ? await query.ToListAsync(ct)
                : query.ToList();

        var ownedAreaIdSet = ownedAreaIds.ToHashSet();

        if (requestedAreaIds.Any(id =>
                !ownedAreaIdSet.Contains(id)))
        {
            throw AppException.Forbidden(
                "One or more farming areas are outside "
                + "the Farm Administrator's ownership.");
        }
    }

    /// <summary>
    /// Requires an employee account with explicit ownership
    /// matching the specified Farm Administrator.
    ///
    /// Legacy accounts without explicit ownership are not
    /// automatically adopted or modified.
    /// </summary>
    public async Task<AppUser> RequireOwnedEmployeeAsync(
        Guid administratorId,
        Guid employeeId,
        UserRole expectedRole,
        CancellationToken ct = default)
    {
        if (expectedRole is not (
            UserRole.FarmManager or UserRole.FarmStaff))
        {
            throw AppException.BadRequest(
                "The expected employee role is invalid.");
        }

        await RequireFarmAdministratorAsync(
            administratorId,
            ct);

        if (employeeId == Guid.Empty)
        {
            throw AppException.NotFound("User");
        }

        var employee = await _uow.Users.GetByIdAsync(
            employeeId,
            ct);

        if (employee is null
            || employee.Role != expectedRole
            || employee.OwningFarmAdministratorId
                != administratorId)
        {
            throw AppException.NotFound("User");
        }

        return employee;
    }


/// <summary>
/// Requires an active Manager who belongs to the specified
/// Farm Administrator and manages the requested farming area.
///
/// Every existing area assignment of that Manager must also
/// belong to the same Farm Administrator.
/// </summary>
public Task<AppUser> RequireOwnedManagerForAreaAsync(
    Guid administratorId,
    Guid managerUserId,
    Guid farmingAreaId,
    CancellationToken ct = default)
{
    return RequireOwnedManagerForAreaCoreAsync(
        administratorId,
        managerUserId,
        farmingAreaId,
        requireActive: true,
        ct: ct);
}

/// <summary>
/// Validates the current responsible Manager of an existing
/// Staff assignment.
///
/// An inactive current Manager is allowed so that Staff can
/// be reassigned to another valid, active Manager.
///
/// Ownership, role, and area membership remain mandatory.
/// This method must not be used to authorize a new assignment.
/// </summary>
public Task<AppUser> RequireCurrentOwnedManagerForAreaAsync(
    Guid administratorId,
    Guid managerUserId,
    Guid farmingAreaId,
    CancellationToken ct = default)
{
    return RequireOwnedManagerForAreaCoreAsync(
        administratorId,
        managerUserId,
        farmingAreaId,
        requireActive: false,
        ct: ct);
}

    /// <summary>
    /// Performs shared Manager ownership and area validation.
    /// The active-account requirement depends on whether the
    /// Manager is the current or the destination Manager.
    /// </summary>
    private async Task<AppUser> RequireOwnedManagerForAreaCoreAsync(
        Guid administratorId,
        Guid managerUserId,
        Guid farmingAreaId,
        bool requireActive,
        CancellationToken ct)
    {
        var manager = await RequireOwnedEmployeeAsync(
            administratorId,
            managerUserId,
            UserRole.FarmManager,
            ct);

        if (requireActive && !manager.IsActive)
        {
            throw AppException.BadRequest(
                "The selected Farm Manager is inactive.");
        }

        if (farmingAreaId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "A valid farming area is required.");
        }

        var assignments =
            await _uow.FarmManagerAssignments.FindAsync(
                assignment =>
                    assignment.ManagerUserId == manager.Id,
                ct);

        var assignedAreaIds = assignments
            .Select(assignment => assignment.FarmingAreaId)
            .Distinct()
            .ToArray();

        if (!assignedAreaIds.Contains(farmingAreaId))
        {
            throw AppException.BadRequest(
                "The selected Farm Manager does not manage "
                + "the requested farming area.");
        }

        await RequireOwnedAreasAsync(
            administratorId,
            assignedAreaIds,
            ct);

        return manager;
    }

}

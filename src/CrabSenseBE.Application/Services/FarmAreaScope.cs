using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

/// <summary>
/// Quyền theo khu lấy từ database: User → FarmingArea → FarmingRow → Box.
/// Không dùng FarmingAreaId do client gửi làm bằng chứng quyền.
/// </summary>
public sealed class FarmAreaScope
{
    private const string UnscopedExecutionSwitch =
    "CrabSense.Authorization.AllowUnscopedTestExecution";

    private readonly IUnitOfWork _uow;
    private readonly ICurrentUserService? _currentUser;

    internal Guid? StockingAreaId => _currentUser?.StockingAreaId;

    public FarmAreaScope(IUnitOfWork uow, ICurrentUserService? currentUser = null)
    {
        _uow = uow;
        _currentUser = currentUser;
    }

    /// <summary>
    /// Allows legacy unscoped execution only when
    /// explicitly enabled by the unit test host.
    ///
    /// Missing authentication context is denied by default.
    /// </summary>
    private static void EnsureUnscopedExecutionAllowed()
    {
        var allowed = AppContext.TryGetSwitch(
            UnscopedExecutionSwitch,
            out var enabled)
            && enabled;

        if (!allowed)
        {
            throw AppException.Unauthorized(
                "An authenticated user context is required "
                + "for farming area operations.");
        }
    }

    /// <summary>
    /// null chỉ dành cho unit test khi chủ động không truyền ICurrentUserService.
    /// Tập rỗng = người dùng đã xác thực nhưng không được phân công khu nào.
    /// </summary>
    public async Task<HashSet<Guid>?> AreaIdsAsync(CancellationToken ct)
    {
        var user = await CurrentUserAsync(ct);
        if (user is null) return null;
        if (user.Role == UserRole.SystemAdministrator)
            return new HashSet<Guid>();
        return await AssignedAreaIdsAsync(user, ct);
    }

    /// <summary>Xem cấu hình kỹ thuật: System Administrator được xem; role trại chỉ xem khu được gán.</summary>
    public async Task EnsureReadAsync(Guid areaId, CancellationToken ct)
    {
        var user = await CurrentUserAsync(ct);
        if (user is null || user.Role == UserRole.SystemAdministrator)
            return;
        await EnsureAsync(areaId, manage: false, ct);
    }

    public async Task<HashSet<Guid>?> SelectionAsync(
        Guid? requestedAreaId,
        CancellationToken ct,
        IReadOnlyCollection<Guid>? requestedAreaIds = null)
    {
        ct.ThrowIfCancellationRequested();

        // The simulation overview requests just the areas on its current page.
        if (requestedAreaIds is { Count: > 0 })
        {
            if (requestedAreaId.HasValue || requestedAreaIds.Contains(Guid.Empty))
                throw AppException.BadRequest("Chỉ chọn một khu hoặc một danh sách mã khu hợp lệ.");
            await EnsureAllAssignedAsync(requestedAreaIds, ct);
            return requestedAreaIds.ToHashSet();
        }

        if (requestedAreaId is Guid areaId)
        {
            if (areaId == Guid.Empty)
            {
                throw AppException.BadRequest(
                    "A valid farming area identifier is required.");
            }

            await EnsureAsync(
                areaId,
                manage: false,
                ct);

            return new HashSet<Guid>
            {
                areaId
            };
        }

        return await AreaIdsAsync(ct);
    }

    public async Task EnsureAsync(Guid areaId, bool manage, CancellationToken ct)
    {
        var user = await CurrentUserAsync(ct);
        if (user is null) return;
        if (user.Role == UserRole.SystemAdministrator)
            throw AppException.Forbidden("System Administrator không có quyền dữ liệu nghiệp vụ trang trại.");

        var allowed = await AssignedAreaIdsAsync(user, ct);
        if (!allowed.Contains(areaId))
            throw AppException.Forbidden("Bạn không được phân công khu này.");
        if (manage && user.Role != UserRole.FarmAdministrator)
            throw AppException.Forbidden("Chỉ Farm Administrator được phân công khu này mới được sửa cấu trúc.");
    }

    /// <summary>
    /// Requires authorization for every farming area
    /// associated with a multi-area business operation.
    /// </summary>
    public async Task EnsureAllAssignedAsync(
        IEnumerable<Guid> areaIds,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (areaIds is null)
        {
            throw AppException.BadRequest(
                "Farming area identifiers are required.");
        }

        var requiredAreaIds = areaIds
            .Distinct()
            .ToArray();

        if (requiredAreaIds.Length == 0
            || requiredAreaIds.Any(id => id == Guid.Empty))
        {
            throw AppException.Forbidden(
                "The operation requires valid farming area assignments.");
        }

        var allowedAreaIds = await AreaIdsAsync(ct);

        // Preserve the existing explicitly unscoped test path.
        if (allowedAreaIds is null)
        {
            return;
        }

        if (requiredAreaIds.Any(
                id => !allowedAreaIds.Contains(id)))
        {
            throw AppException.Forbidden(
                "You must be assigned to every farming area "
                + "associated with this operation.");
        }
    }

    // A dashboard read needs the current role and its assignments together.
    // Read them in one statement, including administrators with no assignments.
    // Never reuse assignments across requests or rely on the area's URL parameter.
    public async Task<(UserRole? Role, HashSet<Guid>? Areas)> DashboardSelectionAsync(
        Guid? requested, CancellationToken ct, bool adminOnly = true)
    {
        ct.ThrowIfCancellationRequested();
        if (_currentUser != null)
        {
            if (!_currentUser.IsAuthenticated || _currentUser.UserId == Guid.Empty)
                throw AppException.Unauthorized("Authentication is required.");
            var users = _uow.Users.Query();
            if (users?.Provider is Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider)
            {
                var userId = _currentUser.UserId;
                var actor = await users.Where(u => u.Id == userId && u.IsActive)
                    .Select(u => new
                    {
                        u.Role,
                        Areas = u.ManagedAreas.Where(a => a.Id != Guid.Empty && a.Administrators.Count == 1
                            && (!requested.HasValue || a.Id == requested.Value)).Select(a => a.Id).ToList()
                    }).SingleOrDefaultAsync(ct) ?? throw AppException.Unauthorized("Invalid account.");
                if (actor.Role == UserRole.FarmAdministrator)
                {
                    if (requested == Guid.Empty) throw AppException.BadRequest("A valid farming area identifier is required.");
                    var assigned = actor.Areas.ToHashSet();
                    if (requested.HasValue && !assigned.Contains(requested.Value)) throw AppException.Forbidden();
                    return (actor.Role, assigned);
                }
                if (adminOnly) throw AppException.Forbidden();
            }
        }

        // Non-administrators have different area ownership rules.
        var user = await CurrentUserAsync(ct);
        if (adminOnly && user?.Role != UserRole.FarmAdministrator) throw AppException.Forbidden();
        return (user?.Role, await SelectionAsync(requested, ct));
    }

    public async Task<AppUser?> CurrentUserAsync(
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (_currentUser is null)
        {
            EnsureUnscopedExecutionAllowed();

            // Legacy unscoped execution is available
            // only through explicit test configuration.
            return null;
        }

        if (!_currentUser.IsAuthenticated
            || _currentUser.UserId == Guid.Empty)
        {
            throw AppException.Unauthorized(
                "Authentication is required.");
        }

        var user = await _uow.Users.GetByIdAsync(
            _currentUser.UserId,
            ct);

        if (user is null
            || user.Id != _currentUser.UserId
            || !user.IsActive)
        {
            throw AppException.Unauthorized(
                "The current account is invalid or inactive.");
        }

        return user;
    }

    public async Task<Guid> AreaIdOfBoxAsync(Box box, CancellationToken ct)
    {
        var row = await _uow.FarmingRows.GetByIdAsync(box.FarmingRowId, ct)
            ?? throw AppException.NotFound("FarmingRow");
        return row.FarmingAreaId;
    }

    public async Task EnsureBoxAsync(
        Guid boxId,
        bool manage,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (_currentUser is null)
        {
            EnsureUnscopedExecutionAllowed();
            return;
        }

        _ = await CurrentUserAsync(ct);

        var box = await _uow.Boxes.GetByIdAsync(
            boxId,
            ct)
            ?? throw AppException.NotFound("Box");

        var farmingAreaId =
            await AreaIdOfBoxAsync(box, ct);

        await EnsureAsync(
            farmingAreaId,
            manage,
            ct);
    }

    public async Task EnsureRowAsync(
        Guid rowId,
        bool manage,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (_currentUser is null)
        {
            EnsureUnscopedExecutionAllowed();
            return;
        }

        _ = await CurrentUserAsync(ct);

        var row = await _uow.FarmingRows.GetByIdAsync(
            rowId,
            ct)
            ?? throw AppException.NotFound("FarmingRow");

        await EnsureAsync(
            row.FarmingAreaId,
            manage,
            ct);
    }

    /// <summary>
    /// Resolves the operational area scope of an active
    /// Farm Manager with valid explicit ownership.
    ///
    /// All assigned farming areas must belong exclusively
    /// to the same active Farm Administrator.
    /// Invalid ownership or assignments grant no access.
    /// </summary>
    private async Task<HashSet<Guid>> ResolveManagerAreaIdsAsync(
        AppUser manager,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (manager.Id == Guid.Empty
            || manager.Role != UserRole.FarmManager
            || !manager.IsActive)
        {
            return new HashSet<Guid>();
        }

        if (manager.OwningFarmAdministratorId is not Guid ownerId
            || ownerId == Guid.Empty)
        {
            return new HashSet<Guid>();
        }

        var assignments =
            (await _uow.FarmManagerAssignments.FindAsync(
                assignment =>
                    assignment.ManagerUserId == manager.Id,
                ct))
            .ToList();

        if (assignments.Count == 0)
        {
            return new HashSet<Guid>();
        }

        // Reject invalid assignments instead of silently
        // discarding them and granting partial access.
        if (assignments.Any(assignment =>
                assignment.FarmingAreaId == Guid.Empty))
        {
            return new HashSet<Guid>();
        }

        var assignedAreaIds = assignments
            .Select(assignment => assignment.FarmingAreaId)
            .ToHashSet();

        // A Manager must not also have a Staff assignment.
        if (await _uow.FarmStaffAssignments.AnyAsync(
                assignment =>
                    assignment.StaffUserId == manager.Id,
                ct))
        {
            return new HashSet<Guid>();
        }

        var ownershipGuard = new FarmOwnershipGuard(_uow);

        try
        {
            // This also validates that the owning
            // Farm Administrator exists and is active.
            await ownershipGuard.RequireOwnedAreasAsync(
                ownerId,
                assignedAreaIds,
                ct);
        }
        catch (AppException ex)
            when (ex.StatusCode is 400 or 403 or 404)
        {
            // Invalid ownership must not grant access.
            return new HashSet<Guid>();
        }

        return assignedAreaIds;
    }

    /// <summary>
    /// Resolves the operational area scope of an active
    /// Farm Staff account.
    ///
    /// Staff must have exactly one valid assignment and
    /// an active responsible Manager belonging to the
    /// same Farm Administrator.
    /// </summary>
    private async Task<HashSet<Guid>> ResolveStaffAreaIdsAsync(
        AppUser staff,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (staff.Id == Guid.Empty
            || staff.Role != UserRole.FarmStaff
            || !staff.IsActive)
        {
            return new HashSet<Guid>();
        }

        if (staff.OwningFarmAdministratorId is not Guid ownerId
            || ownerId == Guid.Empty)
        {
            return new HashSet<Guid>();
        }

        var assignments =
            (await _uow.FarmStaffAssignments.FindAsync(
                assignment =>
                    assignment.StaffUserId == staff.Id,
                ct))
            .ToList();

        // A Staff account must have exactly one assignment.
        if (assignments.Count != 1)
        {
            return new HashSet<Guid>();
        }

        var assignment = assignments[0];

        if (assignment.FarmingAreaId == Guid.Empty
            || assignment.ManagerUserId == Guid.Empty
            || assignment.ManagerUserId == staff.Id)
        {
            return new HashSet<Guid>();
        }

        // Staff must not have Manager assignments.
        if (await _uow.FarmManagerAssignments.AnyAsync(
                item => item.ManagerUserId == staff.Id,
                ct))
        {
            return new HashSet<Guid>();
        }

        // Staff must not act as another Staff member's Manager.
        if (await _uow.FarmStaffAssignments.AnyAsync(
                item => item.ManagerUserId == staff.Id,
                ct))
        {
            return new HashSet<Guid>();
        }

        var manager = await _uow.Users.GetByIdAsync(
            assignment.ManagerUserId,
            ct);

        if (manager is null
            || manager.Role != UserRole.FarmManager
            || !manager.IsActive
            || manager.OwningFarmAdministratorId != ownerId)
        {
            return new HashSet<Guid>();
        }

        // Reuse Manager operational validation so that
        // Staff cannot inherit invalid Manager coverage.
        var managerAreaIds =
            await ResolveManagerAreaIdsAsync(
                manager,
                ct);

        if (!managerAreaIds.Contains(
                assignment.FarmingAreaId))
        {
            return new HashSet<Guid>();
        }

        // Staff receive only their own assigned area,
        // never the Manager's complete area scope.
        return new HashSet<Guid>
        {
            assignment.FarmingAreaId
        };
    }

    /// <summary>
    /// Resolves farming area access from persisted ownership
    /// and assignment relationships.
    ///
    /// Client-supplied area identifiers must never be treated
    /// as proof of operational authorization.
    /// </summary>
    internal async Task<HashSet<Guid>> AssignedAreaIdsAsync(
        AppUser user,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (user.Id == Guid.Empty || !user.IsActive)
        {
            return new HashSet<Guid>();
        }

        if (user.Role == UserRole.FarmAdministrator)
        {
            var source = _uow.FarmingAreas.Query();

            if (source is null)
            {
                return new HashSet<Guid>();
            }

            var query = source
                .Where(area =>
                    area.Id != Guid.Empty
                    && area.Administrators.Count == 1
                    && area.Administrators.Any(admin =>
                        admin.Id == user.Id
                        && admin.Role
                            == UserRole.FarmAdministrator
                        && admin.IsActive))
                .Select(area => area.Id);

            var ids = query.Provider is
                Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider
                    ? await query.ToListAsync(ct)
                    : query.ToList();

            return ids.ToHashSet();
        }

        if (user.Role == UserRole.FarmManager)
        {
            return await ResolveManagerAreaIdsAsync(
                user,
                ct);
        }

        if (user.Role == UserRole.FarmStaff)
        {
            return await ResolveStaffAreaIdsAsync(
                user,
                ct);
        }

        // Unknown or unsupported roles have no
        // operational farming area scope.
        return new HashSet<Guid>();
    }
}

/// <summary>Giới hạn báo cáo theo khu được phân công, rồi mới tính số liệu.</summary>
public sealed class ReportAreaGate
{
    private readonly IUnitOfWork _uow;
    private readonly FarmAreaScope _areas;

    public ReportAreaGate(IUnitOfWork uow, ICurrentUserService? currentUser = null)
    {
        _uow = uow;
        _areas = new FarmAreaScope(uow, currentUser);
    }

    public Task<HashSet<Guid>?> AreasAsync(Guid? requestedAreaId, CancellationToken ct)
        => _areas.SelectionAsync(requestedAreaId, ct);

    public async Task<HashSet<Guid>?> BoxIdsAsync(Guid? requestedAreaId, CancellationToken ct)
    {
        var areas = await AreasAsync(requestedAreaId, ct);
        if (areas is null) return null;
        var rowQuery = _uow.FarmingRows.Query();
        var rowIds = (rowQuery is null
                ? (await _uow.FarmingRows.GetAllAsync(ct)).Where(row => areas.Contains(row.FarmingAreaId)).Select(row => row.Id).ToList()
                : rowQuery.Provider is Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider
                    ? await rowQuery.Where(row => areas.Contains(row.FarmingAreaId)).Select(row => row.Id).ToListAsync(ct)
                    : rowQuery.Where(row => areas.Contains(row.FarmingAreaId)).Select(row => row.Id).ToList())
            .ToHashSet();
        var boxQuery = _uow.Boxes.Query();
        if (boxQuery is not null)
        {
            var ids = boxQuery.Where(box => rowIds.Contains(box.FarmingRowId)).Select(box => box.Id);
            return (ids.Provider is Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider
                ? await ids.ToListAsync(ct) : ids.ToList()).ToHashSet();
        }
        return (await _uow.Boxes.GetAllAsync(ct)).Where(box => rowIds.Contains(box.FarmingRowId))
            .Select(box => box.Id)
            .ToHashSet();
    }
}

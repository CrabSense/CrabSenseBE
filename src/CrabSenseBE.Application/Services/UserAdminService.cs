using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Auth;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace CrabSenseBE.Application.Services;

/// <summary>
/// Quản trị tài khoản. Ma trận quyền giống <see cref="AuthService.RegisterAsync"/>:
/// SystemAdministrator quản lý mọi tài khoản; FarmAdministrator chỉ quản lý Manager/Staff.
/// </summary>
public class UserAdminService : IUserAdminService
{
    private readonly IUnitOfWork _uow;

    public UserAdminService(IUnitOfWork uow) => _uow = uow;

    /// <summary>
/// Validates the current administrative actor against
/// the persisted account state.
/// </summary>
private async Task RequireActiveAdministratorAsync(
    UserRole callerRole,
    Guid callerId,
    CancellationToken ct)
{
    if (callerId == Guid.Empty
        || callerRole is not (
            UserRole.SystemAdministrator
            or UserRole.FarmAdministrator))
    {
        throw AppException.Forbidden(
            "A valid administrator is required.");
    }

    var caller = await _uow.Users.GetByIdAsync(
        callerId,
        ct);

    if (caller is null
        || !caller.IsActive
        || caller.Role != callerRole)
    {
        throw AppException.Forbidden(
            "The administrative actor is invalid or inactive.");
    }
}

    public async Task<ApiResponse<IEnumerable<UserDto>>> ListAsync(
        UserRole callerRole, Guid callerId, CancellationToken ct = default)
    {
        await RequireActiveAdministratorAsync(
            callerRole,
            callerId,
            ct);

        var users = await _uow.Users.GetAllAsync(ct);

        var managerAssignments =
            (await _uow.FarmManagerAssignments.GetAllAsync(ct))
            .ToList();

        var staffAssignments =
            (await _uow.FarmStaffAssignments.GetAllAsync(ct))
            .ToList();

        IEnumerable<AppUser> visible = users;

        if (callerRole == UserRole.FarmAdministrator)
        {
            var ownedAreaIds = await GetManagedAreaIdsAsync(
                callerId,
                ct);

            visible = users.Where(user =>
            {
                if (!CanManageRole(callerRole, user.Role))
                    return false;

                // Explicit employee ownership is mandatory.
                // Area membership alone does not grant access.
                if (user.OwningFarmAdministratorId != callerId)
                    return false;

                var assignedAreaIds = AreaIdsOf(
                    user,
                    managerAssignments,
                    staffAssignments);

                return assignedAreaIds.Count > 0
                    && assignedAreaIds.All(ownedAreaIds.Contains);
            });
        }

        var visibleUsers = visible.ToList();
        // Truy vấn user chung không nạp các khu của Farm Administrator; lấy tập trung
        // một lần để trả đủ dữ liệu và tránh phát sinh truy vấn N+1.
        var farmAdministratorIds = visibleUsers
            .Where(user => user.Role == UserRole.FarmAdministrator)
            .Select(user => user.Id)
            .ToArray();
        var areaAssignments = farmAdministratorIds.Length == 0
            ? new Dictionary<Guid, IReadOnlyCollection<Guid>>()
            : await _uow.GetFarmAdministratorAreaAssignmentsAsync(farmAdministratorIds, ct);

        var result = visibleUsers
            .OrderBy(user => user.Username)
            .Select(user =>
            {
                var dto = AuthService.MapToDto(user);
                if (user.Role == UserRole.FarmAdministrator)
                    dto = dto with
                    {
                        FarmingAreaIds = areaAssignments.TryGetValue(user.Id, out var managedAreaIds)
                            ? managedAreaIds
                            : Array.Empty<Guid>()
                    };
                else if (user.Role == UserRole.FarmManager)
                {
                    var managerAreaIds = managerAssignments
                        .Where(item => item.ManagerUserId == user.Id)
                        .Select(item => item.FarmingAreaId)
                        .Distinct()
                        .OrderBy(id => id)
                        .ToArray();
                    dto = dto with
                    {
                        FarmingAreaId = managerAreaIds.Length == 1
                            ? managerAreaIds[0]
                            : null,
                        FarmingAreaIds = managerAreaIds
                    };
                }
                else if (user.Role == UserRole.FarmStaff)
                {
                    var assignment = staffAssignments.FirstOrDefault(item => item.StaffUserId == user.Id);
                    if (assignment is not null)
                        dto = dto with
                        {
                            FarmingAreaId = assignment.FarmingAreaId,
                            ManagerUserId = assignment.ManagerUserId
                        };
                }
                return dto;
            })
            .ToList();

        return ApiResponse<IEnumerable<UserDto>>.Ok(result);
    }

    public async Task<ApiResponse<UserDto>> GetByIdAsync(
        Guid id, UserRole callerRole, Guid callerId, CancellationToken ct = default)
    {
        var user = await _uow.Users.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("User");
        if (!await CanManageAsync(callerRole, user, callerId, ct))
            throw AppException.NotFound("User");

        return ApiResponse<UserDto>.Ok(await ToDtoAsync(user, ct));
    }

    public Task<ApiResponse<UserDto>> SetActiveAsync(
        Guid id,
        bool isActive,
        UserRole callerRole,
        Guid callerId,
        CancellationToken ct = default)
    {
        return _uow.ExecuteSerializableAsync(
            transactionCt => SetActiveCoreAsync(
                id,
                isActive,
                callerRole,
                callerId,
                transactionCt),
            ct);
    }

    private async Task<ApiResponse<UserDto>> SetActiveCoreAsync(
        Guid id,
        bool isActive,
        UserRole callerRole,
        Guid callerId,
        CancellationToken ct)
    {
        var user = await _uow.Users.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("User");

        if (!await CanManageAsync(callerRole, user, callerId, ct))
            throw AppException.Forbidden("Bạn không có quyền quản lý tài khoản này.");

        // Tự khoá mình = tự đá khỏi hệ thống, không có đường vào lại ngoài DB.
        if (user.Id == callerId && !isActive)
            throw AppException.BadRequest("Không thể tự vô hiệu hoá tài khoản đang đăng nhập.");

        // Apply deactivation protection before changing
        // account state, security versions or refresh tokens.
        if (user.IsActive && !isActive)
        {
            if (user.Role == UserRole.FarmAdministrator)
            {
                await EnsureFarmAdministratorCanBeDeactivatedAsync(
                    user.Id,
                    ct);
            }
            else if (user.Role == UserRole.FarmManager)
            {
                // Preserve the existing Manager coverage protection.
                var assignedAreaIds =
                    await AssignedAreaIdsAsync(user, ct);

                if (assignedAreaIds.Count > 0)
                {
                    await EnsureActiveLotsRemainManageableAsync(
                        user.Id,
                        new HashSet<Guid>(),
                        assignedAreaIds,
                        ct);
                }
            }
        }

        // Calculate security versions before changing account state.
        var nextTokenVersion = user.IsActive != isActive
            ? checked(user.TokenVersion + 1)
            : user.TokenVersion;

        var nextRefreshTokenVersion = !isActive
            ? checked(user.RefreshTokenVersion + 1)
            : user.RefreshTokenVersion;

        user.TokenVersion = nextTokenVersion;
        user.RefreshTokenVersion = nextRefreshTokenVersion;

        user.IsActive = isActive;
        user.UpdatedAt = DateTime.UtcNow;

        if (!isActive)
        {
            user.RefreshToken = null;
            user.RefreshTokenHash = null;
            user.RefreshTokenExpiry = null;
        }

        _uow.Users.Update(user);
        await ConfigAudit.WriteAsync(
            _uow, callerId, isActive ? "ActivateUser" : "DeactivateUser",
            "AppUser", user.Id, $"IsActive={isActive}", ct);
        await _uow.SaveChangesAsync(ct);

        return ApiResponse<UserDto>.Ok(
            await ToDtoAsync(user, ct),
            isActive ? "Đã kích hoạt tài khoản." : "Đã vô hiệu hoá tài khoản.");
    }

    public Task<ApiResponse> ResetPasswordAsync(
    Guid id,
    string newPassword,
    UserRole callerRole,
    Guid callerId,
    CancellationToken ct = default)
{
    return _uow.ExecuteSerializableAsync(
        transactionCt => ResetPasswordCoreAsync(
            id,
            newPassword,
            callerRole,
            callerId,
            transactionCt),
        ct);
}

private async Task<ApiResponse> ResetPasswordCoreAsync(
    Guid id,
    string newPassword,
    UserRole callerRole,
    Guid callerId,
    CancellationToken ct)
{
    PasswordPolicy.ValidateReplacement(newPassword);

    var user = await _uow.Users.GetByIdAsync(id, ct)
        ?? throw AppException.NotFound("User");

    if (!await CanManageAsync(
            callerRole,
            user,
            callerId,
            ct))
    {
        throw AppException.Forbidden(
            "You cannot manage this account.");
    }

    // System administrator recovery is handled by platform operations.
    // The authenticated change-password flow remains available.
    if (user.Role == UserRole.SystemAdministrator)
        throw AppException.Forbidden("System administrator recovery requires platform operations.");

    // Calculate the new security versions before mutation.
    var nextRefreshTokenVersion =
        checked(user.RefreshTokenVersion + 1);

    var nextTokenVersion =
        checked(user.TokenVersion + 1);

    var passwordHash =
        BCrypt.Net.BCrypt.HashPassword(newPassword);

    user.PasswordHash = passwordHash;

    user.RefreshToken = null;
    user.RefreshTokenHash = null;
    user.RefreshTokenExpiry = null;

    user.RefreshTokenVersion = nextRefreshTokenVersion;
    user.TokenVersion = nextTokenVersion;

    user.UpdatedAt = DateTime.UtcNow;

    _uow.Users.Update(user);

    await ConfigAudit.WriteAsync(
        _uow,
        callerId,
        "ResetUserPassword",
        "AppUser",
        user.Id,
        "Refresh token revoked",
        ct);

    await _uow.SaveChangesAsync(ct);

    return ApiResponse.Ok(
        "Đã đặt lại mật khẩu.");
}


    public Task<ApiResponse<UserDto>> UpdateUserAsync(
        Guid id,
        UpdateAdminUserRequest request,
        UserRole callerRole,
        Guid callerId,
        CancellationToken ct = default)
    {
        return _uow.ExecuteSerializableAsync(
            transactionCt => UpdateUserCoreAsync(
                id,
                request,
                callerRole,
                callerId,
                transactionCt),
            ct);
    }

    private async Task<ApiResponse<UserDto>> UpdateUserCoreAsync(
        Guid id,
        UpdateAdminUserRequest request,
        UserRole callerRole,
        Guid callerId,
        CancellationToken ct)
    {
        if (request is null)
            throw AppException.BadRequest(
                "Request is required.");

        var user = await _uow.Users.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("User");

        // Check permission to manage target account
        if (!await CanManageAsync(callerRole, user, callerId, ct))
            throw AppException.Forbidden(
                "You cannot manage this account.");

        if (string.IsNullOrWhiteSpace(request.FullName))
            throw AppException.BadRequest(
                "Full name is required.");

        var fullName = request.FullName.Trim();

        var email =
            AccountIdentityGuard.NormalizeEmail(
                request.Email);

        // Validate changed identifiers only.
        // Do not force unrelated profile updates to repair legacy data.
        var emailChanged = !string.Equals(
            email,
            user.Email,
            StringComparison.Ordinal);

        if (emailChanged)
        {
            var identityGuard = new AccountIdentityGuard(_uow);

            await identityGuard.RequireAvailableIdentifierAsync(
                email,
                excludedUserId: user.Id,
                ct: ct);
        }

        var phone = AccountIdentityGuard.NormalizePhone(request.Phone);
        // Update employee information
        user.FullName = fullName;
        user.Email = email;

        user.Phone = phone;

        user.UpdatedAt = DateTime.UtcNow;

        _uow.Users.Update(user);
        await ConfigAudit.WriteAsync(
            _uow, callerId, "UpdateUser",
            "AppUser", user.Id,
            JsonSerializer.Serialize(new { user.FullName, user.Email, user.Phone }),
            ct);
        await _uow.SaveChangesAsync(ct);

        return ApiResponse<UserDto>.Ok(
            await ToDtoAsync(user, ct),
            "User updated successfully.");
    }


    public Task<ApiResponse<UserDto>> ChangeRoleAsync(
        Guid id,
        ChangeUserRoleRequest request,
        UserRole callerRole,
        Guid callerId,
        CancellationToken ct = default)
    {
        return _uow.ExecuteSerializableAsync(
            transactionCt => ChangeRoleCoreAsync(
                id,
                request,
                callerRole,
                callerId,
                transactionCt),
            ct);
    }

    private async Task<ApiResponse<UserDto>> ChangeRoleCoreAsync(
        Guid id,
        ChangeUserRoleRequest request,
        UserRole callerRole,
        Guid callerId,
        CancellationToken ct)
    {
    if (request is null)
    {
        throw AppException.BadRequest("Request is required.");
    }

    // Only administrators can perform employee role changes.
    if (callerRole is not (
        UserRole.SystemAdministrator or UserRole.FarmAdministrator))
    {
        throw AppException.Forbidden(
            "Only administrators can change employee roles.");
    }

    // Verify the authenticated caller against the database.
    if (callerId == Guid.Empty)
    {
        throw AppException.Forbidden(
            "A valid role change actor is required.");
    }

    var caller = await _uow.Users.GetByIdAsync(callerId, ct);

    if (caller is null
        || !caller.IsActive
        || caller.Role != callerRole)
    {
        throw AppException.Forbidden(
            "The role change actor is invalid or inactive.");
    }

    var user = await _uow.Users.GetByIdAsync(id, ct)
        ?? throw AppException.NotFound("User");

        // Verify permission for current target role
        if (!await CanManageAsync(callerRole, user, callerId, ct))
            throw AppException.Forbidden(
                "You cannot manage this account.");

        // Employee ownership must remain unchanged during role transitions.
        if (user.Role is UserRole.FarmManager or UserRole.FarmStaff)
        {
            if (!user.OwningFarmAdministratorId.HasValue
                || user.OwningFarmAdministratorId.Value == Guid.Empty)
            {
                throw AppException.Conflict(
                    "The employee does not have valid explicit ownership.");
            }

            var ownerId = user.OwningFarmAdministratorId.Value;

            if (callerRole == UserRole.FarmAdministrator
                && ownerId != callerId)
            {
                throw AppException.Forbidden(
                    "You cannot change the role of an employee "
                    + "owned by another Farm Administrator.");
            }

            var ownershipGuard = new FarmOwnershipGuard(_uow);

            await ownershipGuard.RequireFarmAdministratorAsync(
                ownerId,
                ct);
        }

        if (string.IsNullOrWhiteSpace(request.Role))
            throw AppException.BadRequest(
                "Role is required.");

        if (!UserRoleParsing.TryParse(
                request.Role, out var newRole))
            throw AppException.BadRequest(
                "Invalid role.");

        // Only FarmManager and FarmStaff are allowed
        // when FarmAdministrator changes employee roles.
        if (callerRole == UserRole.FarmAdministrator &&
            newRole is not (
                UserRole.FarmManager or UserRole.FarmStaff))
        {
            throw AppException.Forbidden(
                "FarmAdministrator can only assign " +
                "FarmManager or FarmStaff.");
        }

        // Prevent assigning SystemAdministrator
        // through this endpoint.
        if (newRole == UserRole.SystemAdministrator)
            throw AppException.Forbidden(
                "Cannot assign SystemAdministrator role.");

        if (user.Role == newRole)
            return ApiResponse<UserDto>.Ok(
                await ToDtoAsync(user, ct),
                "User already has this role.");

        if (user.Role is not (UserRole.FarmManager or UserRole.FarmStaff)
            || newRole is not (UserRole.FarmManager or UserRole.FarmStaff))
            throw AppException.BadRequest(
                "Chỉ hỗ trợ chuyển đổi FarmManager và FarmStaff qua endpoint này; "
                + "transition liên quan FarmAdministrator cần workflow phân công riêng.");

        var previousRole = user.Role;

        // Ownership has already been validated above.
        var owningFarmAdministratorId =
            user.OwningFarmAdministratorId
            ?? throw AppException.Conflict(
                "The employee does not have explicit ownership.");

        await MoveAssignmentForRoleChangeAsync(
            user,
            newRole,
            request.ManagerUserId,
            owningFarmAdministratorId,
            callerId,
            ct);

        user.Role = newRole;
        user.UserCode = await NextUserCodeAsync(newRole, ct);
        user.UpdatedAt = DateTime.UtcNow;

        // Invalidate the refresh token after role change.
        user.RefreshToken = null;
        user.RefreshTokenHash = null;
        user.RefreshTokenExpiry = null;
        user.RefreshTokenVersion++;
        user.TokenVersion++;

        _uow.Users.Update(user);
        await ConfigAudit.WriteAsync(
            _uow, callerId, "ChangeUserRole",
            "AppUser", user.Id,
            JsonSerializer.Serialize(new { Before = previousRole, After = newRole }),
            ct);
        await _uow.SaveChangesAsync(ct);

        return ApiResponse<UserDto>.Ok(
            await ToDtoAsync(user, ct),
            "User role updated successfully.");
    }

    public Task<ApiResponse<UserDto>> UpdateManagerFarmingAreasAsync(
        Guid id,
        UpdateManagerFarmingAreasRequest request,
        UserRole callerRole,
        Guid callerId,
        CancellationToken ct = default)
    {
        return _uow.ExecuteSerializableAsync(
            transactionCt => UpdateManagerFarmingAreasCoreAsync(
                id,
                request,
                callerRole,
                callerId,
                transactionCt),
            ct);
    }

    private async Task<ApiResponse<UserDto>>
        UpdateManagerFarmingAreasCoreAsync(
            Guid id,
            UpdateManagerFarmingAreasRequest request,
            UserRole callerRole,
            Guid callerId,
            CancellationToken ct)
    {
        if (callerRole != UserRole.FarmAdministrator)
        {
            throw AppException.Forbidden(
                "Only Farm Administrators can update Manager area assignments.");
        }

        if (request is null)
        {
            throw AppException.BadRequest("Request is required.");
        }

        // WF-01: Only the owning Farm Administrator can modify
        // a Manager's area assignments.
        var ownershipGuard = new FarmOwnershipGuard(_uow);

        var manager = await ownershipGuard.RequireOwnedEmployeeAsync(
            callerId,
            id,
            UserRole.FarmManager,
            ct);

        var requestedAreaIds =
            (request.FarmingAreaIds ?? Array.Empty<Guid>())
            .Distinct()
            .ToHashSet();

        if (requestedAreaIds.Count == 0
            || requestedAreaIds.Contains(Guid.Empty))
        {
            throw AppException.BadRequest(
                "A FarmManager must be assigned to at least one valid farming area.");
        }

        // Every requested area must belong to the Manager's owner.
        await ownershipGuard.RequireOwnedAreasAsync(
            callerId,
            requestedAreaIds,
            ct);

        var existing = (await _uow.FarmManagerAssignments.FindAsync(
                item => item.ManagerUserId == manager.Id,
                ct))
            .ToList();

        var existingAreaIds = existing
            .Select(item => item.FarmingAreaId)
            .ToHashSet();

        // Do not automatically repair or adopt invalid legacy assignments.
        // Every existing Manager area must belong to the same owner.
        if (existingAreaIds.Count == 0)
        {
            throw AppException.Conflict(
                "The FarmManager has no valid existing area assignment.");
        }

        await ownershipGuard.RequireOwnedAreasAsync(
            callerId,
            existingAreaIds,
            ct);

        // Determine the complete assignment changes.
        var addedAreaIds = requestedAreaIds
            .Except(existingAreaIds)
            .ToHashSet();


        var removedAreaIds = existingAreaIds
            .Except(requestedAreaIds)
            .ToHashSet();

        // An unchanged assignment is an idempotent success.
        //
        // Do not revoke sessions, rewrite assignment records,
        // update timestamps, or write a mutation audit for a no-op.
        if (addedAreaIds.Count == 0 &&
            removedAreaIds.Count == 0)
        {
            return ApiResponse<UserDto>.Ok(
                await ToDtoAsync(manager, ct),
                "The Farm Manager already has these farming area assignments.");
        }

        if (removedAreaIds.Count > 0

            && await _uow.FarmStaffAssignments.AnyAsync(
                item => item.ManagerUserId == manager.Id
                    && removedAreaIds.Contains(item.FarmingAreaId), ct))
            throw AppException.Conflict(
                "Hãy chuyển Farm Staff trong khu bị thu hồi sang Manager khác trước.");


        await EnsureActiveLotsRemainManageableAsync(
            manager.Id,
            requestedAreaIds,
            removedAreaIds,
            ct);

        // A real operational scope change must invalidate the
        // Manager's existing authorization generation.
        //
        // Persist this account mutation in the same transaction
        // as the assignment changes.
        var changedAt = DateTime.UtcNow;

        manager.InvalidateSessionsForManagerAreaChange(
            changedAt);

        _uow.Users.Update(manager);

        foreach (var assignment in existing
                    .Where(item => removedAreaIds.Contains(item.FarmingAreaId)))

            _uow.FarmManagerAssignments.Remove(assignment);
        foreach (var areaId in addedAreaIds)
        {
            if (await _uow.FarmManagerAssignments.AnyAsync(
                    item => item.ManagerUserId == manager.Id
                        && item.FarmingAreaId == areaId, ct))
                throw AppException.Conflict(
                    "FarmManager đã được phân công khu này.");
            await _uow.FarmManagerAssignments.AddAsync(
                new FarmManagerAssignment
                {
                    ManagerUserId = manager.Id,
                    FarmingAreaId = areaId,
                    AssignedByUserId = callerId
                },
                ct);
        }

        await ConfigAudit.WriteAsync(
            _uow,
            callerId,
            "UpdateManagerFarmingAreas",
            "AppUser",
            manager.Id,
            JsonSerializer.Serialize(new
            {
                Before = existingAreaIds.OrderBy(areaId => areaId),
                After = requestedAreaIds.OrderBy(areaId => areaId),
                Added = addedAreaIds.OrderBy(areaId => areaId)
                    .Select(areaId => new { FarmingAreaId = areaId, AssignedByUserId = callerId }),
                Removed = existing
                    .Where(item => removedAreaIds.Contains(item.FarmingAreaId))
                    .Select(item => new
                    {
                        item.FarmingAreaId,
                        PreviousAssignedByUserId = item.AssignedByUserId,
                        RevokedByUserId = callerId
                    }),
                ChangedAt = changedAt,
                SessionsRevoked = true
            }),
            ct);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<UserDto>.Ok(
            await ToDtoAsync(manager, ct),
            "Đã cập nhật các khu được phân công cho FarmManager.");
    }

    /// <summary>
    /// Updates the farming area and responsible Manager
    /// of an existing FarmStaff account.
    /// </summary>
    public Task<ApiResponse<UserDto>> UpdateStaffAssignmentAsync(
        Guid id,
        UpdateStaffAssignmentRequest request,
        UserRole callerRole,
        Guid callerId,
        CancellationToken ct = default)
    {
        return _uow.ExecuteSerializableAsync(
            transactionCt => UpdateStaffAssignmentCoreAsync(
                id,
                request,
                callerRole,
                callerId,
                transactionCt),
            ct);
    }


    /// <summary>
    /// Validates a Staff reassignment request, including explicit
    /// employee ownership and both current and destination assignments.
    ///
    /// All validation and persistence must remain within
    /// the serializable transaction boundary.
    /// </summary>
    private async Task<ApiResponse<UserDto>>
        UpdateStaffAssignmentCoreAsync(
            Guid id,
            UpdateStaffAssignmentRequest request,
            UserRole callerRole,
            Guid callerId,
            CancellationToken ct)
    {
        // Only the owning Farm Administrator may reassign Staff.
        if (callerRole != UserRole.FarmAdministrator)
        {
            throw AppException.Forbidden(
                "Only Farm Administrators can update Staff assignments.");
        }

        if (request is null)
        {
            throw AppException.BadRequest(
                "Request is required.");
        }

        if (request.FarmingAreaId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "A valid farming area is required.");
        }

        if (request.ManagerUserId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "A valid responsible Farm Manager is required.");
        }

        var ownershipGuard = new FarmOwnershipGuard(_uow);

        // Validate the active Farm Administrator and the explicit
        // ownership of the target Staff account.
        // Inactive Staff accounts are allowed to be reassigned.
        var staff = await ownershipGuard.RequireOwnedEmployeeAsync(
            callerId,
            id,
            UserRole.FarmStaff,
            ct);

        if (request.ManagerUserId == staff.Id)
        {
            throw AppException.BadRequest(
                "A FarmStaff account cannot be its own responsible Manager.");
        }

        // A valid Staff account must have exactly one assignment.
        // Do not automatically create or repair legacy assignments.
        var existingAssignments =
            (await _uow.FarmStaffAssignments.FindAsync(
                assignment => assignment.StaffUserId == staff.Id,
                ct))
            .ToList();

        if (existingAssignments.Count != 1)
        {
            throw AppException.Conflict(
                "The FarmStaff account must have exactly one "
                + "valid existing assignment.");
        }

        var existingAssignment = existingAssignments[0];

        // Reject structurally invalid existing assignments.
        if (existingAssignment.FarmingAreaId == Guid.Empty
            || existingAssignment.ManagerUserId == Guid.Empty
            || existingAssignment.ManagerUserId == staff.Id)
        {
            throw AppException.Conflict(
                "The existing Staff assignment is invalid.");
        }

        // A Staff account must not also have Manager assignments.
        if (await _uow.FarmManagerAssignments.AnyAsync(
                assignment => assignment.ManagerUserId == staff.Id,
                ct))
        {
            throw AppException.Conflict(
                "The FarmStaff account has inconsistent Manager assignments.");
        }

        // A Staff account must not act as the responsible
        // Manager of another Staff account.
        if (await _uow.FarmStaffAssignments.AnyAsync(
                assignment => assignment.ManagerUserId == staff.Id,
                ct))
        {
            throw AppException.Conflict(
                "The FarmStaff account has inconsistent subordinate assignments.");
        }

        // Validate the current assignment without requiring
        // the current Manager to be active.
        try
        {
            await ownershipGuard.RequireOwnedAreasAsync(
                callerId,
                new[] { existingAssignment.FarmingAreaId },
                ct);

            await ownershipGuard.RequireCurrentOwnedManagerForAreaAsync(
                callerId,
                existingAssignment.ManagerUserId,
                existingAssignment.FarmingAreaId,
                ct);
        }
        catch (AppException ex)
            when (ex.StatusCode is 400 or 403 or 404)
        {
            // Invalid existing relationships must not be silently
            // repaired through the reassignment operation.
            throw AppException.Conflict(
                "The existing Staff assignment has inconsistent "
                + "ownership or Manager membership.");
        }

        // The destination Area must belong to the same
        // Farm Administrator who owns the Staff account.
        await ownershipGuard.RequireOwnedAreasAsync(
            callerId,
            new[] { request.FarmingAreaId },
            ct);

        // The destination Manager must be active, have the
        // FarmManager role, belong to the same owner, and
        // manage the requested destination Area.
        await ownershipGuard.RequireOwnedManagerForAreaAsync(
            callerId,
            request.ManagerUserId,
            request.FarmingAreaId,
            ct);

        // A valid unchanged assignment is an idempotent success.
        // Do not update timestamps, revoke tokens, or write
        // a reassignment audit for an unchanged assignment.
        if (existingAssignment.FarmingAreaId == request.FarmingAreaId
            && existingAssignment.ManagerUserId == request.ManagerUserId)
        {
            return ApiResponse<UserDto>.Ok(
                await ToDtoAsync(staff, ct),
                "Staff already has this assignment.");
        }


var operationLogs = _uow.OperationLogs
    ?? throw new InvalidOperationException(
        "Mandatory Staff reassignment auditing is unavailable.");

var changedAt = DateTime.UtcNow;

// Capture the previous assignment before mutation.
var previousAreaId =
    existingAssignment.FarmingAreaId;

var previousManagerId =
    existingAssignment.ManagerUserId;

var previousAssignedByUserId =
    existingAssignment.AssignedByUserId;

var auditDetails = JsonSerializer.Serialize(new
{
    staffUserId = staff.Id,
    assignmentId = existingAssignment.Id,
    owningFarmAdministratorId =
        staff.OwningFarmAdministratorId,
    changedByUserId = callerId,
    changedAtUtc = changedAt,

    previousAssignment = new
    {
        farmingAreaId = previousAreaId,
        managerUserId = previousManagerId,
        assignedByUserId = previousAssignedByUserId
    },

    newAssignment = new
    {
        farmingAreaId = request.FarmingAreaId,
        managerUserId = request.ManagerUserId,
        assignedByUserId = callerId
    },

    sessionsRevoked = true
});

// Revoke existing sessions and mutate the tracked assignment.
ApplyStaffReassignmentSessionInvalidation(
    staff,
    changedAt);

ApplyStaffAssignmentMutation(
    existingAssignment,
    request,
    callerId,
    changedAt);

// The audit record is mandatory and belongs to the
// same database transaction as the business mutation.
await operationLogs.AddAsync(
    new OperationLog
    {
        UserId = callerId,
        Action = "UpdateStaffAssignment",
        EntityType = nameof(FarmStaffAssignment),
        EntityId = existingAssignment.Id,
        Details = auditDetails
    },
    ct);

// Persist assignment, session revocation and audit atomically.
await _uow.SaveChangesAsync(ct);

return ApiResponse<UserDto>.Ok(
    await ToDtoAsync(staff, ct),
    "Staff assignment updated successfully.");

    }


    /// <summary>
    /// Applies a validated Staff reassignment to the existing
    /// tracked assignment entity.
    ///
    /// This method does not authorize the operation, persist
    /// changes, revoke sessions, or write audit records.
    /// The caller must perform those responsibilities within
    /// the same serializable transaction.
    /// </summary>
    private static void ApplyStaffAssignmentMutation(
        FarmStaffAssignment assignment,
        UpdateStaffAssignmentRequest request,
        Guid callerId,
        DateTime changedAt)
    {
        assignment.Reassign(
            request.FarmingAreaId,
            request.ManagerUserId,
            callerId,
            changedAt);
    }


    /// <summary>
    /// Revokes the existing access and refresh sessions of
    /// a Staff account after a validated assignment change.
    ///
    /// The account must already be tracked by the current
    /// unit of work. Persistence belongs to the enclosing
    /// serializable transaction.
    /// </summary>
    private static void ApplyStaffReassignmentSessionInvalidation(
        AppUser staff,
        DateTime changedAt)
    {
        staff.InvalidateSessionsForStaffReassignment(
            changedAt);
    }



    /// <summary>
/// Determines whether an active administrator can manage
/// the specified account.
/// Farm Administrators must satisfy both explicit employee
/// ownership and farming area scope.
/// </summary>
private async Task<bool> CanManageAsync(
    UserRole callerRole,
    AppUser target,
    Guid callerId,
    CancellationToken ct)
{
    await RequireActiveAdministratorAsync(
        callerRole,
        callerId,
        ct);

    // Preserve existing platform administration privileges.
    if (callerRole == UserRole.SystemAdministrator)
        return true;

    if (!CanManageRole(callerRole, target.Role))
        return false;

    // Explicit ownership is required for every employee
    // managed by a Farm Administrator.
    if (target.OwningFarmAdministratorId != callerId)
        return false;

    var targetAreaIds = await AssignedAreaIdsAsync(
        target,
        ct);

    if (targetAreaIds.Count == 0)
        return false;

    var ownedAreaIds = await GetManagedAreaIdsAsync(
        callerId,
        ct);

    return targetAreaIds.All(ownedAreaIds.Contains);
}

    private async Task MoveAssignmentForRoleChangeAsync(
        AppUser user,
        UserRole newRole,
        Guid? managerUserId,
        Guid owningFarmAdministratorId,
        Guid callerId,
        CancellationToken ct)
    {
        var ownershipGuard = new FarmOwnershipGuard(_uow);

        // Ownership is immutable during employee role transitions.
        if (owningFarmAdministratorId == Guid.Empty
            || user.OwningFarmAdministratorId
                != owningFarmAdministratorId)
        {
            throw AppException.Conflict(
                "The employee ownership is invalid.");
        }

        // FarmManager -> FarmStaff.
        if (user.Role == UserRole.FarmManager
            && newRole == UserRole.FarmStaff)
        {
            var ownAssignments =
                (await _uow.FarmManagerAssignments.FindAsync(
                    item => item.ManagerUserId == user.Id,
                    ct))
                .ToList();

            // A Staff account can belong to exactly one Area.
            if (ownAssignments.Count != 1)
            {
                throw AppException.BadRequest(
                    "A FarmManager must have exactly one farming area "
                    + "before changing to FarmStaff.");
            }

            var currentAreaId =
                ownAssignments[0].FarmingAreaId;

            // Verify the current Area belongs to the employee's owner.
            await ownershipGuard.RequireOwnedAreasAsync(
                owningFarmAdministratorId,
                new[] { currentAreaId },
                ct);

            // A Manager must not already have a Staff assignment.
            if (await _uow.FarmStaffAssignments.AnyAsync(
                    item => item.StaffUserId == user.Id,
                    ct))
            {
                throw AppException.Conflict(
                    "The FarmManager already has an inconsistent "
                    + "Staff assignment.");
            }

            // Preserve existing subordinate Staff protection.
            if (await _uow.FarmStaffAssignments.AnyAsync(
                    item => item.ManagerUserId == user.Id,
                    ct))
            {
                throw AppException.BadRequest(
                    "Reassign subordinate FarmStaff to another "
                    + "FarmManager before changing this role.");
            }

            // A new Staff account requires a responsible Manager.
            if (!managerUserId.HasValue
                || managerUserId.Value == Guid.Empty
                || managerUserId.Value == user.Id)
            {
                throw AppException.BadRequest(
                    "A valid responsible FarmManager is required.");
            }

            // The replacement Manager must:
            // - belong to the same Farm Administrator;
            // - have the FarmManager role;
            // - be active;
            // - manage the current Area;
            // - have valid ownership for all assigned Areas.
            await ownershipGuard.RequireOwnedManagerForAreaAsync(
                owningFarmAdministratorId,
                managerUserId.Value,
                currentAreaId,
                ct);

            // Preserve active Crab Lot coverage protection.
            await EnsureActiveLotsRemainManageableAsync(
                user.Id,
                new HashSet<Guid>(),
                new HashSet<Guid> { currentAreaId },
                ct);

            // All validations have passed.
            foreach (var assignment in ownAssignments)
            {
                _uow.FarmManagerAssignments.Remove(assignment);
            }

            await _uow.FarmStaffAssignments.AddAsync(
                new FarmStaffAssignment
                {
                    StaffUserId = user.Id,
                    ManagerUserId = managerUserId.Value,
                    FarmingAreaId = currentAreaId,
                    AssignedByUserId = callerId
                },
                ct);

            return;
        }

        // FarmStaff -> FarmManager.
        if (user.Role == UserRole.FarmStaff
            && newRole == UserRole.FarmManager)
        {
            // The new Manager cannot have a responsible Manager.
            if (managerUserId.HasValue)
            {
                throw AppException.BadRequest(
                    "ManagerUserId must not be supplied "
                    + "when changing to FarmManager.");
            }

            var ownAssignments =
                (await _uow.FarmStaffAssignments.FindAsync(
                    item => item.StaffUserId == user.Id,
                    ct))
                .ToList();

            // A valid Staff account must have exactly one assignment.
            if (ownAssignments.Count != 1)
            {
                throw AppException.Conflict(
                    "The FarmStaff account must have exactly one "
                    + "valid assignment before changing roles.");
            }

            var ownAssignment = ownAssignments[0];

            var currentAreaId =
                ownAssignment.FarmingAreaId;

            // Verify current Area ownership.
            await ownershipGuard.RequireOwnedAreasAsync(
                owningFarmAdministratorId,
                new[] { currentAreaId },
                ct);

            // Validate the current responsible Manager.
            await ownershipGuard.RequireOwnedManagerForAreaAsync(
                owningFarmAdministratorId,
                ownAssignment.ManagerUserId,
                currentAreaId,
                ct);

            // A Staff account must not already have Manager assignments.
            if (await _uow.FarmManagerAssignments.AnyAsync(
                    item => item.ManagerUserId == user.Id,
                    ct))
            {
                throw AppException.Conflict(
                    "The FarmStaff account already has inconsistent "
                    + "Manager assignments.");
            }

            // Reject invalid subordinate assignments before promotion.
            if (await _uow.FarmStaffAssignments.AnyAsync(
                    item => item.ManagerUserId == user.Id,
                    ct))
            {
                throw AppException.Conflict(
                    "The FarmStaff account has invalid subordinate "
                    + "Staff assignments.");
            }

            // All validations have passed.
            _uow.FarmStaffAssignments.Remove(ownAssignment);

            await _uow.FarmManagerAssignments.AddAsync(
                new FarmManagerAssignment
                {
                    ManagerUserId = user.Id,
                    FarmingAreaId = currentAreaId,
                    AssignedByUserId = callerId
                },
                ct);

            return;
        }

        throw AppException.BadRequest(
            "The requested employee role transition is not supported.");
    }

    private async Task<HashSet<Guid>> AssignedAreaIdsAsync(
    AppUser user,
    CancellationToken ct)
{
    if (user.Role == UserRole.FarmManager)
    {
        return (await _uow.FarmManagerAssignments.FindAsync(
                item => item.ManagerUserId == user.Id,
                ct))
            .Select(item => item.FarmingAreaId)
            .ToHashSet();
    }

    if (user.Role == UserRole.FarmStaff)
    {
        var assignments =
            (await _uow.FarmStaffAssignments.FindAsync(
                item => item.StaffUserId == user.Id,
                ct))
            .ToList();

        if (assignments.Count != 1
            || assignments[0].FarmingAreaId == Guid.Empty)
        {
            return new HashSet<Guid>();
        }

        return new HashSet<Guid>
        {
            assignments[0].FarmingAreaId
        };
    }

    return new HashSet<Guid>();
}

    private static HashSet<Guid> AreaIdsOf(
    AppUser user,
    IReadOnlyCollection<FarmManagerAssignment> managers,
    IReadOnlyCollection<FarmStaffAssignment> staff)
{
    if (user.Role == UserRole.FarmManager)
    {
        return managers
            .Where(item => item.ManagerUserId == user.Id)
            .Select(item => item.FarmingAreaId)
            .ToHashSet();
    }

    if (user.Role == UserRole.FarmStaff)
    {
        var assignments = staff
            .Where(item => item.StaffUserId == user.Id)
            .ToList();

        if (assignments.Count != 1
            || assignments[0].FarmingAreaId == Guid.Empty)
        {
            return new HashSet<Guid>();
        }

        return new HashSet<Guid>
        {
            assignments[0].FarmingAreaId
        };
    }

    return new HashSet<Guid>();
}

    private async Task<UserDto> ToDtoAsync(AppUser user, CancellationToken ct)
    {
        var dto = AuthService.MapToDto(user);
        if (user.Role == UserRole.FarmManager)
        {
            var areaIds = (await _uow.FarmManagerAssignments.FindAsync(
                    item => item.ManagerUserId == user.Id, ct))
                .Select(item => item.FarmingAreaId)
                .Distinct()
                .OrderBy(id => id)
                .ToArray();
            dto = dto with
            {
                FarmingAreaId = areaIds.Length == 1 ? areaIds[0] : null,
                FarmingAreaIds = areaIds
            };
        }
        else if (user.Role == UserRole.FarmStaff)
        {
            var assignment = await _uow.FarmStaffAssignments.FirstOrDefaultAsync(
                item => item.StaffUserId == user.Id, ct);
            if (assignment is not null)
                dto = dto with
                {
                    FarmingAreaId = assignment.FarmingAreaId,
                    ManagerUserId = assignment.ManagerUserId
                };
        }

        return dto;
    }

    private async Task<string> NextUserCodeAsync(UserRole role, CancellationToken ct)
    {
        var number = await _uow.GetNextUserCodeNumberAsync(role, ct);
        var userCode = UserCodes.Format(role, number);
        while (await _uow.Users.AnyAsync(user => user.UserCode == userCode, ct))
        {
            number = await _uow.GetNextUserCodeNumberAsync(role, ct);
            userCode = UserCodes.Format(role, number);
        }

        return userCode;
    }

    /// <summary>
/// Prevents Farm Administrator deactivation when
/// farming areas associated with the administrator
/// still contain open, non-cancelled Crab Lots.
///
/// Deactivation must not silently invalidate the
/// operational scope required to manage those lots.
/// </summary>
private async Task EnsureFarmAdministratorCanBeDeactivatedAsync(
    Guid farmAdministratorId,
    CancellationToken ct)
{
    ct.ThrowIfCancellationRequested();

    // Include every area associated with this administrator.
    // Do not exclude inconsistent legacy ownership records
    // when evaluating the consequences of deactivation.
    var associatedAreas =
        await _uow.FarmingAreas.FindAsync(
            area => area.Administrators.Any(
                admin => admin.Id == farmAdministratorId),
            ct);

    var associatedAreaIds = associatedAreas
        .Select(area => area.Id)
        .ToHashSet();

    if (associatedAreaIds.Count == 0)
    {
        return;
    }

    // Find Crab Lots associated with any affected area.
    var lotLinks = await _uow.CrabLotAreas.FindAsync(
        link => associatedAreaIds.Contains(
            link.FarmingAreaId),
        ct);

    var impactedLotIds = lotLinks
        .Select(link => link.CrabLotId)
        .ToHashSet();

    if (impactedLotIds.Count == 0)
    {
        return;
    }

    // Completed and Closed are independent business states.
    // A completed lot remains protected until it is closed.
    var impactedLots = await _uow.CrabLots.FindAsync(
        lot =>
            impactedLotIds.Contains(lot.Id)
            && lot.ClosedAt == null,
        ct);

    var blockingLot = impactedLots
        .Where(lot =>
            impactedLotIds.Contains(lot.Id)
            && lot.ClosedAt is null
            && !string.Equals(
                lot.Status,
                "Cancelled",
                StringComparison.OrdinalIgnoreCase))
        .OrderBy(lot => lot.LotCode)
        .ThenBy(lot => lot.Id)
        .FirstOrDefault();

    if (blockingLot is not null)
    {
        throw AppException.Conflict(
            $"Cannot deactivate the Farm Administrator "
            + $"because Crab Lot '{blockingLot.LotCode}' "
            + "is still open. "
            + "Complete the applicable lot closure "
            + "or cancellation workflow first.");
    }
}

    private async Task EnsureActiveLotsRemainManageableAsync(
        Guid managerId,
        HashSet<Guid> replacementAreaIds,
        HashSet<Guid> removedAreaIds,
        CancellationToken ct)
    {
        if (removedAreaIds.Count == 0)
            return;

        var lotLinks = (await _uow.CrabLotAreas.GetAllAsync(ct))
            .GroupBy(link => link.CrabLotId)
            .ToDictionary(
                group => group.Key,
                group => group.Select(link => link.FarmingAreaId)
                    .Where(areaId => areaId != Guid.Empty)
                    .Distinct()
                    .ToHashSet());
        var impactedLots = (await _uow.CrabLots.GetAllAsync(ct))
            .Where(lot => lot.ClosedAt is null
                && !string.Equals(
                    lot.Status, "Cancelled", StringComparison.OrdinalIgnoreCase)
                && lotLinks.TryGetValue(lot.Id, out var areas)
                && areas.Overlaps(removedAreaIds))
            .ToList();
        if (impactedLots.Count == 0)
            return;

        // Only active Managers with explicit ownership can provide
        // valid coverage for active Crab Lots.
        var activeManagers = (await _uow.Users.GetAllAsync(ct))
            .Where(user =>
                user.Role == UserRole.FarmManager
                && user.IsActive
                && user.OwningFarmAdministratorId.HasValue
                && user.OwningFarmAdministratorId.Value != Guid.Empty)
            .ToDictionary(user => user.Id);

        var assignmentsByManager =
            (await _uow.FarmManagerAssignments.GetAllAsync(ct))
            .Where(item => activeManagers.ContainsKey(item.ManagerUserId))
            .GroupBy(item => item.ManagerUserId)
            .ToDictionary(
                group => group.Key,
                group => group
                    .Select(item => item.FarmingAreaId)
                    .ToHashSet());

        // Evaluate the proposed assignment state instead of the old state.
        if (activeManagers.ContainsKey(managerId))
        {
            assignmentsByManager[managerId] = replacementAreaIds;
        }

        var ownershipGuard = new FarmOwnershipGuard(_uow);

        var validManagerCoverage = new List<HashSet<Guid>>();

        foreach (var assignment in assignmentsByManager)
        {
            var candidateManager = activeManagers[assignment.Key];
            var candidateAreaIds = assignment.Value;

            if (candidateAreaIds.Count == 0)
                continue;

            // Avoid validating Managers that cannot cover any impacted lot.
            if (!impactedLots.Any(lot =>
                    lotLinks[lot.Id].IsSubsetOf(candidateAreaIds)))
            {
                continue;
            }

            try
            {
                // Every Area assigned to the candidate Manager must belong
                // to that Manager's explicit Farm Administrator owner.
                await ownershipGuard.RequireOwnedAreasAsync(
                    candidateManager.OwningFarmAdministratorId!.Value,
                    candidateAreaIds,
                    ct);

                validManagerCoverage.Add(candidateAreaIds);
            }
            catch (AppException ex)
                when (ex.StatusCode is 400 or 403)
            {
                // Invalid ownership is not valid Manager coverage.
                // Preserve the existing account and assignment data.
                continue;
            }
        }

        foreach (var lot in impactedLots)
        {
            var requiredAreaIds = lotLinks[lot.Id];

            if (!validManagerCoverage.Any(requiredAreaIds.IsSubsetOf))
            {
                throw AppException.Conflict(
                    $"Cannot remove the farming area because active Crab Lot "
                    + $"'{lot.LotCode}' would no longer have a valid "
                    + "FarmManager covering all its farming areas.");
            }
        }
    }

    /// <summary>
/// Returns farming areas exclusively owned by the
/// specified active Farm Administrator.
/// </summary>
private async Task<HashSet<Guid>> GetManagedAreaIdsAsync(
    Guid callerId,
    CancellationToken ct)
{
    var areas = await _uow.FarmingAreas.FindAsync(
        area =>
            area.Administrators.Count == 1
            && area.Administrators.Any(admin =>
                admin.Id == callerId
                && admin.Role == UserRole.FarmAdministrator
                && admin.IsActive),
        ct);

    return areas
        .Select(area => area.Id)
        .Where(id => id != Guid.Empty)
        .ToHashSet();
}

    private static bool CanManageRole(UserRole caller, UserRole target) =>
        caller == UserRole.FarmAdministrator &&
        target is UserRole.FarmManager or UserRole.FarmStaff;
}

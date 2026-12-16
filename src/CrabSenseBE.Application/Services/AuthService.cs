using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Auth;
using CrabSenseBE.Application.DTOs.SystemPlatform;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

public partial class AuthService : IAuthService
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private readonly IUnitOfWork _uow;
    private readonly IJwtService _jwt;

    private readonly ISystemPlatformService? _platform;

    public AuthService(IUnitOfWork uow, IJwtService jwt, ISystemPlatformService? platform = null,
        IMediaStorageService? media = null)
    {
        _uow = uow;
        _jwt = jwt;
        _platform = platform;
        _media = media;
    }

    private async Task<SecurityPolicyDto> SecurityPolicyAsync(CancellationToken ct)
        => _platform is null ? new SecurityPolicyDto(30, 5, true)
            : (await _platform.GetPolicyAsync(ct)).Data
                ?? throw new InvalidOperationException("Security policy unavailable.");

    public async Task<ApiResponse<LoginResponse>> LoginAsync(
        LoginRequest request, CancellationToken ct = default, string? ipAddress = null, string? userAgent = null)
    {
        if (string.IsNullOrWhiteSpace(request.Username) ||
            string.IsNullOrWhiteSpace(request.Password))
            throw AppException.Unauthorized("Invalid username or password.");

        // Match the same identifiers as AccountIdentityGuard. Keep password bytes intact.
        var identifier = request.Username.Trim().ToLowerInvariant();
        // Reject ambiguous login identifiers instead of
        // selecting an arbitrary matching account.
        var matchingUsers =
            (await _uow.Users.FindAsync(
                user =>
                    user.Username.Trim().ToLower() == identifier
                    || user.Email.Trim().ToLower() == identifier,
                ct))
            .Take(2)
            .ToList();

        if (matchingUsers.Count > 1)
        {
            throw AppException.Unauthorized(
                "Invalid username or password.");
        }

        var user = matchingUsers.Count == 1
            && matchingUsers[0].IsActive
                ? matchingUsers[0]
                : null;

        if (user is null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
        {
            if (user is not null)
            {
                await _uow.OperationLogs.AddAsync(new OperationLog
                {
                    UserId = user.Id,
                    Action = "LoginFailed",
                    EntityType = "AppUser",
                    EntityId = user.Id,
                    Details = request.Username,
                    IpAddress = ipAddress,
                }, ct);
                if (_platform is not null)
                    await RecordFailureThresholdAsync(user, ipAddress, ct);
                await _uow.SaveChangesAsync(ct);
            }
            throw AppException.Unauthorized("Invalid username or password.");
        }

        var policy = await SecurityPolicyAsync(ct);
        var accessToken = _jwt.GenerateAccessToken(user);
        var refreshToken = _jwt.GenerateRefreshToken();

        user.RefreshToken = null;
        user.RefreshTokenHash = HashRefreshToken(refreshToken);
        user.RefreshTokenExpiry = DateTime.UtcNow.AddDays(Math.Clamp(policy.SessionDays, 1, 90));
        user.RefreshTokenVersion++;
        user.LastLoginAt = DateTime.UtcNow;
        user.LastLoginIp = ipAddress;
        user.LastUserAgent = userAgent;
        _uow.Users.Update(user);
        await _uow.OperationLogs.AddAsync(new OperationLog
        {
            UserId = user.Id,
            Action = "Login",
            EntityType = "AppUser",
            EntityId = user.Id,
            IpAddress = ipAddress,
        }, ct);
        await _uow.SaveChangesAsync(ct);

        return ApiResponse<LoginResponse>.Ok(new LoginResponse(
            accessToken.Token,
            refreshToken,
            accessToken.ExpiresAt,
            await ToDtoAsync(user, ct)
        ));
    }

    public async Task<ApiResponse<LoginResponse>> RefreshTokenAsync(RefreshTokenRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken)
            || request.RefreshToken.StartsWith("mock_", StringComparison.OrdinalIgnoreCase))
            throw AppException.Unauthorized("Invalid or expired refresh token.");

        var presentedHash = HashRefreshToken(request.RefreshToken);
        var user = await _uow.Users.FirstOrDefaultAsync(
            u => (u.RefreshTokenHash == presentedHash
                    || u.RefreshToken == request.RefreshToken)
                 && u.RefreshTokenExpiry > DateTime.UtcNow
                 && u.IsActive, ct);

        if (user is null)
            throw AppException.Unauthorized("Invalid or expired refresh token.");

        var policy = await SecurityPolicyAsync(ct);
        var accessToken = _jwt.GenerateAccessToken(user);
        var newRefresh = _jwt.GenerateRefreshToken();
        user.RefreshToken = null;
        user.RefreshTokenHash = HashRefreshToken(newRefresh);
        user.RefreshTokenExpiry = DateTime.UtcNow.AddDays(Math.Clamp(policy.SessionDays, 1, 90));
        user.RefreshTokenVersion++;
        _uow.Users.Update(user);
        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw AppException.Unauthorized(
                "Refresh token đã được sử dụng hoặc bị thu hồi.");
        }

        return ApiResponse<LoginResponse>.Ok(new LoginResponse(
            accessToken.Token,
            newRefresh,
            accessToken.ExpiresAt,
            await ToDtoAsync(user, ct)));
    }

    // Alert on known-account failures within a rolling five-minute window.
    // Rate limiting remains an independent hard safety limit.
    private async Task RecordFailureThresholdAsync(AppUser user, string? ipAddress, CancellationToken ct)
    {
        var policy = await SecurityPolicyAsync(ct);
        var threshold = Math.Clamp(policy.FailedLoginAlertThreshold, 1, 20);
        var since = DateTime.UtcNow.AddMinutes(-5);
        var failures = await _uow.OperationLogs.CountAsync(
            x => x.UserId == user.Id && x.Action == "LoginFailed" && x.CreatedAt >= since, ct);
        if (failures + 1 < threshold || await _uow.OperationLogs.AnyAsync(
                x => x.UserId == user.Id && x.Action == "LoginFailureThresholdReached" && x.CreatedAt >= since, ct))
            return;
        await _uow.OperationLogs.AddAsync(new OperationLog
        {
            UserId = user.Id, EntityId = user.Id, EntityType = "AppUser",
            Action = "LoginFailureThresholdReached", IpAddress = ipAddress,
            Details = $"Failed login threshold ({threshold}) reached in five minutes."
        }, ct);
        var admins = await _uow.Users.FindAsync(
            u => u.IsActive && u.Role == UserRole.SystemAdministrator, ct);
        foreach (var admin in admins)
            await _uow.Notifications.AddAsync(new Notification
            {
                UserId = admin.Id, TypeCode = NotificationTypeCodes.System,
                Channel = "in_app", Title = "Cảnh báo bảo mật",
                Body = $"Tài khoản {user.Username} có nhiều lần đăng nhập thất bại trong 5 phút."
            }, ct);
    }


    public async Task<ApiResponse> LogoutAsync(
        Guid userId,
        CancellationToken ct = default)
    {
        var user = await _uow.Users.GetByIdAsync(
            userId,
            ct)
            ?? throw AppException.NotFound("User");

        var nextRefreshTokenVersion =
            checked(user.RefreshTokenVersion + 1);

        var nextTokenVersion =
            checked(user.TokenVersion + 1);

        user.RefreshToken = null;
        user.RefreshTokenHash = null;
        user.RefreshTokenExpiry = null;

        user.RefreshTokenVersion = nextRefreshTokenVersion;
        user.TokenVersion = nextTokenVersion;

        _uow.Users.Update(user);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw AppException.Conflict(
                "The account session was concurrently modified. " +
                "Reload the current account state before retrying.");
        }

        return ApiResponse.Ok(
            "Logged out successfully.");
    }


    public Task<ApiResponse<UserDto>> RegisterAsync(
        RegisterRequest request,
        UserRole callerRole,
        Guid callerId,
        CancellationToken ct = default)
    {
        return _uow.ExecuteSerializableAsync(
            transactionCt => RegisterCoreAsync(
                request,
                callerRole,
                callerId,
                transactionCt),
            ct);
    }

    private async Task<ApiResponse<UserDto>> RegisterCoreAsync(
        RegisterRequest request,
        UserRole callerRole,
        Guid callerId,
        CancellationToken ct)
    {
        if (request is null)
            throw AppException.BadRequest("Request is required.");

        if (!UserRoleParsing.TryParse(request.Role, out var role))
            throw AppException.BadRequest(
                "Role phải là FarmAdministrator | FarmManager | FarmStaff.");

        if (role == UserRole.SystemAdministrator)
            throw AppException.BadRequest(
                "Không thể đăng ký System Administrator qua API.");

        // WF-01 account creation authorization.
        // System Administrators create Farm Administrators only.
        // Farm Administrators create Managers and Staff only.
        var allowed = callerRole switch
        {
            UserRole.SystemAdministrator =>
                role == UserRole.FarmAdministrator,

            UserRole.FarmAdministrator =>
                role is UserRole.FarmManager or UserRole.FarmStaff,

            _ => false
        };

        if (!allowed)
        {
            throw AppException.Forbidden(
                "You are not authorized to create accounts with this role.");
        }

        // Verify the authenticated account against the current database state.
        if (callerId == Guid.Empty)
        {
            throw AppException.Forbidden(
                "A valid account creation actor is required.");
        }

        var caller = await _uow.Users.GetByIdAsync(callerId, ct);

        if (caller is null
            || !caller.IsActive
            || caller.Role != callerRole)
        {
            throw AppException.Forbidden(
                "The account creation actor is invalid or inactive.");
        }

        PasswordPolicy.ValidateReplacement(request.Password);

        // Validate account identifiers after caller authorization.
var identityGuard = new AccountIdentityGuard(_uow);

var username =
    AccountIdentityGuard.NormalizeUsername(
        request.Username);

var email =
    AccountIdentityGuard.NormalizeEmail(
        request.Email);

await identityGuard.RequireAvailableIdentifierAsync(
    username,
    excludedUserId: null,
    ct: ct);

await identityGuard.RequireAvailableIdentifierAsync(
    email,
    excludedUserId: null,
    ct: ct);


        // WF-01 ownership and assignment validation.
        var ownershipGuard = new FarmOwnershipGuard(_uow);

        FarmingArea? area = null;
        List<FarmingArea> managerAreas = [];
        Guid? owningFarmAdministratorId = null;

        if (role == UserRole.FarmAdministrator)
        {
            // Farm Administrators are created before farming areas exist.
            // They create and own their areas after signing in.
            if (request.FarmingAreaId.HasValue
                || request.FarmingAreaIds is { Count: > 0 }
                || request.ManagerUserId.HasValue)
            {
                throw AppException.BadRequest(
                    "FarmAdministrator accounts must be created "
                    + "without area or manager assignments.");
            }
        }
        else if (role == UserRole.FarmManager)
        {
            // Preserve compatibility with both single-area and
            // multiple-area registration requests.
            var areaIds = (request.FarmingAreaIds ?? Array.Empty<Guid>())
                .Concat(request.FarmingAreaId is Guid legacyAreaId
                    ? new[] { legacyAreaId }
                    : Array.Empty<Guid>())
                .Distinct()
                .ToArray();

            if (areaIds.Length == 0
                || areaIds.Any(id => id == Guid.Empty))
            {
                throw AppException.BadRequest(
                    "At least one valid farming area is required "
                    + "for a FarmManager.");
            }

            if (request.ManagerUserId.HasValue)
            {
                throw AppException.BadRequest(
                    "FarmManager accounts cannot have a ManagerUserId.");
            }

            // Every requested area must belong to the caller.
            await ownershipGuard.RequireOwnedAreasAsync(
                callerId,
                areaIds,
                ct);

            managerAreas = (await _uow.FarmingAreas.FindAsync(
                item => areaIds.Contains(item.Id),
                ct)).ToList();

            if (managerAreas.Count != areaIds.Length)
            {
                throw AppException.BadRequest(
                    "One or more farming areas do not exist.");
            }

            // Ownership is determined by the authenticated Farm Administrator.
            owningFarmAdministratorId = callerId;
        }
        else if (role == UserRole.FarmStaff)
        {
            // A FarmStaff account must have exactly one farming area.
            if (!request.FarmingAreaId.HasValue
                || request.FarmingAreaId.Value == Guid.Empty)
            {
                throw AppException.BadRequest(
                    "FarmingAreaId is required for FarmStaff.");
            }

            if (request.FarmingAreaIds is { Count: > 0 })
            {
                throw AppException.BadRequest(
                    "FarmStaff must be assigned to exactly one farming area.");
            }

            // A FarmStaff account must have one responsible Manager.
            if (!request.ManagerUserId.HasValue
                || request.ManagerUserId.Value == Guid.Empty)
            {
                throw AppException.BadRequest(
                    "ManagerUserId is required for FarmStaff.");
            }

            var farmingAreaId = request.FarmingAreaId.Value;
            var managerUserId = request.ManagerUserId.Value;

            // The selected area must belong to the caller.
            await ownershipGuard.RequireOwnedAreasAsync(
                callerId,
                new[] { farmingAreaId },
                ct);

            // The Manager must be active, belong to the same
            // Farm Administrator, and manage the selected area.
            await ownershipGuard.RequireOwnedManagerForAreaAsync(
                callerId,
                managerUserId,
                farmingAreaId,
                ct);

            area = await _uow.FarmingAreas.GetByIdAsync(
                farmingAreaId,
                ct)
                ?? throw AppException.NotFound("FarmingArea");

            owningFarmAdministratorId = callerId;
        }
        else
        {
            throw AppException.Forbidden(
                "The requested account role is not supported.");
        }

        var userCode = await NextUserCodeAsync(role, ct);

        var user = new AppUser
        {
            Username = username,
            Email = email,
            FullName = request.FullName,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(
                request.Password),
            Role = role,
            UserCode = userCode,
            OwningFarmAdministratorId =
                owningFarmAdministratorId
        };

        await _uow.Users.AddAsync(user, ct);
        if (role == UserRole.FarmManager)
        {
            foreach (var managerArea in managerAreas)
            {
                await _uow.FarmManagerAssignments.AddAsync(new FarmManagerAssignment
                {
                    ManagerUserId = user.Id,
                    Manager = user,
                    FarmingAreaId = managerArea.Id,
                    FarmingArea = managerArea,
                    AssignedByUserId = callerId
                }, ct);
            }
        }
        else if (role == UserRole.FarmStaff && area is not null && request.ManagerUserId.HasValue)
        {
            await _uow.FarmStaffAssignments.AddAsync(new FarmStaffAssignment
            {
                StaffUserId = user.Id,
                Staff = user,
                ManagerUserId = request.ManagerUserId.Value,
                FarmingAreaId = area.Id,
                FarmingArea = area,
                AssignedByUserId = callerId
            }, ct);
        }

        if (role == UserRole.FarmManager)
            await ConfigAudit.WriteAsync(
                _uow,
                callerId,
                "AssignManagerFarmingAreas",
                "AppUser",
                user.Id,
                JsonSerializer.Serialize(new
                {
                    FarmingAreaIds = managerAreas.Select(item => item.Id),
                    AssignedAt = DateTime.UtcNow
                }),
                ct);
        await _uow.SaveChangesAsync(ct);
        var dto = await ToDtoAsync(user, ct);
        return ApiResponse<UserDto>.Ok(dto, "User registered successfully.");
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


    public async Task<ApiResponse> ChangePasswordAsync(
        Guid userId,
        ChangePasswordRequest request,
        CancellationToken ct = default)
    {
        var user = await _uow.Users.GetByIdAsync(
            userId,
            ct)
            ?? throw AppException.NotFound("User");

        PasswordPolicy.ValidateReplacement(request.NewPassword);
        if (string.IsNullOrEmpty(request.CurrentPassword) ||
            !BCrypt.Net.BCrypt.Verify(
                request.CurrentPassword,
                user.PasswordHash))
        {
            throw AppException.BadRequest(
                "Current password is incorrect.");
        }

        if (BCrypt.Net.BCrypt.Verify(request.NewPassword, user.PasswordHash))
            throw AppException.BadRequest("Choose a password different from the current password.");

        var nextRefreshTokenVersion =
            checked(user.RefreshTokenVersion + 1);

        var nextTokenVersion =
            checked(user.TokenVersion + 1);

        var passwordHash =
            BCrypt.Net.BCrypt.HashPassword(
                request.NewPassword);

        user.PasswordHash = passwordHash;

        user.RefreshToken = null;
        user.RefreshTokenHash = null;
        user.RefreshTokenExpiry = null;

        user.RefreshTokenVersion = nextRefreshTokenVersion;
        user.TokenVersion = nextTokenVersion;

        user.UpdatedAt = DateTime.UtcNow;

        _uow.Users.Update(user);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw AppException.Conflict(
                "The account credentials were concurrently modified. " +
                "Reload the current account state before retrying.");
        }

        return ApiResponse.Ok(
            "Password changed successfully.");
    }


    public async Task<ApiResponse<UserDto>> GetMeAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await _uow.Users.GetByIdAsync(userId, ct)
            ?? throw AppException.NotFound("User");
        return ApiResponse<UserDto>.Ok(await ToDtoAsync(user, ct));
    }

    public Task<ApiResponse<UserDto>> UpdateProfileAsync(
    Guid userId,
    UpdateProfileRequest request,
    CancellationToken ct = default)
{
    return _uow.ExecuteSerializableAsync(
        transactionCt => UpdateProfileCoreAsync(
            userId,
            request,
            transactionCt),
        ct);
}

private async Task<ApiResponse<UserDto>> UpdateProfileCoreAsync(
    Guid userId,
    UpdateProfileRequest request,
    CancellationToken ct)
{
    if (request is null)
    {
        throw AppException.BadRequest(
            "Request is required.");
    }

    if (userId == Guid.Empty)
    {
        throw AppException.Unauthorized(
            "Authentication is required.");
    }

    var user = await _uow.Users.GetByIdAsync(userId, ct);

    if (user is null || !user.IsActive)
    {
        throw AppException.Unauthorized(
            "The account is invalid or inactive.");
    }

    if (request.AvatarUrl is not null && request.AvatarUrl != user.AvatarUrl)
        throw AppException.BadRequest("Use the profile image upload endpoint.");
    var phone = AccountIdentityGuard.NormalizePhone(request.Phone);
    // Validate the proposed email before any profile mutation.
    string? updatedEmail = null;

    if (!string.IsNullOrWhiteSpace(request.Email))
    {
        var email =
            AccountIdentityGuard.NormalizeEmail(
                request.Email);

        if (!string.Equals(
                email,
                user.Email,
                StringComparison.Ordinal))
        {
            var identityGuard =
                new AccountIdentityGuard(_uow);

            await identityGuard.RequireAvailableIdentifierAsync(
                email,
                excludedUserId: user.Id,
                ct: ct);

            updatedEmail = email;
        }
    }

    // All identifier validation has passed.
    if (updatedEmail is not null)
    {
        user.Email = updatedEmail;
    }

    if (!string.IsNullOrWhiteSpace(request.FullName))
    {
        user.FullName = request.FullName.Trim();
    }

    if (request.Phone is not null)
    {
        user.Phone = phone;
    }

    user.UpdatedAt = DateTime.UtcNow;

    _uow.Users.Update(user);

    await _uow.SaveChangesAsync(ct);

    return ApiResponse<UserDto>.Ok(
        await ToDtoAsync(user, ct),
        "Profile updated.");
}

    public async Task<ApiResponse<NotificationPreferencesDto>> GetNotificationPreferencesAsync(
        Guid userId, CancellationToken ct = default)
    {
        var user = await _uow.Users.GetByIdAsync(userId, ct)
            ?? throw AppException.NotFound("User");
        return ApiResponse<NotificationPreferencesDto>.Ok(ParsePrefs(user.NotificationPrefsJson));
    }

    public async Task<ApiResponse<NotificationPreferencesDto>> UpdateNotificationPreferencesAsync(
        Guid userId, NotificationPreferencesDto request, CancellationToken ct = default)
    {
        var user = await _uow.Users.GetByIdAsync(userId, ct)
            ?? throw AppException.NotFound("User");

        var prefs = new NotificationPreferencesDto(
            request.WarningsEnabled,
            request.TaskRemindersEnabled,
            request.SystemUpdatesEnabled,
            request.SoundEnabled,
            request.VibrationEnabled,
            request.LedIndicatorEnabled);

        user.NotificationPrefsJson = JsonSerializer.Serialize(prefs, JsonOpts);
        user.UpdatedAt = DateTime.UtcNow;
        _uow.Users.Update(user);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<NotificationPreferencesDto>.Ok(prefs, "Notification preferences updated.");
    }

    private static NotificationPreferencesDto ParsePrefs(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new NotificationPreferencesDto();

        try
        {
            return JsonSerializer.Deserialize<NotificationPreferencesDto>(json, JsonOpts)
                   ?? new NotificationPreferencesDto();
        }
        catch
        {
            return new NotificationPreferencesDto();
        }
    }

    internal static UserDto MapToDto(AppUser u) => new(
        u.Id,
        u.Username,
        u.Email,
        u.FullName,
        u.Role.ToString(),
        u.IsActive,
        u.LastLoginAt,
        u.Phone,
        u.UserCode,
        u.AvatarUrl,
        u.CreatedAt,
        null,
        // EF không Include thì collection có thể null — không được ném 500 lúc login.
        u.ManagedAreas?.Select(area => area.Id).ToList()
    );

    private async Task<UserDto> ToDtoAsync(AppUser user, CancellationToken ct)
    {
        var dto = MapToDto(user);
        if (user.Role == UserRole.FarmManager)
        {
            var areaIds = (await _uow.FarmManagerAssignments.FindAsync(
                    item => item.ManagerUserId == user.Id, ct))
                .Select(item => item.FarmingAreaId)
                .Where(id => id != Guid.Empty)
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

    internal static string HashRefreshToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

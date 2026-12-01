using CrabSenseBE.Domain.Common;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Domain.Entities;

/// <summary>Người dùng hệ thống — MOD-AUTH</summary>
public class AppUser : BaseEntity
{
    public string Username { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? Phone { get; set; }
    /// <summary>Mã tài khoản theo role: SAD/FAD/FMN/FST-00001. Hệ thống sinh, không sửa từ client.</summary>
    public string? UserCode { get; set; }
    public string? AvatarUrl { get; set; }
    /// <summary>JSON prefs cho thông báo cá nhân (Account tab).</summary>
    public string? NotificationPrefsJson { get; set; }
    public UserRole Role { get; set; } = UserRole.FarmStaff;

    /// <summary>
    /// Identifies the Farm Administrator who owns this employee account.
    /// Required for newly created FarmManager and FarmStaff accounts.
    /// Null for SystemAdministrator, FarmAdministrator, and legacy accounts
    /// without explicit ownership.
    /// Ownership must remain unchanged during area reassignment
    /// and employee role transitions.
    /// </summary>
    public Guid? OwningFarmAdministratorId { get; set; }

    /// <summary>
    /// Navigation property to the owning Farm Administrator.
    /// </summary>
    public AppUser? OwningFarmAdministrator { get; set; }

    /// <summary>Các khu/trang trại được gán cho FarmAdministrator; quan hệ nhiều-nhiều.</summary>
    public ICollection<FarmingArea> ManagedAreas { get; set; } = new List<FarmingArea>();
    public bool IsActive { get; set; } = true;
    public DateTime? LastLoginAt { get; set; }
    public string? LastLoginIp { get; set; }
    public string? LastUserAgent { get; set; }
    /// <summary>
    /// Legacy plaintext token retained only so existing sessions can rotate
    /// once after deployment. New tokens are never stored here.
    /// </summary>
    public string? RefreshToken { get; set; }
    public string? RefreshTokenHash { get; set; }
    public DateTime? RefreshTokenExpiry { get; set; }
    /// <summary>Optimistic-concurrency generation for refresh rotation/revocation.</summary>
    public int RefreshTokenVersion { get; set; }
    /// <summary>Tăng để thu hồi ngay mọi access token đã phát hành trước đó.</summary>
    public int TokenVersion { get; set; }


    /// <summary>
    /// Invalidates all existing sessions of a Staff account
    /// when its farming area or responsible Manager changes.
    ///
    /// The caller must authorize the reassignment and persist
    /// this change together with the assignment and audit record
    /// within the same transaction.
    /// </summary>
    public void InvalidateSessionsForStaffReassignment(
        DateTime changedAt)
    {
        if (Role != UserRole.FarmStaff)
        {
            throw new InvalidOperationException(
                "Staff reassignment session invalidation " +
                "requires a FarmStaff account.");
        }

        if (changedAt.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "The session invalidation timestamp must be UTC.",
                nameof(changedAt));
        }

        // Calculate both versions before mutating the account.
        // Prevent integer overflow from restoring an older
        // session generation or causing partial mutation.
        var nextRefreshTokenVersion =
            checked(RefreshTokenVersion + 1);

        var nextTokenVersion =
            checked(TokenVersion + 1);

        RefreshToken = null;
        RefreshTokenHash = null;
        RefreshTokenExpiry = null;

        RefreshTokenVersion = nextRefreshTokenVersion;
        TokenVersion = nextTokenVersion;

        UpdatedAt = changedAt;
    }


    /// <summary>
    /// Invalidates all existing sessions of a Farm Manager
    /// when their operational farming area scope changes.
    ///
    /// The caller must persist this change together with the
    /// assignment mutations and audit record in one transaction.
    /// </summary>
    public void InvalidateSessionsForManagerAreaChange(
        DateTime changedAt)
    {
        if (Role != UserRole.FarmManager)
        {
            throw new InvalidOperationException(
                "Manager area change session invalidation " +
                "requires a FarmManager account.");
        }

        if (changedAt.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "The session invalidation timestamp must be UTC.",
                nameof(changedAt));
        }

        // Calculate both security generations before mutating
        // the account to avoid partial changes on overflow.
        var nextRefreshTokenVersion =
            checked(RefreshTokenVersion + 1);

        var nextTokenVersion =
            checked(TokenVersion + 1);

        RefreshToken = null;
        RefreshTokenHash = null;
        RefreshTokenExpiry = null;

        RefreshTokenVersion = nextRefreshTokenVersion;
        TokenVersion = nextTokenVersion;

        UpdatedAt = changedAt;
    }



    // Navigation
    public ICollection<OperationLog> OperationLogs { get; set; } = new List<OperationLog>();
    public ICollection<Notification> Notifications { get; set; } = new List<Notification>();
}

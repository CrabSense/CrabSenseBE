namespace CrabSenseBE.Domain.Enums;

public enum OrderStatus
{
    Quotation,
    Confirmed,
    Packing,
    Shipping,
    Completed,
    Cancelled,
    Draft
}

public enum PaymentStatus
{
    Pending,
    Paid,
    Overdue,
    Cancelled,
    Partial
}

public enum AlertSeverity
{
    Info,
    Warning,
    Critical
}

public enum AlertStatus
{
    Active,
    Acknowledged,
    Resolved,
    InProgress,
    Recovered
}

public enum DeviceStatus
{
    Online,
    Offline,
    Maintenance,
    Error
}

/// <summary>Trạng thái hoạt động của trại / khu nuôi (FarmingArea).</summary>
public enum FarmStatus
{
    /// <summary>Đang hoạt động.</summary>
    Active = 0,
    /// <summary>Tạm ngưng.</summary>
    Suspended = 1,
    /// <summary>Ngừng hoạt động.</summary>
    Closed = 2
}

/// <summary>Chuỗi Status trên API tạo/sửa trại.</summary>
public static class FarmStatuses
{
    public const string Active = nameof(FarmStatus.Active);
    public const string Suspended = nameof(FarmStatus.Suspended);
    public const string Closed = nameof(FarmStatus.Closed);
}

public enum FrozenLotStatus
{
    Available,
    Reserved,
    Shipped,
    Expired
}

public enum FrozenStorageTransactionType
{
    Inbound,
    Outbound,
    ExpiryDisposal
}

public enum FrozenStorageTransactionStatus
{
    PendingApproval,
    Approved,
    Rejected,
    Completed,
    Cancelled
}

public enum FrozenOpeningBalanceVerificationStatus
{
    PendingReview,
    NeedsReview,
    Verified
}

public enum QrApprovalStatus
{
    Pending,
    Approved,
    Rejected
}

public enum HarvestStatus
{
    PendingApproval,
    Approved,
    Rejected,
    Planned,
    InProgress,
    Completed,
    Cancelled
}

public enum CrabStatus
{
    /// <summary>Cua đang sống bình thường.</summary>
    Alive = 0,
    /// <summary>Cua đang trong quá trình lột xác.</summary>
    Molting = 1,
    /// <summary>Cua đã chết.</summary>
    Dead = 2,
    /// <summary>Cua đang được cách ly.</summary>
    Quarantined = 3,
    /// <summary>Cua đã được thu hoạch.</summary>
    Harvested = 4,
    /// <summary>Không xác định được tình trạng/vị trí cua.</summary>
    Missing = 5,
    /// <summary>Cua đã bán — không gán lúc thu hoạch.</summary>
    Sold = 6,
    /// <summary>Trạng thái chỉ còn ở hồ sơ cũ đang chờ duyệt; ghi nhận cua chết mới chuyển thẳng sang Dead.</summary>
    PendingDeath = 7
}

/// <summary>Trạng thái Owner trên card cua — 1 trường chính.</summary>
public enum CrabCondition
{
    /// <summary>🟢 Bình thường</summary>
    Normal = 0,
    /// <summary>🟡 Sắp lột</summary>
    Premolt = 1,
    /// <summary>🔵 Đang lột</summary>
    Molting = 2,
    /// <summary>🟣 Cua mềm / cua lột</summary>
    Softshell = 3,
    /// <summary>🔴 Có vấn đề</summary>
    Problem = 4,
    /// <summary>⚫ Đã chết</summary>
    Dead = 5,
    /// <summary>⚪ Đã thu hoạch</summary>
    Harvested = 6,
    /// <summary>💰 Đã bán</summary>
    Sold = 7,
    /// <summary>🟠 Cua yếu (bỏ ăn / ít ăn nhiều ngày)</summary>
    Weak = 8
}

public enum CrabGender
{
    Unknown = 0,
    Male = 1,
    Female = 2
}

public static class CrabConditions
{
    public static CrabCondition FromMoltingAndStatus(string? moltingStage, CrabStatus status)
    {
        if (status == CrabStatus.Dead) return CrabCondition.Dead;
        if (status == CrabStatus.PendingDeath) return CrabCondition.Problem;
        if (status == CrabStatus.Sold) return CrabCondition.Sold;
        if (status == CrabStatus.Harvested) return CrabCondition.Harvested;
        if (status is CrabStatus.Quarantined or CrabStatus.Missing) return CrabCondition.Problem;
        if (status == CrabStatus.Molting) return CrabCondition.Molting;

        var stage = (moltingStage ?? "")
            .Trim()
            .ToLowerInvariant()
            .Replace("_", "", StringComparison.Ordinal)
            .Replace("-", "", StringComparison.Ordinal);
        return stage switch
        {
            "premolt" or "pre" => CrabCondition.Premolt,
            "molting" or "molt" => CrabCondition.Molting,
            "softshell" or "soft" or "postmolt" or "post" => CrabCondition.Softshell,
            _ => CrabCondition.Normal
        };
    }

    public static CrabStatus ToLifecycle(CrabCondition condition) => condition switch
    {
        CrabCondition.Dead => CrabStatus.Dead,
        CrabCondition.Sold => CrabStatus.Sold,
        CrabCondition.Harvested => CrabStatus.Harvested,
        CrabCondition.Problem => CrabStatus.Alive,
        CrabCondition.Molting => CrabStatus.Molting,
        _ => CrabStatus.Alive
    };

    // Condition updates must not resurrect terminal or missing crabs, and a
    // health problem does not terminate an ongoing molt or imply quarantine.
    public static CrabStatus ApplyCondition(CrabStatus current, CrabCondition condition)
    {
        if (current is CrabStatus.Dead or CrabStatus.PendingDeath or CrabStatus.Harvested or CrabStatus.Sold or CrabStatus.Missing or CrabStatus.Quarantined)
            return current;
        if (condition is CrabCondition.Problem or CrabCondition.Weak)
            return current == CrabStatus.Molting ? CrabStatus.Molting : CrabStatus.Alive;
        return ToLifecycle(condition);
    }

    public static string ToApi(CrabCondition condition) => condition switch
    {
        CrabCondition.Premolt => "premolt",
        CrabCondition.Molting => "molting",
        CrabCondition.Softshell => "softshell",
        CrabCondition.Problem => "problem",
        CrabCondition.Dead => "dead",
        CrabCondition.Harvested => "harvested",
        CrabCondition.Sold => "sold",
        CrabCondition.Weak => "weak",
        _ => "normal"
    };

    public static CrabCondition Parse(string? raw, CrabCondition fallback = CrabCondition.Normal)
    {
        var key = (raw ?? "").Trim().ToLowerInvariant()
            .Replace("_", "", StringComparison.Ordinal)
            .Replace("-", "", StringComparison.Ordinal);
        return key switch
        {
            "normal" or "binhthuong" or "hard" or "hardshell" => CrabCondition.Normal,
            "premolt" or "pre" or "saplot" => CrabCondition.Premolt,
            "molting" or "molt" or "danglot" => CrabCondition.Molting,
            "softshell" or "soft" or "postmolt" or "post" or "cualotmem" => CrabCondition.Softshell,
            "problem" or "alert" or "quarantined" or "missing" or "covande" => CrabCondition.Problem,
            "dead" or "deceased" or "chet" => CrabCondition.Dead,
            "harvested" or "harvest" or "dathuhoach" => CrabCondition.Harvested,
            "sold" or "daban" => CrabCondition.Sold,
            "weak" or "yeu" or "cua yeu" or "coi" => CrabCondition.Weak,
            _ => fallback
        };
    }

    public static CrabGender ParseGender(string? raw)
    {
        var key = (raw ?? "").Trim().ToLowerInvariant();
        return key switch
        {
            "male" or "m" or "duc" or "đực" => CrabGender.Male,
            "female" or "f" or "cai" or "cái" => CrabGender.Female,
            _ => CrabGender.Unknown
        };
    }
}

/// <summary>
/// Nguyên nhân cua chết.
/// Dùng cho báo cáo tỷ lệ sống và phân tích nguyên nhân tử vong.
/// Nhận cả chuỗi ("Unknown") lẫn số (0) từ JSON — mobile gửi chuỗi.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum MortalityCause
{
    /// <summary>Chưa xác định được nguyên nhân.</summary>
    Unknown = 0,

    /// <summary>Bệnh.</summary>
    Disease=1,
    /// <summary>Chất lượng nước.</summary>
    WaterQuality=2,

    /// <summary>Ăn thịt lẫn nhau.</summary>
    Cannibalism=3,

    /// <summary>Vấn đề về nhiệt độ.</summary>
    Temperature=4,

    /// <summary>Vấn đề liên quan đến cho ăn.</summary>
    Feeding=5,

    /// <summary>Chết do quá trình bắt, vận chuyển hoặc xử lý.</summary>
    Handling=6,


    /// <summary>Nguyên nhân khác.</summary>
    Other=7
}

/// <summary>Allowed Box.Status values for farming tracking.</summary>
public static class BoxStatuses
{
    public const string Empty = "empty";
    public const string Active = "active";
    public const string Molting = "molting";
    public const string Quarantine = "quarantine";
    public const string Maintenance = "maintenance";
    public const string Harvested = "harvested";
    /// <summary>Theo dõi — hộp cần chú ý nhưng chưa tới mức cảnh báo (amber trên bản đồ).</summary>
    public const string Watch = "watch";

    public static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase)
    {
        Empty, Active, Molting, Quarantine, Maintenance, Harvested, Watch
    };

    public static bool IsValid(string? status) =>
        !string.IsNullOrWhiteSpace(status) && All.Contains(status.Trim());

    public static string Normalize(string status) => status.Trim().ToLowerInvariant();
}


public enum HarvestAssignmentStatus
{
    Assigned,
    InProgress,
    Completed,
    Cancelled,
    PendingReview,
    Expired,
    PartiallyCompleted
}

public enum HarvestAssignmentLineStatus
{
    Assigned,
    Eligible,
    InProgress,
    Harvested,

    // Staff đã kiểm tra nhưng cua chưa đạt; cua tiếp tục được nuôi.
    // Lần kiểm tra tiếp theo sẽ nằm trong Assignment mới.
    Deferred,
    Died,

    // Giữ lại cho trường hợp không đủ điều kiện hoặc các luồng hiện hữu.
    Ineligible,
    Skipped,
    Cancelled,
    Expired
}

public enum HarvestReviewStatus
{
    NotSubmitted,
    Pending,
    ChangesRequested,
    Approved,
    Rejected
}

/// Harvested → tạo HarvestLine, ghi CrabHarvestHistory, chuyển cua sang Harvested.
///ContinueRaising → dòng Assignment thành Deferred; không tạo Harvest Line hay lịch sử thu hoạch thành công.
[System.Text.Json.Serialization.JsonConverter(
    typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum HarvestAssignmentOutcome
{
    Harvested,
    ContinueRaising,
    Died
}


// 2026-12-01 10:03 (+07): trạng thái việc kiểm tra hộp.
public enum BoxInspectionStatus
{
    Assigned,
    Completed,
    Cancelled
}

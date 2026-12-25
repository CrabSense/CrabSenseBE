using CrabSenseBE.Domain.Common;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Domain.Entities;

/// <summary>Khu nuôi. Farm Administrator quản lý khu qua FarmingAreaAdministrators.</summary>
public class FarmingArea : BaseEntity
{
    public const decimal MinLengthMeters = 2.5m;
    public const decimal MaxLengthMeters = 25m;
    public const decimal MinWidthMeters = 2m;
    public const decimal MaxWidthMeters = 12m;
    public const decimal MinHeightMeters = 2.5m;
    public const decimal MaxHeightMeters = 5m;

    /// <summary>Mã khu hệ thống: AREA-A01, AREA-A02… Không sửa từ client.</summary>
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;
    /// <summary>Vị trí trong cơ sở (vd. Nhà nuôi số 1 - Tầng 1).</summary>
    public string? Location { get; set; }
    /// <summary>Địa chỉ chi tiết nhập tay, giữ nguyên địa chỉ cũ nếu chưa chọn đơn vị hành chính.</summary>
    public string Address { get; set; } = string.Empty;
    public string? CommuneCode { get; set; }
    public string? Region { get; set; }
    // Null for legacy areas with no measured footprint.
    public decimal? LengthMeters { get; set; }
    public decimal? WidthMeters { get; set; }
    public decimal? HeightMeters { get; set; }
    /// <summary>Diện tích khu (m²).</summary>
    public decimal? AreaSquareMeters { get; set; }
    public DateTime? EstablishedAt { get; set; }
    public string? Description { get; set; }
    public string? AvatarUrl { get; set; }
    public FarmStatus Status { get; set; } = FarmStatus.Active;
    /// <summary>Đồng bộ từ Status == Active.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Ảnh bản đồ (Maps nhìn từ trên) của trại — dùng làm nền "Bản đồ trại". Null = FE dùng ảnh mặc định.</summary>
    public string? MapImageUrl { get; set; }
    /// <summary>Khung khu trên ảnh bản đồ, tỉ lệ 0–1 theo chiều rộng/cao ảnh. Null = FE tự neo.</summary>
    public decimal? MapX1 { get; set; }
    public decimal? MapY1 { get; set; }
    public decimal? MapX2 { get; set; }
    public decimal? MapY2 { get; set; }

    /// <summary>Vĩ độ GPS (WGS84). Null = chưa ghim bản đồ.</summary>
    public double? Latitude { get; set; }
    /// <summary>Kinh độ GPS (WGS84). Null = chưa ghim bản đồ.</summary>
    public double? Longitude { get; set; }

    // Navigation
    /// <summary>Farm Administrator duy nhất của khu này.</summary>
    public ICollection<AppUser> Administrators { get; set; } = new List<AppUser>();
    public ICollection<FarmingRow> Rows { get; set; } = new List<FarmingRow>();
    public ICollection<WaterSystem> WaterSystems { get; set; } = new List<WaterSystem>();
}

/// <summary>Dãy nuôi — thuộc Khu. Chứa hộp; sức chứa = số hộp tối đa.</summary>
public class FarmingRow : BaseEntity
{
    public Guid FarmingAreaId { get; set; }
    /// <summary>Mã dãy hệ thống: DAY-A01, DAY-A02… Không sửa từ client.</summary>
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    /// <summary>Vị trí trong khu (vd. Bên trái, Dãy số 01).</summary>
    public string? Location { get; set; }
    public string? Description { get; set; }
    /// <summary>Dãy cũ chưa khai báo khung giữ nguyên sức chứa, 0 là không giới hạn.</summary>
    public int Capacity { get; set; }
    public int? TierCount { get; set; }
    public int? ColumnCount { get; set; }
    /// <summary>Thứ tự hiển thị trong khu. 0 = theo mã.</summary>
    public int SortOrder { get; set; }
    public FarmStatus Status { get; set; } = FarmStatus.Active;
    public bool IsActive { get; set; } = true;

    /// <summary>Tâm dãy trên ảnh bản đồ trại, tỉ lệ 0–1. Null = chưa đặt vị trí.</summary>
    public decimal? MapX { get; set; }
    public decimal? MapY { get; set; }

    // Navigation
    public FarmingArea? FarmingArea { get; set; }
    public ICollection<Box> Boxes { get; set; } = new List<Box>();
}

/// <summary>Hộp/Khay nuôi cua — MOD-FARM</summary>
public class Box : BaseEntity
{
    // Viewed from the front of the rack, (1,1) is the lower left bay.
    public int? TierNumber { get; set; }
    public int? ColumnNumber { get; set; }

    // PostgreSQL increments on every update; never supplied by API clients.
    public long ConcurrencyVersion { get; set; }
    public Guid FarmingRowId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string? Status { get; set; }
    public bool IsOccupied { get; set; } = false;
    public Guid? StockingHoldId { get; set; }
    public Guid? StockingHoldStaffId { get; set; }
    public Guid? StockingHoldAssignmentId { get; set; }
    public DateTime? StockingHoldExpiresAt { get; set; }

    /// <summary>Tâm hộp trên ảnh bản đồ trại, tỉ lệ 0–1. Null = chưa đặt vị trí.</summary>
    public decimal? MapX { get; set; }
    public decimal? MapY { get; set; }

    // Navigation
    public FarmingRow? FarmingRow { get; set; }
    public ICollection<Crab> Crabs { get; set; } = new List<Crab>();
}

/// <summary>Cá thể cua — snapshot hiện tại. Lịch sử nằm bảng riêng.</summary>
public class Crab : BaseEntity
{
    // PostgreSQL increments on every update; never supplied by API clients.
    public long ConcurrencyVersion { get; set; }
    public Guid? BoxId { get; set; }
    /// <summary>Box selected during registration, before stocking approval.</summary>
    public Guid? PlannedStockingBoxId { get; set; }
    public Guid CrabLotId { get; set; }

    /// <summary>Original stocking task, when the registration was created under WF-01.</summary>
    public Guid? InitialStockingAssignmentId { get; set; }
    public CrabLotStockingAssignment? InitialStockingAssignment { get; set; }

    /// <summary>Mã cua hệ thống: CRAB-0001… Không sửa từ client.</summary>
    public string Code { get; set; } = string.Empty;
    /// <summary>Tem QR: QR-CRAB-0001.</summary>
    public string? QrCode { get; set; }
    /// <summary>Alias hiển thị — mặc định = Code.</summary>
    public string? Tag { get; set; }
    /// <summary>Loại cua, vd. Cua biển.</summary>
    public string? CrabType { get; set; }
    public CrabGender Gender { get; set; } = CrabGender.Unknown;

    /// <summary>Trọng lượng hiện tại (g). Ban đầu copy sang InitialWeightGram.</summary>
    public decimal? WeightGram { get; set; }
    public decimal? InitialWeightGram { get; set; }
    /// <summary>Bề rộng mai (mm).</summary>
    public decimal? CarapaceWidthMm { get; set; }
    /// <summary>Bề ngang mai (mm).</summary>
    public decimal? CarapaceLengthMm { get; set; }
    /// <summary>Tình trạng lúc thả, vd. Khỏe mạnh.</summary>
    public string? InitialCondition { get; set; }
    public string? Notes { get; set; }

    /// <summary>
/// Gender recorded during canonical stocking registration,
/// including explicitly authorized registration corrections.
/// </summary>
public CrabGender? InitialGender { get; set; }

/// <summary>
/// Crab type recorded during canonical stocking registration.
/// Independent from subsequent operational profile updates.
/// </summary>
public string? InitialCrabType { get; set; }

/// <summary>
/// Notes associated with the initial stocking registration.
/// Independent from current operational notes.
/// </summary>
public string? InitialRegistrationNotes { get; set; }

/// <summary>
/// Identifies the original physical box allocation created
/// during canonical stocking registration.
///
/// Subsequent transfers must not replace this reference.
/// </summary>
public Guid? InitialBoxAllocationId { get; set; }

/// <summary>
/// Identifies the original measurement record created
/// during canonical stocking registration.
/// </summary>
public Guid? InitialWeightHistoryId { get; set; }

/// <summary>
/// Identifies the version of the canonical initial
/// registration data contract.
///
/// Null indicates that the historical registration source
/// has not been verified under this contract.
/// </summary>
public int? InitialRegistrationDataVersion { get; set; }

    public DateTime StockedAt { get; set; }
    public string MoltingStage { get; set; } = string.Empty;
    public DateTime? MoltedAt { get; set; }
    /// <summary>Mốc chu kỳ từ luồng AI cũ. Hạn xác nhận hiện lấy theo thời điểm tạo cảnh báo.</summary>
    public DateTime? MoltingStartedAt { get; set; }
    public CrabStatus Status { get; set; } = CrabStatus.Alive;
    /// <summary>Trạng thái Owner: Normal / Premolt / Molting / Softshell / Problem / Dead / Harvested.</summary>
    public CrabCondition Condition { get; set; } = CrabCondition.Normal;

    /// <summary>Snapshot AI mới nhất — lịch sử ở CrabAiAnalyses.</summary>
    public string? AiPrediction { get; set; }
    public decimal? AiConfidence { get; set; }

    /// <summary>JSON array of public S3 (or media) image URLs. Default [].</summary>
    public string ImageUrlsJson { get; set; } = "[]";

    // Navigation
    public Box? Box { get; set; }
    public CrabLot? CrabLot { get; set; }
    public ICollection<CrabBoxAllocation> BoxAllocations { get; set; }
        = new List<CrabBoxAllocation>();
    public ICollection<MoltingRecord> MoltingRecords { get; set; }
        = new List<MoltingRecord>();
    public ICollection<CrabMortalityRecord> MortalityRecords { get; set; }
        = new List<CrabMortalityRecord>();
    public ICollection<CrabStatusHistory> StatusHistories { get; set; }
        = new List<CrabStatusHistory>();
    public ICollection<CrabWeightHistory> WeightHistories { get; set; }
        = new List<CrabWeightHistory>();
    public ICollection<CrabAiAnalysis> AiAnalyses { get; set; }
        = new List<CrabAiAnalysis>();
    public ICollection<CrabHarvestHistory> HarvestHistories { get; set; }
        = new List<CrabHarvestHistory>();
}

/// <summary>Lô cua — phiếu nhập hàng. Cá thể cua gắn CrabLotId, theo dõi riêng.</summary>
public class CrabLot : BaseEntity
{
    /// <summary>LOT-20260905-001 — hệ thống tự cấp.</summary>
    public string LotCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public DateTime ImportDate { get; set; }
    /// <summary>Số con khai báo lúc nhập (không ghi đè bằng số cua đã thả).</summary>
    public int Quantity { get; set; }
    public string? SupplierName { get; set; }

    public decimal? TotalWeightKg { get; set; }
    public decimal? AverageWeightGram { get; set; }
    public decimal? WeightMinGram { get; set; }
    public decimal? WeightMaxGram { get; set; }

    public decimal? UnitPriceVndPerKg { get; set; }
    public decimal? CrabCostVnd { get; set; }
    public decimal? ShippingCostVnd { get; set; }
    public decimal? OtherCostVnd { get; set; }
    public decimal? TotalCostVnd { get; set; }

    /// <summary>Good | Average | Problem</summary>
    public string Condition { get; set; } = "Good";
    /// <summary>
    /// WF-01 inbound and stocking workflow status.
    /// Independent from farming lifecycle closure.
    /// </summary>
    public string Status { get; set; } = CrabLotStatuses.Pending;
    public int DeadOnArrival { get; set; }
    public string? TransportationMethod { get; set; }
    public string? OtherTransportationMethod { get; set; }
    public string? Notes { get; set; }
    /// <summary>JSON array URL ảnh lô nhập (Google Drive).</summary>
    public string ImageUrlsJson { get; set; } = "[]";

    /// <summary>
    /// UTC timestamp recorded when authorized stocking
    /// actually begins.
    /// Independent from ImportDate and ClosedAt.
    /// </summary>
    public DateTime? StockedAt { get; set; }

    /// <summary>
    /// Timestamp of farming lifecycle closure.
    /// Closing a lot does not automatically complete
    /// the inbound and stocking workflow.
    /// </summary>
    public DateTime? ClosedAt { get; set; }
    public uint ConcurrencyVersion { get; set; }

    /// <summary>Số cua còn sống chưa từng lột tại thời điểm kết thúc lô.</summary>
    public int? UnmoltedCountAtClose { get; set; }

    /// <summary>Tổng số cua thực tế đã đăng ký vào lô tại thời điểm đóng.</summary>
    public int? RegisteredCountAtClose { get; set; }

    /// <summary>Số cua thuộc nhóm trạng thái sống tại thời điểm đóng.</summary>
    public int? AliveCountAtClose { get; set; }

    /// <summary>Số cua từng lột thành công; đây là chỉ số sự kiện và có thể giao với nhóm vòng đời.</summary>
    public int? MoltedCountAtClose { get; set; }

    /// <summary>Số cua thuộc nhóm trạng thái đã thu hoạch hoặc đã bán tại thời điểm đóng.</summary>
    public int? HarvestedCountAtClose { get; set; }

    /// <summary>Số cua thuộc trạng thái chết tại thời điểm đóng.</summary>
    public int? DeadCountAtClose { get; set; }

    /// <summary>Số cua thất lạc tại thời điểm đóng lô; null nếu snapshot cũ không xác định.</summary>
    public int? MissingCountAtClose { get; set; }

    /// <summary>Số cua dự kiến chưa được thả, sau khi trừ cua chết khi nhập.</summary>
    public int? UnstockedCountAtClose { get; set; }

    /// <summary>Phương án xử lý cua chưa lột khi kết thúc lô.</summary>
    public string? CloseDisposition { get; set; }

    public ICollection<Crab> Crabs { get; set; } = new List<Crab>();
    public ICollection<CrabLotArea> Areas { get; set; } = new List<CrabLotArea>();
}

/// <summary>Lô cua có thể được phân bổ vào nhiều khu.</summary>
public class CrabLotArea : BaseEntity
{
    public Guid CrabLotId { get; set; }
    public CrabLot? CrabLot { get; set; }
    public Guid FarmingAreaId { get; set; }
    /// <summary>Declared allocation plan; null for historical links without a plan.</summary>
    public int? PlannedQuantity { get; set; }
    public FarmingArea? FarmingArea { get; set; }
}

/// <summary>
/// Crab Lot lịch sử chưa thể xác định khu từ dữ liệu hộp đáng tin cậy.
/// Quản trị viên phải rà soát và xử lý thủ công; migration không suy đoán khu.
/// </summary>
public class CrabLotAreaReviewItem : BaseEntity
{
    public Guid CrabLotId { get; set; }
    public CrabLot? CrabLot { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime? ResolvedAt { get; set; }
    public string? ResolutionNotes { get; set; }
}

/// <summary>Nhật ký vận hành — MOD-FARM</summary>
public class OperationLog : BaseEntity
{
    public Guid UserId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? EntityType { get; set; }
    public Guid? EntityId { get; set; }
    public string? Details { get; set; }
    public string? IpAddress { get; set; }

    // Navigation
    public AppUser? User { get; set; }
}

/// <summary>
/// Ghi nhận số lượng cua chết.
/// Dùng để tính tỷ lệ sống/chết theo:
/// - Đợt nuôi
/// - Khu
/// - Dãy
/// - Box
/// - Thời gian
/// - Nguyên nhân
/// </summary>
public class CrabMortalityRecord : BaseEntity
{
    /// <summary>
    /// Cá thể cua chết.
    /// Mỗi CrabId tương ứng với một con cua.
    /// </summary>
    public Guid CrabId { get; set; }

    /// <summary>
    /// Thời điểm ghi nhận cua chết.
    /// </summary>
    public DateTime MortalityDate { get; set; }

    /// <summary>
    /// Nguyên nhân cua chết.
    /// </summary>
    public MortalityCause Cause { get; set; } = MortalityCause.Unknown;

    /// <summary>
    /// Ghi chú.
    /// </summary>
    public string? Notes { get; set; }

    /// <summary>
    /// Người ghi nhận.
    /// </summary>
    public Guid RecordedBy { get; set; }

    // ── Snapshot tại thời điểm chết (bất biến, không phụ thuộc dữ liệu Crabs) ──

    /// <summary>Trọng lượng lúc chết (g).</summary>
    public decimal? WeightGram { get; set; }

    /// <summary>Bề rộng mai lúc chết (mm).</summary>
    public decimal? CarapaceWidthMm { get; set; }

    /// <summary>Bề ngang mai lúc chết (mm).</summary>
    public decimal? CarapaceLengthMm { get; set; }

    /// <summary>Hộp chứa cua lúc chết — giữ lại vì cua bị gỡ khỏi hộp sau khi chết.</summary>
    public Guid? BoxId { get; set; }

    /// <summary>
    /// Ghi nhận mới được xác nhận ngay; Pending/Rejected chỉ còn dùng để xử lý hồ sơ chờ duyệt cũ.
    /// Bản ghi cũ không có cột này được coi là Confirmed.
    /// </summary>
    public string ConfirmationStatus { get; set; } = "Confirmed";

    public Guid? ConfirmedBy { get; set; }

    public DateTime? ConfirmedAt { get; set; }

    // Navigation
    public Crab? Crab { get; set; }

    public AppUser? Recorder { get; set; }

    /// <summary>Hộp lúc chết (snapshot BoxId) — chỉ để đọc lại khu/dãy.</summary>
    public Box? Box { get; set; }
}

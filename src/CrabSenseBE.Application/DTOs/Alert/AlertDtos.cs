namespace CrabSenseBE.Application.DTOs.Alert;

// --- Ngưỡng cảnh báo ---
public record AlertThresholdDto(
    Guid Id, string SensorType, decimal MinValue, decimal MaxValue, string Severity, bool IsActive,
    Guid? FarmingAreaId = null, Guid? WaterSystemId = null);

public record CreateAlertThresholdRequest(
    string SensorType, decimal MinValue, decimal MaxValue, string Severity = "Warning",
    Guid? FarmingAreaId = null, Guid? WaterSystemId = null);

public record UpdateAlertThresholdRequest(
    decimal MinValue, decimal MaxValue, string Severity, bool IsActive);

// --- Cảnh báo (enriched for Mobile Alerts Command Center) ---
public record AlertDto(
    Guid Id,
    Guid? SensorId,
    string Message,
    string Severity,
    string Status,
    decimal? TriggerValue,
    DateTime CreatedAt,
    DateTime? AcknowledgedAt,
    string Title,
    string Category,
    string? SensorCode,
    string? SensorType,
    string? Unit,
    Guid? FarmingAreaId,
    string? FarmingAreaName,
    string? LocationLabel,
    decimal? ThresholdMin,
    decimal? ThresholdMax,
    int PriorityScore,
    string PriorityExplanation,
    string SlaLabel,
    string? AiRecommendation,
    int? AiConfidence,
    Guid? AcknowledgedBy,
    string? Description = null,
    string? SourceLabel = null,
    string? Kind = null,
    string? DeviceCode = null,
    string? AreaCode = null,
    DateTime? ProcessingStartedAt = null,
    DateTime? ResolvedAt = null,
    string? ResolutionReason = null,
    string? ResolutionAction = null,
    string? ResolutionNote = null,
    int OccurrenceCount = 1,
    DateTime? LastOccurredAt = null,
    string? IncidentId = null,
    string? EvidenceImageUrl = null, string? IncidentType = null,
    bool RequiresSourceVerification = false, bool CanAcknowledge = false)
{
    public AlertSourceInfo? Source { get; init; }
}

// Only a source verified in the incident's own area may be a navigation target.
public sealed record AlertSourceInfo(
    string SourceKind, Guid? SourceId, string? BoardRole, bool? StationLinked,
    string? SourceStatus, string? SourceReasonCode, DateTime? LastSeenAt,
    string? VerificationReason, string? AcknowledgeBlockedReason, string? NavigationTarget);

public record AcknowledgeAlertRequest(Guid? UserId);

public record ResolveAlertRequest(
    string? Reason = null,
    string? Action = null,
    string? Note = null,
    bool? DeviceRecovered = null,
    Guid? UserId = null);

public record StartProcessingRequest(Guid? UserId = null);

public record AlertUnreadCountDto(int Count, int UnreadCount)
{
    public int OpenCount { get; init; } = Count;
}

public sealed class AlertWindow
{
    public int? Page { get; set; }
    public int? PageSize { get; set; }
    public DateTimeOffset? From { get; set; }
    public DateTimeOffset? To { get; set; }
    public bool OldestFirst { get; set; }
    public string? SourceKind { get; set; }
    public string? IncidentStatus { get; set; }
    public Guid? RowId { get; set; }
    public bool OperationalOnly { get; set; }
    public bool Requested => Page.HasValue || PageSize.HasValue || From.HasValue || To.HasValue || OldestFirst
        || SourceKind != null || IncidentStatus != null || RowId.HasValue || OperationalOnly;
}

// --- Thông báo ---
public record NotificationDto(
    Guid Id, Guid UserId, Guid? AlertId, string Title, string Body,
    string Channel, bool IsRead, DateTime CreatedAt, string? TypeCode = null,
    string? EvidenceImageUrl = null, string? TargetType = null,
    Guid? TargetId = null, Guid? TargetAreaId = null, DateTime? MoltingReviewExpiresAt = null)
{
    public string? AreaCode { get; init; }
    public string? SourceLabel { get; init; }
    public string? Severity { get; init; }
    public string? AlertStatus { get; init; }
    public bool? RequiresSourceVerification { get; init; }
    public bool? CanNavigate { get; init; }
}

// Preserve the existing data array for clients of /notifications/me.
public sealed class NotificationPageResponse : Common.ApiResponse<IEnumerable<NotificationDto>>
{
    public int UnreadCount { get; init; }
    public bool HasMore { get; init; }
    public int Page { get; init; }
}

public record RejectMoltingNotificationRequest(Guid CrabId);
public record ConfirmMoltingNotificationRequest(Guid CrabId, string Condition);

// --- Quy tắc thông báo (admin) ---
public record NotificationRuleDto(
    Guid Id,
    string TypeCode,
    string DisplayName,
    bool IsEnabled,
    string? MinSeverity,
    string RecipientRoles,
    bool ScopeByArea,
    string ChannelCodes,
    string? TitleTemplate,
    string? BodyTemplate,
    Guid? FarmingAreaId = null);

public record UpdateNotificationRuleRequest(
    bool? IsEnabled = null,
    string? DisplayName = null,
    string? MinSeverity = null,
    string? RecipientRoles = null,
    bool? ScopeByArea = null,
    string? ChannelCodes = null,
    string? TitleTemplate = null,
    string? BodyTemplate = null,
    Guid? FarmingAreaId = null);

public record NotificationRulePreviewDto(string Title, string Body);

public record NotificationDeliveryDto(
    Guid Id,
    Guid NotificationId,
    string ChannelCode,
    string? Recipient,
    string Status,
    DateTime? SentAt,
    string? ErrorMessage,
    DateTime CreatedAt);

public record NotificationChannelDto(
    Guid Id, string ChannelCode, string DisplayName, bool IsEnabled, string? ConfigJson);

public record CreateNotificationChannelRequest(
    string ChannelCode, string DisplayName, bool IsEnabled = false, string? ConfigJson = null);

public record UpdateNotificationChannelRequest(
    bool IsEnabled, string? ConfigJson = null, string? DisplayName = null);

public record TestNotificationChannelRequest(string? Title = null, string? Body = null);

public record RegisterPushTokenRequest(
    string Token, string Platform = "android", string? DeviceId = null, string? RemovalKey = null);
public record ReleasePushRequest(string RemovalKey);

public record PushTokenDto(
    Guid Id, Guid UserId, string Token, string Platform, string? DeviceId, bool IsActive, DateTime LastSeenAt);

public record NotificationChannelSettingDto(bool Enabled, string? ConfigJson);

public record NotificationSettingsDto(
    bool PushEnabled,
    NotificationChannelSettingDto Telegram,
    NotificationChannelSettingDto Zalo);

public record UpdateNotificationSettingsRequest(
    bool? PushEnabled = null,
    NotificationChannelSettingDto? Telegram = null,
    NotificationChannelSettingDto? Zalo = null);

using Google.Apis.Auth.OAuth2;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Alert;
using CrabSenseBE.Application.DTOs.Auth;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Options;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CrabSenseBE.Application.Services;

/// <summary>
/// Notification Center: in-app + Telegram / Zalo OA / push / email delivery.
/// Telegram & Zalo gọi HTTP thật khi ConfigJson đủ; thiếu config → status=skipped.
/// </summary>
public partial class NotificationService : INotificationService
{
    private readonly IUnitOfWork _uow;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<NotificationService> _logger;
    private readonly FcmOptions _fcm;
    private readonly NotificationOptions _fallback;
    private readonly ICurrentUserService? _currentUser;
    private readonly FarmAreaScope _areas;

    public NotificationService(
        IUnitOfWork uow,
        IHttpClientFactory httpClientFactory,
        ILogger<NotificationService> logger,
        IOptions<FcmOptions> fcm,
        IOptions<NotificationOptions> fallback,
        ICurrentUserService? currentUser = null)
    {
        _uow = uow;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _fcm = fcm.Value;
        _fallback = fallback.Value;
        _currentUser = currentUser;
        _areas = new FarmAreaScope(uow, currentUser);
    }

    public async Task<ApiResponse<IEnumerable<NotificationChannelDto>>> GetChannelsAsync(CancellationToken ct = default)
    {
        await EnsureDefaultChannelsAsync(ct);
        var channels = await _uow.NotificationChannels.GetAllAsync(ct);
        return ApiResponse<IEnumerable<NotificationChannelDto>>.Ok(channels.Select(MapChannel));
    }

    public async Task<ApiResponse<NotificationChannelDto>> GetChannelAsync(Guid id, CancellationToken ct = default)
    {
        var ch = await _uow.NotificationChannels.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("NotificationChannel");
        return ApiResponse<NotificationChannelDto>.Ok(MapChannel(ch));
    }

    public async Task<ApiResponse<NotificationChannelDto>> CreateChannelAsync(
        CreateNotificationChannelRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.ChannelCode))
            throw AppException.BadRequest("channelCode is required.");
        var code = req.ChannelCode.Trim().ToLowerInvariant();
        if (!KnownChannelCodes.Contains(code)) throw AppException.BadRequest("Unsupported notification channel.");
        if (await _uow.NotificationChannels.AnyAsync(c => c.ChannelCode == code, ct))
            throw AppException.Conflict($"Channel '{code}' already exists.");

        var ch = new NotificationChannel
        {
            ChannelCode = code,
            DisplayName = string.IsNullOrWhiteSpace(req.DisplayName) ? code : req.DisplayName.Trim(),
            IsEnabled = req.IsEnabled,
            ConfigJson = req.ConfigJson
        };
        await _uow.NotificationChannels.AddAsync(ch, ct);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<NotificationChannelDto>.Ok(MapChannel(ch), "Channel created.");
    }

    public async Task<ApiResponse<NotificationChannelDto>> UpdateChannelAsync(
        Guid id, UpdateNotificationChannelRequest req, CancellationToken ct = default)
    {
        var ch = await _uow.NotificationChannels.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("NotificationChannel");
        ch.IsEnabled = req.IsEnabled;
        if (req.ConfigJson is not null)
            ch.ConfigJson = req.ConfigJson;
        if (req.DisplayName is not null)
            ch.DisplayName = req.DisplayName.Trim();
        _uow.NotificationChannels.Update(ch);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<NotificationChannelDto>.Ok(MapChannel(ch));
    }

    public async Task<ApiResponse> DeleteChannelAsync(Guid id, CancellationToken ct = default)
    {
        var ch = await _uow.NotificationChannels.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("NotificationChannel");
        _uow.NotificationChannels.Remove(ch);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse.Ok("Channel deleted.");
    }

    public async Task<ApiResponse> TestChannelAsync(
        Guid id, TestNotificationChannelRequest req, CancellationToken ct = default)
    {
        var ch = await _uow.NotificationChannels.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("NotificationChannel");
        var title = string.IsNullOrWhiteSpace(req.Title) ? "CrabSense test" : req.Title!;
        var body = string.IsNullOrWhiteSpace(req.Body)
            ? $"Test channel {ch.ChannelCode} at {DateTime.UtcNow:O}"
            : req.Body!;

        var userId = ch.ChannelCode == "push" && _currentUser?.IsAuthenticated == true ? _currentUser.UserId : (Guid?)null;
        var (ok, detail) = await DispatchChannelAsync(ch, title, body, userId, ct);
        if (userId.HasValue) await _uow.SaveChangesAsync(ct);
        return ok
            ? ApiResponse.Ok($"Test OK via {ch.ChannelCode}: {detail}")
            : throw AppException.BadRequest($"Test failed via {ch.ChannelCode}: {detail}");
    }

    // A random per-session capability may only deactivate its own push binding.
    // No JWT or plaintext removal key is retained for a delayed logout.
    private const string PushPrefix = "push-v1:";
    internal static string PushBindingId(string? key)
    {
        if (key is not { Length: 64 } || !key.All(Uri.IsHexDigit))
            throw AppException.BadRequest("Invalid push removal key.");
        var digest = System.Security.Cryptography.SHA256.HashData(Encoding.ASCII.GetBytes(key));
        return PushPrefix + Convert.ToHexString(digest);
    }

    public async Task<ApiResponse> ReleasePushAsync(ReleasePushRequest request, CancellationToken ct = default)
    {
        var binding = PushBindingId(request.RemovalKey);
        var tokens = await _uow.UserPushTokens.FindAsync(t => t.DeviceId == binding && t.IsActive, ct);
        foreach (var token in tokens)
        {
            token.IsActive = false;
            _uow.UserPushTokens.Update(token);
        }
        if (tokens.Any()) await _uow.SaveChangesAsync(ct);
        return ApiResponse.Ok("Push registration released.");
    }

    public async Task<ApiResponse<PushTokenDto>> RegisterPushTokenAsync(
        Guid userId, RegisterPushTokenRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Token))
            throw AppException.BadRequest("token is required.");

        if (req.DeviceId?.Trim().StartsWith(PushPrefix, StringComparison.OrdinalIgnoreCase) == true)
            throw AppException.BadRequest("Reserved device identifier.");
        var deviceId = req.RemovalKey is null ? req.DeviceId?.Trim() : PushBindingId(req.RemovalKey);
        var token = req.Token.Trim();
        if (token.Length > 1024 || token.Any(c => c < 33 || c > 126))
            throw AppException.BadRequest("Push token không hợp lệ.");
        var activeOwner = (await _uow.UserPushTokens.FindAsync(t => t.Token == token && t.IsActive && t.UserId != userId, ct)).FirstOrDefault();
        if (activeOwner is not null)
            throw AppException.Conflict("Push token đang thuộc tài khoản khác; hủy đăng ký hoặc làm mới token trên thiết bị.");
        var platform = string.IsNullOrWhiteSpace(req.Platform) ? "android" : req.Platform.Trim().ToLowerInvariant();
        var existing = (await _uow.UserPushTokens.FindAsync(
            t => t.UserId == userId && t.Token == token, ct)).FirstOrDefault();

        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            var oldTokens = await _uow.UserPushTokens.FindAsync(
                t => t.UserId == userId && t.DeviceId == deviceId && t.Token != token && t.IsActive, ct);
            foreach (var old in oldTokens)
            {
                old.IsActive = false;
                _uow.UserPushTokens.Update(old);
            }
        }

        if (existing is not null)
        {
            existing.IsActive = true;
            existing.Platform = platform;
            existing.DeviceId = deviceId;
            existing.LastSeenAt = DateTime.UtcNow;
            _uow.UserPushTokens.Update(existing);
            await _uow.SaveChangesAsync(ct);
            return ApiResponse<PushTokenDto>.Ok(MapPushToken(existing), "Token updated.");
        }

        var entity = new UserPushToken
        {
            UserId = userId,
            Token = token,
            Platform = platform,
            DeviceId = deviceId,
            IsActive = true,
            LastSeenAt = DateTime.UtcNow
        };
        await _uow.UserPushTokens.AddAsync(entity, ct);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<PushTokenDto>.Ok(MapPushToken(entity), "Token registered.");
    }

    public async Task<ApiResponse> UnregisterPushTokenAsync(
        Guid userId, string token, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw AppException.BadRequest("token is required.");

        var entity = (await _uow.UserPushTokens.FindAsync(
            t => t.UserId == userId && t.Token == token.Trim(), ct)).FirstOrDefault()
            ?? throw AppException.NotFound("PushToken");

        entity.IsActive = false;
        _uow.UserPushTokens.Update(entity);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse.Ok("Token unregistered.");
    }

    public async Task<ApiResponse<IEnumerable<PushTokenDto>>> GetPushTokensAsync(
        Guid userId, CancellationToken ct = default)
    {
        var items = await _uow.UserPushTokens.FindAsync(t => t.UserId == userId && t.IsActive, ct);
        return ApiResponse<IEnumerable<PushTokenDto>>.Ok(items.Select(MapPushToken));
    }

    public async Task<ApiResponse<NotificationSettingsDto>> GetSettingsAsync(CancellationToken ct = default)
    {
        await EnsureDefaultChannelsAsync(ct);
        var channels = (await _uow.NotificationChannels.GetAllAsync(ct)).ToList();
        return ApiResponse<NotificationSettingsDto>.Ok(BuildSettings(channels));
    }

    public async Task<ApiResponse<NotificationSettingsDto>> UpdateSettingsAsync(
        UpdateNotificationSettingsRequest req, CancellationToken ct = default)
    {
        await EnsureDefaultChannelsAsync(ct);
        var channels = (await _uow.NotificationChannels.GetAllAsync(ct)).ToList();

        if (req.PushEnabled is not null)
            await UpsertChannelSettingAsync(channels, "push", "Mobile Push", req.PushEnabled.Value, null, ct);

        if (req.Telegram is not null)
            await UpsertChannelSettingAsync(
                channels, "telegram", "Telegram", req.Telegram.Enabled, req.Telegram.ConfigJson, ct);

        if (req.Zalo is not null)
            await UpsertChannelSettingAsync(
                channels, "zalo_oa", "Zalo OA", req.Zalo.Enabled, req.Zalo.ConfigJson, ct);

        channels = (await _uow.NotificationChannels.GetAllAsync(ct)).ToList();
        return ApiResponse<NotificationSettingsDto>.Ok(BuildSettings(channels), "Settings updated.");
    }

    public async Task<ApiResponse<IEnumerable<NotificationDeliveryDto>>> GetDeliveriesAsync(
        string? status = null, int take = 100, CancellationToken ct = default)
    {
        take = Math.Clamp(take, 1, 500);
        var rows = string.IsNullOrWhiteSpace(status)
            ? await _uow.NotificationDeliveries.GetAllAsync(ct)
            : await _uow.NotificationDeliveries.FindAsync(
                d => d.Status == status.Trim().ToLowerInvariant(), ct);

        return ApiResponse<IEnumerable<NotificationDeliveryDto>>.Ok(
            rows.OrderByDescending(d => d.CreatedAt).Take(take).Select(d => new NotificationDeliveryDto(
                d.Id, d.NotificationId, d.ChannelCode, d.Recipient, d.Status,
                d.SentAt, d.ErrorMessage, d.CreatedAt)));
    }

    public async Task NotifyAsync(
        string typeCode,
        string message,
        Guid? alertId = null,
        Guid? areaId = null,
        string? severity = null,
        IReadOnlyDictionary<string, string?>? tokens = null,
        CancellationToken ct = default,
        IReadOnlyCollection<Guid>? recipientUserIds = null)
    {
        await EnsureDefaultChannelsAsync(ct);

        var code = NormalizeCode(typeCode);
        var candidates = (await _uow.NotificationRules.FindAsync(r => r.TypeCode == code
            && (r.FarmingAreaId == null || r.FarmingAreaId == areaId), ct)).ToList();
        var defaults = candidates.FirstOrDefault(r => r.FarmingAreaId == null);
        var rule = areaId.HasValue && NotificationTypeCodes.IsWarningType(code)
            ? candidates.FirstOrDefault(r => r.FarmingAreaId == areaId) ?? defaults
            : defaults;
        var scoped = NotificationTypeCodes.IsWarningType(code)
            || areaId.HasValue || rule?.ScopeByArea == true;

        // Critical environmental warnings are mandatory for the assigned farm.
        // Turning off optional notifications must never suppress them.
        var critical = NotificationTypeCodes.IsWarningType(code)
            && string.Equals(severity, nameof(AlertSeverity.Critical), StringComparison.OrdinalIgnoreCase);
        if (!critical && rule is not null && !rule.IsEnabled) return;
        if (!critical && !SeverityPasses(rule?.MinSeverity, severity)) return;

        var roles = SplitCsv(rule?.RecipientRoles ?? _fallback.FallbackRecipientRoles)
            .Select(r => UserRoleParsing.TryParse(r, out var v) ? (UserRole?)v : null)
            .Where(r => r is not null)
            .Select(r => r!.Value)
            .Distinct()
            .ToArray();
        if (critical) roles = [UserRole.FarmAdministrator, UserRole.FarmManager, UserRole.FarmStaff];
        if (code == NotificationTypeCodes.CrabMolting ||
            code == NotificationTypeCodes.CrabLotAreaInspectionOverdue ||
            code == NotificationTypeCodes.CrabLotStockingOverdue ||
            code == NotificationTypeCodes.CrabLotInspectionReportSubmitted) roles = [UserRole.FarmManager];
        if (code is NotificationTypeCodes.CrabLotInspectionReportApproved or
            NotificationTypeCodes.CrabLotInspectionReportRejected or
            NotificationTypeCodes.HarvestInboundRejected or
            NotificationTypeCodes.CrabLotStockingStarted or
            NotificationTypeCodes.CrabLotStockingProgressUpdated) roles = [UserRole.FarmStaff];
        var equipmentDisconnect = NotificationTypeCodes.EquipmentDisconnectTypes.Contains(code);
        if (equipmentDisconnect) roles = [UserRole.FarmAdministrator];
        if (code is NotificationTypeCodes.RailCaptureFailed or NotificationTypeCodes.RailAiFailed)
            roles = [UserRole.FarmAdministrator];
        // Nhắc hạn chỉ gửi đến người giao và người nhận đã được worker chỉ định.
        var harvestReminder = code == NotificationTypeCodes.AssignmentAssigned &&
            tokens?.GetValueOrDefault("harvestReminder") == "true" && recipientUserIds?.Count > 0;
        if (harvestReminder) roles = [UserRole.FarmManager, UserRole.FarmStaff];
        if (roles.Length == 0) return;

        var recipients = (await _uow.Users.FindAsync(u => u.IsActive && roles.Contains(u.Role), ct)).ToList();
        recipients = await FilterByAreaAsync(recipients, scoped || equipmentDisconnect, areaId, ct);
        // Lọc theo userID
        if (recipientUserIds is not null)
        {
            var targetIds = recipientUserIds
                .Where(id => id != Guid.Empty)
                .ToHashSet();

            recipients = recipients
                .Where(user => targetIds.Contains(user.Id))
                .ToList();
        }

        var values = BuildTokens(code, message, severity, tokens);
        var title = code == NotificationTypeCodes.CrabLotStockingOverdue
            ? "Nhắc bắt đầu thả cua"
            : code == NotificationTypeCodes.CrabLotStockingStarted
            ? "Khu đã bắt đầu thả cua"
            : code == NotificationTypeCodes.CrabLotStockingCompleted
            ? (tokens?.GetValueOrDefault("lotCompleted") == "false"
                ? $"{tokens.GetValueOrDefault("areaName") ?? "Khu được phân công"} đã hoàn thành thả cua"
                : Render(defaults?.TitleTemplate ?? "Lô {lotCode} đã phân hộp xong", values))
            : code == NotificationTypeCodes.HarvestInboundRejected
            ? "Nhập kho bị từ chối"
            : tokens?.GetValueOrDefault("targetType") == "crab_lot_area_inspection_revoked"
            ? "Thu hồi phân công kiểm tra lô cua"
            : code == NotificationTypeCodes.CrabLotInspectionReportRejected
            ? "Báo cáo kiểm tra lô cua bị từ chối"
            : code == NotificationTypeCodes.CrabLotInspectionReportApproved
            ? "Báo cáo kiểm tra đã được duyệt"
            : code == NotificationTypeCodes.CrabLotInspectionReportSubmitted
            ? "Báo cáo kiểm tra cần duyệt"
            : code == NotificationTypeCodes.CrabLotAreaInspectionOverdue
            ? "Nhắc kiểm tra lô cua quá 10 phút"
            : tokens is not null && tokens.TryGetValue("targetType", out var targetKind)
            && targetKind == "crab_lot_stocking"
            ? "Phân công thả cua vào hộp"
            : tokens?.GetValueOrDefault("targetType") == "crab_lot_area_inspection"
                ? "Yêu cầu kiểm tra lô cua"
                : Render(defaults?.TitleTemplate ?? "CrabSense Alert", values);
        if (harvestReminder)
            title = tokens?.GetValueOrDefault("taskExpired") == "true"
                ? "Nhiệm vụ thu hoạch đã hết hạn" : "Hạn thu hoạch cua lột";
        var body = Render(
            string.IsNullOrWhiteSpace(defaults?.BodyTemplate) ? "{message}" : defaults!.BodyTemplate!, values);

        var channelCodes = SplitCsv(defaults?.ChannelCodes ?? _fallback.FallbackChannels);
        if (code == NotificationTypeCodes.CrabLotStockingProgressUpdated)
            channelCodes = channelCodes.Where(channel => channel == "push").ToArray();
        var channels = (await _uow.NotificationChannels.FindAsync(
            c => c.IsEnabled && channelCodes.Contains(c.ChannelCode), ct)).ToList();
        var desktopOnly = code == NotificationTypeCodes.CrabMolting;
        var pushChannel = desktopOnly ? null : channels.FirstOrDefault(c => c.ChannelCode == "push");
        var createInApp = desktopOnly || critical || code == NotificationTypeCodes.HarvestInboundRejected
            || channelCodes.Contains("in_app", StringComparer.OrdinalIgnoreCase);
        var external = scoped ? Array.Empty<NotificationChannel>() : channels.Where(c => c.ChannelCode is "telegram" or "zalo_oa" or "email").ToArray();

        // Đọc đích từ dữ liệu nghiệp vụ do service gọi cung cấp.
        string? targetType = null;
        Guid? targetId = null;
        if (tokens is not null && tokens.TryGetValue("targetType", out var kind)
            && tokens.TryGetValue("targetId", out var rawId) && Guid.TryParse(rawId, out var id))
        {
            targetType = kind;
            targetId = id;
        }

        Notification? anchor = null;
        foreach (var user in recipients)
        {
            if (!PrefsAllow(user.NotificationPrefsJson, code, severity)) continue;

            Notification? own = null;
            var isNewNotification = true;
            if (createInApp || pushChannel is not null || (anchor is null && external.Length > 0))
            {
                if (code == NotificationTypeCodes.CrabMolting
                    && createInApp
                    && alertId is Guid existingAlertId)
                {
                    own = (await _uow.Notifications.FindAsync(
                            notification => notification.UserId == user.Id
                                && notification.AlertId == existingAlertId
                                && notification.TypeCode == code
                                && notification.Channel == "in_app",
                            ct))
                        .FirstOrDefault();
                }

                if (own is null)
                {
                    own = new Notification
                    {
                        UserId = user.Id,
                        AlertId = alertId,
                        TypeCode = code,
                        TargetType = targetType,
                        TargetId = targetId,
                        TargetAreaId = targetId.HasValue ? areaId : null,
                        Title = title,
                        Body = body,
                        Channel = createInApp ? "in_app" : "delivery",
                        IsRead = !createInApp
                    };
                    await _uow.Notifications.AddAsync(own, ct);
                }
                else
                {
                    isNewNotification = false;
                    if (own.IsDismissed)
                        continue;
                    own.Title = title;
                    own.Body = body;
                    own.CreatedAt = DateTime.UtcNow;
                    own.IsRead = false;
                    own.ReadAt = null;
                    own.TargetType ??= targetType;
                    own.TargetId ??= targetId;
                    own.TargetAreaId ??= targetId.HasValue ? areaId : null;
                }
                anchor ??= own;
            }

            if (pushChannel is not null && isNewNotification)
            {
                var (ok, detail) = await DispatchChannelAsync(pushChannel, title, body, user.Id, ct, own);
                if (own is not null && !detail.StartsWith("devices:", StringComparison.Ordinal))
                    await _uow.NotificationDeliveries.AddAsync(new NotificationDelivery
                    {
                        NotificationId = own.Id,
                        ChannelCode = pushChannel.ChannelCode,
                        Recipient = user.Id.ToString(),
                        Status = ok ? "sent" : "failed",
                        ErrorMessage = ok ? null : detail,
                        SentAt = ok ? DateTime.UtcNow : null
                    }, ct);
            }
        }

        // Telegram / Zalo / Email: một đích chung toàn hệ thống (ConfigJson), gắn vào notification đầu tiên.
        if (anchor is not null && !scoped)
        {
            foreach (var ch in external)
            {
                var (ok, detail) = await DispatchChannelAsync(ch, title, body, null, ct);
                await _uow.NotificationDeliveries.AddAsync(new NotificationDelivery
                {
                    NotificationId = anchor.Id,
                    ChannelCode = ch.ChannelCode,
                    Recipient = ExtractRecipient(ch.ConfigJson),
                    Status = ok ? "sent" : "failed",
                    ErrorMessage = ok ? null : detail,
                    SentAt = ok ? DateTime.UtcNow : null
                }, ct);
            }
        }

        await _uow.SaveChangesAsync(ct);
    }

    // ─── Rule resolution ────────────────────────────────────────────────────

    private static readonly HashSet<string> KnownChannelCodes =
        new(StringComparer.OrdinalIgnoreCase) { "in_app", "push", "telegram", "zalo_oa", "email" };

    private static string NormalizeCode(string? typeCode) =>
        string.IsNullOrWhiteSpace(typeCode) ? NotificationTypeCodes.System : typeCode.Trim().ToLowerInvariant();

    private static bool IsMoltingNotification(Notification notification) =>
        notification.TypeCode == NotificationTypeCodes.CrabMolting
        || (notification.TypeCode == NotificationTypeCodes.System
            && notification.Body.Contains("AI nhận diện cua lột", StringComparison.OrdinalIgnoreCase));

    private static string[] SplitCsv(string? csv) =>
        string.IsNullOrWhiteSpace(csv)
            ? Array.Empty<string>()
            : csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool SeverityPasses(string? minSeverity, string? severity)
    {
        if (string.IsNullOrWhiteSpace(minSeverity)) return true;
        if (!Enum.TryParse<AlertSeverity>(minSeverity.Trim(), true, out var min)) return true;
        if (!Enum.TryParse<AlertSeverity>(severity ?? "Warning", true, out var actual)) actual = AlertSeverity.Warning;
        return actual >= min;
    }

    private async Task<List<AppUser>> FilterByAreaAsync(
        List<AppUser> users, bool scopeByArea, Guid? areaId, CancellationToken ct)
    {
        if (!scopeByArea) return users;
        if (areaId is not Guid id || id == Guid.Empty)
            return users.Where(user => user.Role == UserRole.SystemAdministrator).ToList();

        var administratorId = await AreaAdministratorQuery.IdAsync(_uow.FarmingAreas.Query(), id, ct);
        var managerIds = (await _uow.FarmManagerAssignments.FindAsync(
            a => a.FarmingAreaId == id, ct)).Select(a => a.ManagerUserId).ToHashSet();
        var staffIds = (await _uow.FarmStaffAssignments.FindAsync(
            a => a.FarmingAreaId == id, ct)).Select(a => a.StaffUserId).ToHashSet();
        return users.Where(user =>
            user.Role switch
            {
                UserRole.FarmAdministrator => user.Id == administratorId,
                UserRole.FarmManager => managerIds.Contains(user.Id),
                UserRole.FarmStaff => staffIds.Contains(user.Id),
                _ => true
            }).ToList();
    }

    private static bool PrefsAllow(string? prefsJson, string typeCode, string? severity)
    {
        if (string.Equals(severity, nameof(AlertSeverity.Critical), StringComparison.OrdinalIgnoreCase))
            return true; // cảnh báo nghiêm trọng không cho tắt
        if (string.IsNullOrWhiteSpace(prefsJson)) return true;

        try
        {
            var prefs = JsonSerializer.Deserialize<NotificationPreferencesDto>(prefsJson, PrefsJsonOpts);
            if (prefs is null) return true;
            return NotificationTypeCodes.IsWarningType(typeCode)
                ? prefs.WarningsEnabled
                : prefs.SystemUpdatesEnabled;
        }
        catch (JsonException)
        {
            return true;
        }
    }

    private static readonly JsonSerializerOptions PrefsJsonOpts = new() { PropertyNameCaseInsensitive = true };

    private static Dictionary<string, string?> BuildTokens(
        string typeCode, string message, string? severity, IReadOnlyDictionary<string, string?>? extra)
    {
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["message"] = message,
            ["type"] = typeCode,
            ["severity"] = severity ?? nameof(AlertSeverity.Warning)
        };
        if (extra is null) return values;
        foreach (var (key, value) in extra)
            if (!string.IsNullOrWhiteSpace(key))
                values[key.Trim()] = value;
        return values;
    }

    /// <summary>Thay {token} — token lạ giữ nguyên để admin thấy lỗi khi preview.</summary>
    private static string Render(string template, IReadOnlyDictionary<string, string?> values)
    {
        var result = template;
        foreach (var (key, value) in values)
            result = result.Replace("{" + key + "}", value ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        return result;
    }

    private static NotificationRuleDto MapRule(NotificationRule r) =>
        new(r.Id, r.TypeCode, r.DisplayName, r.IsEnabled, r.MinSeverity, r.RecipientRoles,
            r.FarmingAreaId.HasValue || NotificationTypeCodes.IsWarningType(r.TypeCode) || r.ScopeByArea,
            r.ChannelCodes, r.TitleTemplate, r.BodyTemplate, r.FarmingAreaId);

    private async Task UpsertChannelSettingAsync(
        List<NotificationChannel> channels,
        string code,
        string displayName,
        bool enabled,
        string? configJson,
        CancellationToken ct)
    {
        var ch = channels.FirstOrDefault(c => c.ChannelCode == code);
        if (ch is null)
        {
            ch = new NotificationChannel
            {
                ChannelCode = code,
                DisplayName = displayName,
                IsEnabled = enabled,
                ConfigJson = configJson
            };
            await _uow.NotificationChannels.AddAsync(ch, ct);
            await _uow.SaveChangesAsync(ct);
            return;
        }

        ch.IsEnabled = enabled;
        if (configJson is not null)
            ch.ConfigJson = configJson;
        _uow.NotificationChannels.Update(ch);
        await _uow.SaveChangesAsync(ct);
    }

    private static NotificationSettingsDto BuildSettings(IEnumerable<NotificationChannel> channels)
    {
        var list = channels.ToList();
        NotificationChannelSettingDto Map(string code) =>
            list.Where(c => c.ChannelCode == code).Select(c => new NotificationChannelSettingDto(c.IsEnabled, c.ConfigJson))
                .FirstOrDefault() ?? new NotificationChannelSettingDto(false, null);

        return new NotificationSettingsDto(
            Map("push").Enabled,
            Map("telegram"),
            Map("zalo_oa"));
    }

    private async Task EnsureDefaultChannelsAsync(CancellationToken ct)
    {
        if (await _uow.NotificationChannels.AnyAsync(_ => true, ct)) return;

        var defaults = new[]
        {
            new NotificationChannel { ChannelCode = "in_app", DisplayName = "In-App (Web/Mobile)", IsEnabled = true },
            new NotificationChannel
            {
                ChannelCode = "telegram",
                DisplayName = "Telegram",
                IsEnabled = false,
                ConfigJson = """{"bot_token":"","chat_id":""}"""
            },
            new NotificationChannel
            {
                ChannelCode = "zalo_oa",
                DisplayName = "Zalo OA",
                IsEnabled = false,
                ConfigJson = """{"access_token":"","user_id":""}"""
            },
            new NotificationChannel { ChannelCode = "push", DisplayName = "Mobile Push", IsEnabled = false },
            new NotificationChannel { ChannelCode = "email", DisplayName = "Email", IsEnabled = false }
        };
        foreach (var d in defaults)
            await _uow.NotificationChannels.AddAsync(d, ct);
        await _uow.SaveChangesAsync(ct);
    }

    private static (string? BotToken, string? ChatId) ParseTelegramConfig(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return (null, null);
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var token = root.TryGetProperty("bot_token", out var t) ? t.GetString() : null;
            var chat = root.TryGetProperty("chat_id", out var c) ? c.ToString() : null;
            return (token, chat);
        }
        catch { return (null, null); }
    }

    private static (string? AccessToken, string? UserId) ParseZaloConfig(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return (null, null);
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var token = root.TryGetProperty("access_token", out var t) ? t.GetString() : null;
            var uid = root.TryGetProperty("user_id", out var u) ? u.ToString() : null;
            return (token, uid);
        }
        catch { return (null, null); }
    }

    private static string? ExtractRecipient(string? configJson)
    {
        if (string.IsNullOrWhiteSpace(configJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(configJson);
            if (doc.RootElement.TryGetProperty("chat_id", out var chat))
                return chat.ToString();
            if (doc.RootElement.TryGetProperty("user_id", out var uid))
                return uid.ToString();
        }
        catch { /* ignore */ }
        return null;
    }

    private static string EscapeMd(string s) =>
        s.Replace("_", "\\_").Replace("*", "\\*").Replace("[", "\\[").Replace("`", "\\`");

    private async Task<Dictionary<Guid, string>> EvidenceImageUrlsByAlertAsync(
        IReadOnlyCollection<Notification> notifications,
        CancellationToken ct)
    {
        var alertIds = notifications
            .Where(notification => IsMoltingNotification(notification) && notification.AlertId.HasValue)
            .Select(notification => notification.AlertId!.Value)
            .Distinct()
            .ToList();
        if (alertIds.Count == 0)
            return new Dictionary<Guid, string>();

        var alerts = await _uow.Alerts.FindAsync(
            alert => alertIds.Contains(alert.Id)
                && alert.IncidentType == "crab_molting"
                && alert.SourceType == "Box",
            ct);
        var alertBoxes = new List<(Guid Id, Guid BoxId)>();
        foreach (var alert in alerts)
        {
            if (Guid.TryParse(alert.SourceId, out var boxId))
                alertBoxes.Add((alert.Id, boxId));
        }
        var boxIds = alertBoxes.Select(item => item.BoxId).Distinct().ToList();
        if (boxIds.Count == 0)
            return new Dictionary<Guid, string>();

        var detections = await _uow.AiDetections.FindAsync(
            detection => detection.BoxId.HasValue
                && boxIds.Contains(detection.BoxId.Value)
                && detection.Status == "completed"
                && detection.DetectionType == "molt",
            ct);
        var imageByBox = detections
            .Where(detection => !string.IsNullOrWhiteSpace(detection.ImagePath)
                && detection.ResultJson?.Contains("annotatedImageUrl", StringComparison.Ordinal) == true)
            .GroupBy(detection => detection.BoxId!.Value)
            .ToDictionary(
                group => group.Key,
                group => $"/ai/detections/{group.OrderByDescending(detection => detection.DetectedAt).First().Id}/image");

        return alertBoxes
            .Where(item => imageByBox.ContainsKey(item.BoxId))
            .ToDictionary(item => item.Id, item => imageByBox[item.BoxId]);
    }

    private static NotificationDto Map(Notification notification, string? evidenceImageUrl) =>
        new(
            notification.Id,
            notification.UserId,
            notification.AlertId,
            notification.Title,
            notification.Body,
            notification.Channel,
            notification.IsRead,
            notification.CreatedAt,
            notification.TypeCode,
            evidenceImageUrl, notification.TargetType, notification.TargetId, notification.TargetAreaId);

    private static NotificationChannelDto MapChannel(NotificationChannel c) =>
        new(c.Id, c.ChannelCode, c.DisplayName, c.IsEnabled, c.ConfigJson);

    internal static object PushPayload(UserPushToken token, Guid? userId, string title, string body,
        Notification? notification)
    {
        var data = new Dictionary<string, string>
        {
            ["title"] = title, ["body"] = body, ["userId"] = userId?.ToString() ?? "",
            ["targetType"] = notification?.TargetType ?? "",
            ["targetId"] = notification?.TargetId?.ToString() ?? "",
            ["targetAreaId"] = notification?.TargetAreaId?.ToString() ?? ""
        };
        if (notification?.TypeCode == NotificationTypeCodes.CrabLotStockingProgressUpdated)
        {
            data["syncOnly"] = "true";
            if (token.DeviceId?.StartsWith(PushPrefix, StringComparison.Ordinal) == true)
                data["binding"] = token.DeviceId;
            return new { message = new { token = token.Token, data } };
        }
        // Android automatically displays notification payloads before Dart can
        // reject stale deliveries. Bound installations verify data-only messages.
        if (token.Platform == "android" && token.DeviceId?.StartsWith(PushPrefix, StringComparison.Ordinal) == true)
        {
            data["binding"] = token.DeviceId;
            return new { message = new { token = token.Token, data, android = new { priority = "high" } } };
        }
        return new { message = new { token = token.Token, data, notification = new { title, body } } };
    }

    private static PushTokenDto MapPushToken(UserPushToken t) =>
        new(t.Id, t.UserId, t.Token, t.Platform, t.DeviceId, t.IsActive, t.LastSeenAt);
}

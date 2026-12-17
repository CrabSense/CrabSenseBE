using Microsoft.EntityFrameworkCore;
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

public partial class NotificationService
{
    public async Task<ApiResponse<IEnumerable<NotificationRuleDto>>> GetRulesAsync(CancellationToken ct = default)
    {
        var rules = await _uow.NotificationRules.GetAllAsync(ct);
        var areas = new FarmAreaScope(_uow, _currentUser);
        var actor = await areas.CurrentUserAsync(ct);
        if (actor is not null)
        {
            var allowed = await areas.AreaIdsAsync(ct);
            rules = actor.Role == UserRole.SystemAdministrator
                ? rules.Where(r => r.FarmingAreaId == null && !NotificationTypeCodes.IsWarningType(r.TypeCode))
                : rules.Where(r => NotificationTypeCodes.IsWarningType(r.TypeCode)
                    && (r.FarmingAreaId == null || allowed!.Contains(r.FarmingAreaId.Value)));
        }
        return ApiResponse<IEnumerable<NotificationRuleDto>>.Ok(
            rules.OrderBy(r => r.TypeCode).ThenBy(r => r.FarmingAreaId).Select(MapRule));
    }

    public async Task<ApiResponse<NotificationRuleDto>> UpdateRuleAsync(
        string typeCode, UpdateNotificationRuleRequest req, CancellationToken ct = default)
    {
        var code = NormalizeCode(typeCode);
        var environmental = NotificationTypeCodes.IsWarningType(code);
        var areas = new FarmAreaScope(_uow, _currentUser);
        var actor = await areas.CurrentUserAsync(ct);
        if (environmental && (req.ChannelCodes is not null || req.TitleTemplate is not null
            || req.BodyTemplate is not null || req.ScopeByArea == false))
            throw AppException.Forbidden("Kênh, mẫu và phạm vi an toàn không được thay đổi bởi Farm Administrator.");
        if (environmental)
        {
            if (req.FarmingAreaId is not Guid areaId || areaId == Guid.Empty)
                throw AppException.BadRequest("FarmingAreaId là bắt buộc khi sửa quy tắc môi trường.");
            await areas.EnsureAsync(areaId, manage: true, ct);
        }
        else
        {
            if (req.FarmingAreaId.HasValue)
                throw AppException.BadRequest("Quy tắc kỹ thuật chỉ có cấu hình hệ thống.");
            if (actor is not null && actor.Role != UserRole.SystemAdministrator)
                throw AppException.Forbidden("Chỉ System Administrator được sửa quy tắc kỹ thuật.");
        }
        var candidates = (await _uow.NotificationRules.FindAsync(r => r.TypeCode == code
            && (r.FarmingAreaId == null || r.FarmingAreaId == req.FarmingAreaId), ct)).ToList();
        var defaults = candidates.FirstOrDefault(r => r.FarmingAreaId == null)
            ?? throw AppException.NotFound("NotificationRule");
        var rule = environmental
            ? candidates.FirstOrDefault(r => r.FarmingAreaId == req.FarmingAreaId)
            : defaults;
        var isNew = rule is null;
        rule ??= new NotificationRule
        {
            FarmingAreaId = req.FarmingAreaId,
            TypeCode = defaults.TypeCode,
            DisplayName = defaults.DisplayName,
            IsEnabled = defaults.IsEnabled,
            MinSeverity = defaults.MinSeverity,
            RecipientRoles = defaults.RecipientRoles,
            ScopeByArea = true,
            ChannelCodes = defaults.ChannelCodes,
            TitleTemplate = defaults.TitleTemplate,
            BodyTemplate = defaults.BodyTemplate
        };

        if (req.MinSeverity is not null && !string.IsNullOrWhiteSpace(req.MinSeverity)
            && !Enum.TryParse<AlertSeverity>(req.MinSeverity.Trim(), true, out _))
            throw AppException.BadRequest("minSeverity must be Info, Warning or Critical.");

        if (req.RecipientRoles is not null)
        {
            var roles = SplitCsv(req.RecipientRoles);
            if (roles.Length == 0 || roles.Any(r => !UserRoleParsing.TryParse(r, out _)))
                throw AppException.BadRequest(
                    "recipientRoles must be a comma list of SystemAdministrator, FarmAdministrator, FarmManager, FarmStaff.");
            rule.RecipientRoles = string.Join(',', roles.Select(r => UserRoleParsing.TryParse(r, out var v) ? v.ToString() : r));
        }

        if (req.ChannelCodes is not null)
        {
            var codes = SplitCsv(req.ChannelCodes).Select(c => c.ToLowerInvariant()).ToArray();
            var unknown = codes.Where(c => !KnownChannelCodes.Contains(c)).ToArray();
            if (unknown.Length > 0)
                throw AppException.BadRequest($"Unknown channel(s): {string.Join(", ", unknown)}.");
            rule.ChannelCodes = string.Join(',', codes);
        }

        if (req.IsEnabled is not null) rule.IsEnabled = req.IsEnabled.Value;
        if (environmental) rule.ScopeByArea = true;
        else if (req.ScopeByArea is not null) rule.ScopeByArea = req.ScopeByArea.Value;
        if (req.DisplayName is not null && !string.IsNullOrWhiteSpace(req.DisplayName))
            rule.DisplayName = req.DisplayName.Trim();
        if (req.MinSeverity is not null)
            rule.MinSeverity = string.IsNullOrWhiteSpace(req.MinSeverity) ? null : req.MinSeverity.Trim();
        if (req.TitleTemplate is not null)
            rule.TitleTemplate = string.IsNullOrWhiteSpace(req.TitleTemplate) ? null : req.TitleTemplate.Trim();
        if (req.BodyTemplate is not null)
            rule.BodyTemplate = string.IsNullOrWhiteSpace(req.BodyTemplate) ? null : req.BodyTemplate.Trim();

        if (isNew) await _uow.NotificationRules.AddAsync(rule, ct);
        else _uow.NotificationRules.Update(rule);
        var actorId = _currentUser is { IsAuthenticated: true } ? _currentUser.UserId : (Guid?)null;
        await ConfigAudit.WriteAsync(_uow, actorId, "UpdateNotificationRule", "NotificationRule", rule.Id, $"{rule.TypeCode}|area={rule.FarmingAreaId}", ct);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<NotificationRuleDto>.Ok(MapRule(rule), "Rule updated.");
    }

    public async Task<ApiResponse<NotificationRulePreviewDto>> PreviewRuleAsync(
        string typeCode, IReadOnlyDictionary<string, string?> tokens, CancellationToken ct = default)
    {
        var code = NormalizeCode(typeCode);
        var rule = (await _uow.NotificationRules.FindAsync(r => r.TypeCode == code && r.FarmingAreaId == null, ct)).FirstOrDefault()
            ?? throw AppException.NotFound("NotificationRule");

        var sample = new Dictionary<string, string?>(tokens, StringComparer.OrdinalIgnoreCase)
        {
            ["message"] = tokens.TryGetValue("message", out var m) && !string.IsNullOrWhiteSpace(m)
                ? m
                : "Nội dung mẫu"
        };
        var values = BuildTokens(code, sample["message"]!, sample.TryGetValue("severity", out var s) ? s : "Warning", sample);
        return ApiResponse<NotificationRulePreviewDto>.Ok(new NotificationRulePreviewDto(
            Render(rule.TitleTemplate ?? "CrabSense Alert", values),
            Render(string.IsNullOrWhiteSpace(rule.BodyTemplate) ? "{message}" : rule.BodyTemplate!, values)));
    }

}

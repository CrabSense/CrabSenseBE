using Microsoft.EntityFrameworkCore;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Alert;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Services;

public partial class AlertService
{
    private async Task EnsureOperationalAsync(Alert alert, CancellationToken ct)
    {
        await EnsureAlertAreaAsync(alert, ct);
        if (!(await HideRestrictedAlertsFromStaffAsync([alert], ct)).Any())
            throw AppException.NotFound("Alert");
        if (alert.IncidentType != "crab_molting") return;
        throw AppException.Conflict("Dùng quy trình xét duyệt cảnh báo lột xác.");
    }

    public async Task<ApiResponse<AlertDto>> AcknowledgeAsync(
        Guid id, AcknowledgeAlertRequest req, CancellationToken ct = default)
    {
        var alert = await _uow.Alerts.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("Alert");
        await EnsureOperationalAsync(alert, ct);
        if (alert.Status is AlertStatus.Resolved or AlertStatus.Recovered)
            throw AppException.Conflict("Không thể acknowledge sự cố đã đóng.");
        if (alert.Status is AlertStatus.Acknowledged or AlertStatus.InProgress)
            return ApiResponse<AlertDto>.Ok(
                (await MapAlertsAsync(new[] { alert }, ct)).First());
        var sources = await AlertSource.ResolveAsync(_uow, [alert], ct);
        if (sources[alert.Id].NeedsVerification)
            throw AppException.Conflict("Cần xác minh nguồn cảnh báo trong khu nuôi trước khi tiếp nhận.");
        var actor = await _areas.CurrentUserAsync(ct);
        if (actor?.Role == UserRole.FarmAdministrator && !sources[alert.Id].CanAcknowledge(alert, actor.Role))
            throw AppException.Conflict("Trạng thái cảnh báo đã thay đổi. Vui lòng tải lại.");
        var actorId = actor?.Id;
        alert.Status = AlertStatus.Acknowledged;
        alert.AcknowledgedAt = DateTime.UtcNow;
        alert.AcknowledgedBy = actorId;
        _uow.Alerts.Update(alert);
        await ConfigAudit.WriteAsync(
            _uow, actorId, "AcknowledgeAlert", "Alert", alert.Id, alert.Message, ct);
        await _uow.SaveChangesAsync(ct);
        var dto = (await MapAlertsAsync(new[] { alert }, ct)).First();
        return ApiResponse<AlertDto>.Ok(dto);
    }

    public async Task<ApiResponse<AlertDto>> StartProcessingAsync(
        Guid id, StartProcessingRequest? req, CancellationToken ct = default)
    {
        var alert = await _uow.Alerts.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("Alert");
        await EnsureOperationalAsync(alert, ct);
        if (alert.Status is AlertStatus.Resolved or AlertStatus.Recovered)
            throw AppException.Conflict("Không thể xử lý lại sự cố đã đóng.");
        if (alert.Status == AlertStatus.InProgress)
            return ApiResponse<AlertDto>.Ok((await MapAlertsAsync(new[] { alert }, ct)).First());
        var actorId = (await _areas.CurrentUserAsync(ct))?.Id;
        alert.Status = AlertStatus.InProgress;
        alert.ProcessingStartedAt = DateTime.UtcNow;
        alert.ProcessingBy = actorId;
        if (alert.AcknowledgedAt is null)
        {
            alert.AcknowledgedAt = DateTime.UtcNow;
            alert.AcknowledgedBy = actorId;
        }
        _uow.Alerts.Update(alert);
        await ConfigAudit.WriteAsync(
            _uow, actorId, "StartProcessingAlert", "Alert", alert.Id, alert.Message, ct);
        await _uow.SaveChangesAsync(ct);
        var dto = (await MapAlertsAsync(new[] { alert }, ct)).First();
        return ApiResponse<AlertDto>.Ok(dto);
    }

    public async Task<ApiResponse<AlertDto>> ResolveAsync(
        Guid id, ResolveAlertRequest? req, CancellationToken ct = default)
    {
        var alert = await _uow.Alerts.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("Alert");
        await EnsureOperationalAsync(alert, ct);
        if (!IsOpen(alert.Status))
            throw AppException.Conflict("Sự cố đã được đóng.");
        if (req?.DeviceRecovered == true
            && !await HasRecoveryEvidenceAsync(alert, ct))
            throw AppException.Conflict(
                "Không có bằng chứng telemetry phù hợp để xác nhận thiết bị đã phục hồi.");
        var actorId = (await _areas.CurrentUserAsync(ct))?.Id;
        if (req?.DeviceRecovered != true && string.IsNullOrWhiteSpace(req?.Reason)
            && string.IsNullOrWhiteSpace(req?.Action) && string.IsNullOrWhiteSpace(req?.Note))
            throw AppException.BadRequest("Nhập lý do, hành động hoặc ghi chú xử lý.");
        alert.Status = req?.DeviceRecovered == true ? AlertStatus.Recovered : AlertStatus.Resolved;
        alert.ResolvedAt = DateTime.UtcNow;
        alert.ResolvedBy = actorId;
        alert.ResolutionReason = string.IsNullOrWhiteSpace(req?.Reason) ? null : req!.Reason!.Trim();
        alert.ResolutionAction = string.IsNullOrWhiteSpace(req?.Action) ? null : req!.Action!.Trim();
        alert.ResolutionNote = string.IsNullOrWhiteSpace(req?.Note) ? null : req!.Note!.Trim();
        _uow.Alerts.Update(alert);
        await ConfigAudit.WriteAsync(
            _uow, actorId, "ResolveAlert", "Alert", alert.Id, alert.Message, ct);
        await _uow.SaveChangesAsync(ct);
        var dto = (await MapAlertsAsync(new[] { alert }, ct)).First();
        return ApiResponse<AlertDto>.Ok(dto);
    }
}

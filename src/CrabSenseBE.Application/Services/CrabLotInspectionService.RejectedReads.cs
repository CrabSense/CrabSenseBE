using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Services;

public sealed partial class CrabLotInspectionService
{
    // Read only the caller's rejected report, including after Manager takeover.
    public async Task<ApiResponse<RejectedCrabLotInspectionDto>>
        GetOwnRejectedInspectionAsync(string? lotCode, Guid? lotId, CancellationToken ct = default)
    {
        if ((!lotId.HasValue || lotId == Guid.Empty) && (string.IsNullOrWhiteSpace(lotCode) || lotCode.Length > 100))
            throw AppException.BadRequest("A valid lot code is required.");

        return await _uow.ExecuteSerializableAsync(async token =>
        {
            var actor = await _authorizationGuard.RequireInspectionActorAsync(token);
            if (actor.Role != UserRole.FarmStaff)
                throw AppException.Forbidden("Only Farm Staff may read their rejected reports.");

            var lot = (await _uow.CrabLots.FindAsync(
                item => lotId.HasValue ? item.Id == lotId.Value : item.LotCode == lotCode, token)).SingleOrDefault()
                ?? throw AppException.NotFound("CrabLot");
            var assignment = (await _uow.CrabLotInspectionAssignments.FindAsync(
                item => item.CrabLotId == lot.Id, token)).SingleOrDefault();
            if (assignment is null)
                throw AppException.NotFound("CrabLotInspectionAssignment");

            var reports = await LoadInspectionReportsAsync(assignment.Id, token);
            var report = reports.FirstOrDefault(item =>
                item.InspectorUserId == actor.Id &&
                item.Status == CrabLotInspectionReportStatus.ChangesRequested &&
                item.ReviewedByUserId == assignment.AssignedByUserId &&
                item.ReviewedAt.HasValue);
            if (report is null)
                throw AppException.NotFound("Rejected inspection report");

            return ApiResponse<RejectedCrabLotInspectionDto>.Ok(
                new RejectedCrabLotInspectionDto(lot.LotCode,
                    MapInspectionReport(report, includeEvidenceUrls: false)));
        }, ct);
    }
}
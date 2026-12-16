using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;

namespace CrabSenseBE.Application.Interfaces;

/// <summary>
/// Provides delegated Staff inspection operations
/// for inbound crab lots.
///
/// All operations must enforce the authenticated actor's
/// current account, ownership, farming area, and
/// task-specific authorization.
///
/// Mutation operations must preserve report history
/// and participate in the existing WF-01 transaction
/// and concurrency protection infrastructure.
/// </summary>
public interface ICrabLotStaffInspectionService
{
    /// <summary>
    /// Assigns an eligible Staff member to inspect
    /// an entire pending crab lot.
    ///
    /// Only an authorized Farm Manager may create
    /// the inspection assignment.
    ///
    /// The Staff farming area is resolved by the server.
    /// </summary>
    Task<ApiResponse<CrabLotInspectionDetailDto>>
        AssignStaffInspectionAsync(
            Guid crabLotId,
            AssignCrabLotInspectionRequest request,
            CancellationToken ct = default);

    /// <summary>
    /// Reassigns an existing delegated inspection
    /// to another eligible Staff member.
    ///
    /// Reassignment preserves the assignment identity,
    /// responsible Manager, and existing report revisions.
    ///
    /// Reassignment is only permitted before the first
    /// submission or after changes have been requested.
    /// </summary>
    Task<ApiResponse<CrabLotInspectionDetailDto>>
        ReassignStaffInspectionAsync(
            Guid crabLotId,
            ReassignCrabLotInspectionRequest request,
            CancellationToken ct = default);

    /// <summary>
    /// Submits a new inspection report revision
    /// for the currently assigned Staff member.
    ///
    /// Submission must not complete the assignment
    /// or transition the crab lot out of Pending.
    /// </summary>
    Task<ApiResponse<CrabLotInspectionDetailDto>>
        SubmitInspectionReportAsync(
            Guid crabLotId,
            SubmitCrabLotInspectionReportRequest request,
            CancellationToken ct = default);

    /// <summary>
    /// Accepts or requests corrections to the latest
    /// submitted inspection report.
    ///
    /// Only the responsible Manager may review the report,
    /// subject to current authorization.
    ///
    /// Acceptance must atomically complete the assignment
    /// and apply the appropriate crab lot workflow transition.
    /// </summary>
    Task<ApiResponse<CrabLotInspectionDetailDto>>
        ReviewInspectionReportAsync(
            Guid crabLotId,
            Guid reportId,
            ReviewCrabLotInspectionReportRequest request,
            CancellationToken ct = default);

    /// <summary>
    /// Returns the caller-authorized inspection workflow
    /// details of a crab lot.
    ///
    /// Report history and evidence must be filtered
    /// according to the caller's current authorization.
    /// </summary>
    Task<ApiResponse<CrabLotInspectionDetailDto>>
        GetInspectionDetailsAsync(
            Guid crabLotId,
            CancellationToken ct = default);

    /// <summary>
    /// Returns inspection tasks visible to the authenticated
    /// responsible Manager or currently assigned Staff.
    ///
    /// This operation must not expand the caller's
    /// general farming area permissions.
    /// </summary>
    Task<ApiResponse<RejectedCrabLotInspectionDto>> GetOwnRejectedInspectionAsync(
        string? lotCode, Guid? lotId, CancellationToken ct = default);

    Task<ApiResponse<IReadOnlyList<CrabLotInspectionTaskDto>>>
        GetInspectionTasksAsync(
            CancellationToken ct = default);
}

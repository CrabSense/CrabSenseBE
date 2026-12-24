
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;

namespace CrabSenseBE.Application.Interfaces;

/// <summary>
/// Provides independent stocking authorization operations
/// for inbound crab lots with accepted Good inspections.
///
/// All mutation operations must validate current actor
/// authorization, canonical inspection integrity,
/// optimistic concurrency, and execution-area capacity.
///
/// Operations must participate in the existing serializable
/// transaction and authorization coordination infrastructure.
///
/// This service does not reserve boxes, register individual
/// crabs, allocate crabs, or submit stocking summaries.
/// </summary>
public interface ICrabLotStockingService
{
    Task<ApiResponse<CrabLotStockingAssignmentDto>> UpdateStockingTeamAsync(
        Guid crabLotId, UpdateStockingTeamRequest request, CancellationToken ct = default);

    Task<ApiResponse<CrabSenseBE.Application.Services.CrabLotStockingService.ShortfallReport>> ReportStockingShortfallAsync(Guid lotId, int missingQuantity, string? reason, CancellationToken ct);

    Task<ApiResponse<IReadOnlyList<Services.CrabLotStockingService.ShortfallRequest>>> GetStockingShortfallsAsync(Guid lotId, Guid areaId, CancellationToken ct);
    Task<ApiResponse<IReadOnlyList<Services.CrabLotStockingService.ShortfallHistoryEntry>>> GetStockingShortfallHistoryAsync(Guid lotId, Guid areaId, CancellationToken ct);
    Task<ApiResponse<Services.CrabLotStockingService.ShortfallDecision>> ApproveStockingShortfallAsync(Guid lotId, Guid areaId, Guid reportId, uint lotVersion, long assignmentVersion, CancellationToken ct);

    Task CompleteStockingAreaAsync(Guid lotId, uint lotVersion,
        long assignmentVersion, CancellationToken ct = default);

    /// <summary>
    /// Creates the single canonical stocking assignment
    /// associated with an eligible crab lot.
    ///
    /// Only the responsible inspection Manager may assign
    /// eligible Staff to an execution area with sufficient
    /// available physical box capacity.
    ///
    /// Creating the assignment does not start stocking
    /// or populate CrabLot.StockedAt.
    /// </summary>
    Task<ApiResponse<CrabLotStockingOperationDto>>
        AssignStockingAsync(
            Guid crabLotId,
            AssignCrabLotStockingRequest request,
            CancellationToken ct = default);

    /// <summary>
    /// Reassigns stocking responsibility before stocking starts.
    ///
    /// The assignment identity, accepted inspection report,
    /// responsible Manager, and registration target must
    /// remain unchanged.
    ///
    /// Identical reassignment requests may complete without
    /// modifying the persisted assignment or concurrency versions.
    /// </summary>
    Task<ApiResponse<CrabLotStockingOperationDto>>
        ReassignStockingAsync(
            Guid crabLotId,
            ReassignCrabLotStockingRequest request,
            CancellationToken ct = default);

    /// <summary>
    /// Starts stocking for the currently assigned and
    /// authorized Staff member.
    ///
    /// Current Staff membership, responsible Manager scope,
    /// canonical accepted inspection, expected versions,
    /// and available capacity must be revalidated.
    ///
    /// The assignment StartedAt and CrabLot.StockedAt
    /// timestamps must be persisted atomically using the
    /// same UTC value.
    /// </summary>
    Task<ApiResponse<CrabLotStockingOperationDto>>
        StartStockingAsync(
            Guid crabLotId,
            StartCrabLotStockingRequest request,
            CancellationToken ct = default);


    /// <summary>
    /// Returns the currently authorized details of
    /// a canonical crab lot stocking assignment.
    ///
    /// Only the responsible Manager or currently
    /// assigned Staff may access the assignment,
    /// subject to current ownership and authorization.
    ///
    /// Both unstarted and started assignments are
    /// supported without requiring available capacity.
    ///
    /// This operation does not modify persisted state
    /// or concurrency versions.
    /// </summary>
    Task<ApiResponse<CrabLotStockingDetailDto>>
        GetStockingDetailsAsync(
            Guid crabLotId,
            CancellationToken ct = default);

    Task<ApiResponse<CrabLotStockingDetailDto>> GetStockingDetailsAsync(
        Guid crabLotId, Guid areaId, CancellationToken ct = default);

    /// <summary>
    /// Returns stocking tasks visible to the
    /// authenticated and currently authorized actor.
    ///
    /// Managers receive assignments for which they
    /// remain the responsible authorized Manager.
    ///
    /// Staff receive only their currently assigned
    /// and authorized stocking tasks.
    ///
    /// Task listing must not expand the actor's
    /// general farming area permissions.
    ///
    /// An empty collection is returned when no
    /// authorized stocking assignments are visible.
    /// </summary>
    Task<ApiResponse<IReadOnlyList<CrabLotStockingTaskDto>>>
        GetStockingTasksAsync(
            CancellationToken ct = default);

    /// <summary>
/// Atomically registers individual crabs within an active
/// stocking assignment using manual or automatic allocation.
/// </summary>
Task<ApiResponse<CrabLotRegistrationResultDto>>
    RegisterCrabsAsync(
        Guid crabLotId,
        RegisterCrabLotCrabsRequest request,
        CancellationToken ct = default);

        /// <summary>
/// Generates or explicitly regenerates the canonical
/// working stocking summary for the assigned Farm Staff.
///
/// Does not submit the summary or transition the lot
/// and stocking assignment workflow states.
/// </summary>
Task<ApiResponse<CrabLotStockingSummaryDto>>
    GenerateStockingSummaryAsync(
        Guid crabLotId,
        GenerateCrabLotStockingSummaryRequest request,
        CancellationToken ct = default);

        /// <summary>
/// Corrects the canonical initial registration information
/// of one crab within the authorized stocking assignment.
///
/// Effective corrections preserve historical identities,
/// record before-and-after audit information, and
/// invalidate an existing working stocking summary.
/// </summary>
Task<ApiResponse<CrabLotRegistrationCorrectionResultDto>>
    CorrectCrabRegistrationAsync(
        Guid crabLotId,
        Guid crabId,
        CorrectCrabLotRegistrationRequest request,
        CancellationToken ct = default);

/// <summary>
/// Returns the authorized working stocking summary,
/// registration progress, and current summary validity.
///
/// Authorization, canonical source validation, and
/// response mapping execute within a consistent
/// read boundary.
///
/// This operation never modifies persisted state.
/// </summary>
Task<ApiResponse<CrabLotStockingSummaryReviewDto>>
    GetStockingSummaryAsync(
        Guid crabLotId,
        CancellationToken ct = default);

    /// <summary>
    /// Submits the exact current working stocking summary
    /// using persisted assigned Staff authorization and
    /// canonical integrity validation.
    ///
    /// The lot, stocking assignment, summary and audit
    /// record are persisted atomically.
    /// </summary>
    Task<ApiResponse<CrabLotStockingSummaryWorkflowResultDto>>
        SubmitStockingSummaryAsync(
            Guid crabLotId,
            Guid summaryId,
            SubmitCrabLotStockingSummaryRequest request,
            CancellationToken ct = default);

    /// <summary>
    /// Approves the exact pending submitted revision
    /// using persisted responsible Manager authorization
    /// and complete canonical integrity validation.
    /// </summary>
    Task<ApiResponse<CrabLotStockingSummaryWorkflowResultDto>>
        ApproveStockingSummaryAsync(
            Guid crabLotId,
            Guid summaryId,
            ApproveCrabLotStockingSummaryRequest request,
            CancellationToken ct = default);

    /// <summary>
    /// Rejects the exact pending submitted revision
    /// using persisted responsible Manager authorization
    /// and a mandatory rejection reason.
    ///
    /// Rejection does not require valid snapshot contents.
    /// </summary>
    Task<ApiResponse<CrabLotStockingSummaryWorkflowResultDto>>
        RejectStockingSummaryAsync(
            Guid crabLotId,
            Guid summaryId,
            RejectCrabLotStockingSummaryRequest request,
            CancellationToken ct = default);

    /// <summary>
    /// Returns canonical stocking summary revision metadata
    /// within the existing persisted read authorization
    /// and consistent-read transaction boundary.
    ///
    /// No snapshot payload or workflow mutation is exposed.
    /// </summary>
    Task<ApiResponse<CrabLotStockingSummaryHistoryDto>>
        GetStockingSummaryHistoryAsync(
            Guid crabLotId,
            CancellationToken ct = default);
}

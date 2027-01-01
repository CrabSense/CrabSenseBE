
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;

namespace CrabSenseBE.Application.Services;

public sealed partial class CrabLotStockingService
{
    /// <summary>
    /// Returns the currently authorized details
    /// of a canonical stocking assignment.
    ///
    /// The actor must remain the responsible Manager
    /// or currently assigned and authorized Staff.
    ///
    /// This operation supports both unstarted and
    /// started stocking assignments without requiring
    /// mutation eligibility or available capacity.
    /// </summary>
    public Task<ApiResponse<CrabLotStockingDetailDto>>
        GetStockingDetailsAsync(
            Guid crabLotId,
            CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot identifier is required.");
        }

        return ExecuteStockingReadAsync(
            transactionCt =>
                GetStockingDetailsCoreAsync(
                    crabLotId,
                    transactionCt, null),
            ct);
    }

    public Task<ApiResponse<CrabLotStockingDetailDto>> GetStockingDetailsAsync(
        Guid crabLotId, Guid areaId, CancellationToken ct = default)
    {
        if (areaId == Guid.Empty) throw AppException.BadRequest("Khu vực không hợp lệ.");
        return ExecuteStockingReadAsync(token => GetStockingDetailsCoreAsync(crabLotId, token, areaId), ct);
    }

    /// <summary>
    /// Resolves stocking details inside a consistent
    /// read transaction and maps only authorized data.
    /// </summary>
    private async Task<ApiResponse<CrabLotStockingDetailDto>>
        GetStockingDetailsCoreAsync(
            Guid crabLotId,
            CancellationToken ct, Guid? areaId)
    {
        ct.ThrowIfCancellationRequested();

        var context =
            await _readAuthorizationGuard
                .RequireReadAccessAsync(
                    crabLotId,
                    ct, areaId);

        var progress =
    await LoadRegistrationProgressAsync(
        context,
        ct);

var response =
    MapStockingDetails(
        context,
        progress);
        response.InboundStage = await ReadInboundStageAsync(context, ct);
        response.HasPendingShortfall =
            context.Assignment.Status == CrabLotStockingAssignmentStatus.InProgress &&
            await HasPendingShortfallAsync(crabLotId, context.Assignment.Id,
                context.Assignment.TargetQuantity, response.Assignment.TargetQuantity,
                progress.RemainingQuantity, ct);

        if (context.Assignment.Status == CrabLotStockingAssignmentStatus.Completed)
        {
            var approved = await _uow.CrabLotStockingSummaries.FindAsync(s =>
                s.StockingAssignmentId == context.Assignment.Id &&
                s.Status == CrabLotStockingSummaryStatuses.Approved, ct);
            response.StockingApprovedAt = approved.Select(s => s.ReviewedAt).Max();
        }

        if (progress.RemainingQuantity == 0 && context.Assignment.StartedAt is DateTime startedAt)
        {
            var timestamps = _uow.Crabs.Query()
                .Where(crab => crab.CrabLotId == crabLotId &&
                    (crab.InitialStockingAssignmentId == context.Assignment.Id ||
                     crab.InitialStockingAssignmentId == null) && crab.StockedAt >= startedAt)
                .Select(crab => (DateTime?)crab.StockedAt);
            response.RegistrationCompletedAt = timestamps.Provider is IAsyncQueryProvider
                ? await timestamps.MaxAsync(ct)
                : timestamps.Max();
        }

        ct.ThrowIfCancellationRequested();

        return ApiResponse<CrabLotStockingDetailDto>
            .Ok(response);
    }

    /// <summary>
    /// Returns stocking assignments visible to the
    /// currently authenticated Manager or Staff.
    ///
    /// Candidate selection is scoped by actor identity.
    /// Every candidate must subsequently satisfy
    /// current task-specific read authorization.
    /// </summary>
    public Task<
        ApiResponse<IReadOnlyList<CrabLotStockingTaskDto>>>
        GetStockingTasksAsync(
            CancellationToken ct = default, Guid? lotId = null)
    {
        ct.ThrowIfCancellationRequested();

        return ExecuteStockingReadAsync(
            token => GetStockingTasksCoreAsync(lotId, token),
            ct);
    }

    /// <summary>
    /// Queries actor-scoped candidate assignments
    /// and returns only currently authorized tasks.
    ///
    /// Assignments that no longer satisfy current
    /// authorization are excluded from the result.
    ///
    /// Unexpected persistence or canonical integrity
    /// failures must not be silently suppressed.
    /// </summary>
    private async Task<
        ApiResponse<IReadOnlyList<CrabLotStockingTaskDto>>>
        GetStockingTasksCoreAsync(
            Guid? lotId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // 1. Establish current persisted actor
        // authorization before querying assignments.
        var actor =
            await _readAuthorizationGuard
                .RequireReadActorAsync(ct);

        var actorId = actor.Id;

        var assignments =
            _uow.CrabLotStockingAssignments.Query();

        if (assignments is null)
        {
            throw new InvalidOperationException(
                "The stocking assignment query is unavailable.");
        }

        // 2. Restrict candidate selection by
        // the current authenticated actor.
        //
        // Area membership alone must never establish
        // stocking task visibility.
        var scopedAssignments =
            actor.Role switch
            {
                UserRole.FarmManager =>
                    assignments.Where(assignment =>
                        assignment.AssignedByUserId ==
                            actorId),

                UserRole.FarmStaff =>
                    assignments.Where(assignment =>
                        (assignment.ActiveStaffUserIds == null && assignment.AssignedStaffUserId == actorId) ||
                        (assignment.ActiveStaffUserIds != null && assignment.ActiveStaffUserIds.Contains(actorId))),

                _ => throw AppException.Forbidden(
                    "The current account cannot access " +
                    "stocking tasks.")
            };

        if (lotId is Guid requestedLotId)
            scopedAssignments = scopedAssignments.Where(assignment => assignment.CrabLotId == requestedLotId);

        // 3. Load only candidate identity information.
        //
        // Full assignment and lot information is
        // loaded by the dedicated read authorization
        // guard before any DTO is produced.
        var candidateQuery =
            scopedAssignments
                .OrderByDescending(assignment =>
                    assignment.AssignedAt)
                .ThenBy(assignment =>
                    assignment.Id)
                .Select(assignment => new
                {
                    assignment.Id,
                    assignment.CrabLotId,
                    assignment.FarmingAreaId
                });

        var candidates =
            candidateQuery.Provider is IAsyncQueryProvider
                ? await candidateQuery.ToListAsync(ct)
                : candidateQuery.ToList();

        ct.ThrowIfCancellationRequested();

        if (candidates.Any(candidate =>
                candidate.Id == Guid.Empty ||
                candidate.CrabLotId == Guid.Empty))
        {
            throw AppException.Conflict(
                "The stocking task list contains invalid " +
                "persisted assignment identifiers.");
        }

        if (candidates.GroupBy(c => (c.CrabLotId, c.FarmingAreaId)).Any(g => g.Count() != 1))
            throw AppException.Conflict("Duplicate stocking assignment for the same area.");

        var stages = new Dictionary<Guid, string?>();
        var tasks =
            new List<CrabLotStockingTaskDto>(
                candidates.Count);

        // 4. Validate each candidate against current
        // task-specific authorization.
        //
        // Execute sequentially because all repository
        // operations use the same scoped UnitOfWork
        // and DbContext.
        foreach (var candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();

            AuthorizedCrabLotStockingReadContext context;

            try
            {
                context =
                    await _readAuthorizationGuard
                        .RequireReadAccessAsync(
                            candidate.CrabLotId,
                            ct, candidate.FarmingAreaId);
            }
            catch (AppException ex)
                when (ex.StatusCode is 403 or 404)
            {
                // The candidate may no longer be visible
                // because of current ownership, membership,
                // area scope, or resource availability.
                //
                // Do not expose unauthorized task details.
                continue;
            }

            if (context.Actor.Id != actorId ||
                context.Actor.Role != actor.Role)
            {
                throw AppException.Forbidden(
                    "The stocking task authorization " +
                    "context changed unexpectedly.");
            }

            if (context.Assignment.Id != candidate.Id ||
                context.CrabLotId != candidate.CrabLotId)
            {
                throw AppException.Conflict(
                    "The stocking task does not match " +
                    "the canonical assignment.");
            }

            // 5. Produce a lightweight DTO only after
            // all read authorization has succeeded.
            var progress =
                await LoadRegistrationProgressAsync(
                    context,
                    ct);

            var task = MapStockingTask(context, progress);
            if (!stages.TryGetValue(context.Lot.Id, out var stage))
            {
                stage = await ReadInboundStageAsync(context, ct);
                stages.Add(context.Lot.Id, stage);
            }
            task.InboundStage = stage;
            tasks.Add(task);
        }

        ct.ThrowIfCancellationRequested();

        IReadOnlyList<CrabLotStockingTaskDto> result =
            tasks.AsReadOnly();

        return ApiResponse<
            IReadOnlyList<CrabLotStockingTaskDto>>
            .Ok(result);
    }

    /// <summary>
    /// Executes a complete stocking read operation
    /// inside the existing serializable transaction
    /// infrastructure.
    ///
    /// The read operation must not call SaveChanges
    /// or perform domain mutations.
    ///
    /// Authorization and response mapping must remain
    /// inside the same consistent-read boundary.
    /// </summary>
    private async Task<ApiResponse<TResult>>
        ExecuteStockingReadAsync<TResult>(
            Func<
                CancellationToken,
                Task<ApiResponse<TResult>>
            > operation,
            CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(operation);

        ct.ThrowIfCancellationRequested();

        try
        {
            return await _uow.ExecuteSerializableAsync(
                operation,
                ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw AppException.Conflict(
                "The stocking information changed during " +
                "the read operation. Reload the current " +
                "stocking information and retry.");
        }
    }


/// <summary>
/// Loads registration progress for an authorized
/// existing stocking read operation.
/// </summary>
private async Task<CrabLotRegistrationProgress>
    LoadRegistrationProgressAsync(
        AuthorizedCrabLotStockingReadContext context,
        CancellationToken ct)
{
    ArgumentNullException.ThrowIfNull(context);

    EnsureAuthorizedReadMapping(context);

    var decision = await GetShortfallDecisionAsync(context.Assignment.Id, ct);
    return await LoadRegistrationProgressAsync(
        context.Lot.Id,
        decision?.TargetQuantity ?? context.Assignment.TargetQuantity,
        ct, context.Assignment.Id);
}

/// <summary>
/// Loads canonical registration progress.
///
/// The caller must establish authorization and
/// validate the canonical stocking assignment
/// before invoking this helper.
///
/// All registered crabs are counted regardless
/// of lifecycle status or current box occupancy.
/// </summary>
private async Task<CrabLotRegistrationProgress>
    LoadRegistrationProgressAsync(
        Guid crabLotId,
        int targetQuantity,
        CancellationToken ct,
        Guid? assignmentId = null)
{
    ct.ThrowIfCancellationRequested();

    if (crabLotId == Guid.Empty)
    {
        throw new ArgumentException(
            "Crab lot identifier is required.",
            nameof(crabLotId));
    }

    var allowLegacy = !assignmentId.HasValue || await _uow.CrabLotStockingAssignments.CountAsync(
        a => a.CrabLotId == crabLotId, ct) <= 1;
    var registeredQuantity =
        await _uow.Crabs.CountAsync(
            crab => crab.CrabLotId == crabLotId &&
                (!assignmentId.HasValue || crab.InitialStockingAssignmentId == assignmentId ||
                 (allowLegacy && crab.InitialStockingAssignmentId == null)),
            ct);

    return CrabLotRegistrationProgress.CreateAdjusted(
        targetQuantity,
        registeredQuantity);
}


    /// <summary>
    /// Maps an authorized stocking context to its
    /// detailed public response contract.
    ///
    /// No internal domain entities, authorization
    /// contexts, or historical inspection evidence
    /// are exposed to the caller.
    /// </summary>
    private async Task<string?> ReadInboundStageAsync(
        AuthorizedCrabLotStockingReadContext context, CancellationToken ct)
    {
        var assignments = await _uow.CrabLotStockingAssignments.FindAsync(
            assignment => assignment.CrabLotId == context.Lot.Id, ct);
        var links = await _uow.CrabLotAreas.FindAsync(area => area.CrabLotId == context.Lot.Id, ct);
        var plan = links.Where(area => area.PlannedQuantity > 0)
            .Select(area => new CrabLotAreaPlanDto(area.FarmingAreaId, area.PlannedQuantity!.Value)).ToArray();
        return InboundLotStage.Resolve(context.Lot.Status, plan, assignments,
            context.AcceptedInspection.TargetQuantity);
    }

    private static CrabLotStockingDetailDto
    MapStockingDetails(
        AuthorizedCrabLotStockingReadContext context,
        CrabLotRegistrationProgress progress)
    {
        ArgumentNullException.ThrowIfNull(context);

        EnsureAuthorizedReadMapping(context);

        var lot = context.Lot;
        var assignment = MapAssignment(context.Assignment);
        assignment.TargetQuantity = progress.TargetQuantity;

        return new CrabLotStockingDetailDto
        {
            CrabLotId =
                lot.Id,

            LotCode =
                lot.LotCode,

            LotStatus =
                lot.Status,

            StockedAt =
                lot.StockedAt,

            ClosedAt =
                lot.ClosedAt,

            LotConcurrencyVersion =
                lot.ConcurrencyVersion,

            Assignment =
                assignment,

            RegisteredQuantity =
    progress.RegisteredQuantity,

RemainingQuantity =
    progress.RemainingQuantity,

            IsResponsibleManager =
                context.IsResponsibleManager,

            IsAssignedStaff =
                context.IsAssignedStaff
        };
    }

    /// <summary>
    /// Maps an authorized stocking context to a
    /// lightweight task summary.
    ///
    /// Task summaries include the concurrency versions
    /// required by subsequent mutation requests.
    /// </summary>
    private static CrabLotStockingTaskDto
    MapStockingTask(
        AuthorizedCrabLotStockingReadContext context,
        CrabLotRegistrationProgress progress)
    {
        ArgumentNullException.ThrowIfNull(context);

        EnsureAuthorizedReadMapping(context);

        var lot = context.Lot;

        var assignment = context.Assignment;

        return new CrabLotStockingTaskDto
        {
            AssignmentId =
                assignment.Id,

            CrabLotId =
                lot.Id,

            LotCode =
                lot.LotCode,

            LotStatus =
                lot.Status,

            InspectionReportId =
                assignment.InspectionReportId,

            FarmingAreaId =
                assignment.FarmingAreaId,

            ResponsibleManagerId =
                assignment.AssignedByUserId,

            AssignedStaffUserId = assignment.AssignedStaffUserId,
            ActiveStaffUserIds = assignment.ActiveStaffUserIds ?? [assignment.AssignedStaffUserId],

            TargetQuantity =
    progress.TargetQuantity,

RegisteredQuantity =
    progress.RegisteredQuantity,

RemainingQuantity =
    progress.RemainingQuantity,

            AssignmentStatus =
                assignment.Status.ToString(),

            AssignedAt =
                assignment.AssignedAt,

            StartedAt =
                assignment.StartedAt,

            StockedAt =
                lot.StockedAt,

            ClosedAt =
                lot.ClosedAt,

            LotConcurrencyVersion =
                lot.ConcurrencyVersion,

            AssignmentConcurrencyVersion =
                assignment.ConcurrencyVersion,

            UpdatedAt =
                assignment.UpdatedAt,

            IsResponsibleManager =
                context.IsResponsibleManager,

            IsAssignedStaff =
                context.IsAssignedStaff
        };
    }

    /// <summary>
    /// Performs defensive consistency validation
    /// before producing an authorized read response.
    ///
    /// This method does not establish authorization
    /// independently from the dedicated read guard.
    /// </summary>
    private static void EnsureAuthorizedReadMapping(
        AuthorizedCrabLotStockingReadContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!context.IsResponsibleManager &&
            !context.IsAssignedStaff)
        {
            throw new InvalidOperationException(
                "The stocking read response does not " +
                "contain an authorized actor.");
        }

        if (context.Actor.Id == Guid.Empty ||
            context.FarmAdministratorId == Guid.Empty ||
            context.Lot.Id == Guid.Empty ||
            context.Assignment.Id == Guid.Empty ||
            context.Assignment.CrabLotId !=
                context.Lot.Id ||
            context.Assignment.InspectionReportId !=
                context.AcceptedInspection.InspectionReportId ||
            context.Assignment.AssignedByUserId !=
                context.ResponsibleManager.Id ||
            context.Assignment.AssignedByUserId !=
                context.AcceptedInspection.ResponsibleManagerId ||
            context.Assignment.TargetQuantity <= 0)
        {
            throw new InvalidOperationException(
                "The stocking read response contains " +
                "inconsistent canonical information.");
        }
    }


}

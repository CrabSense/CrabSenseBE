
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Domain.Rules;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Represents a crab lot with validated canonical
/// stocking eligibility and accepted inspection context.
///
/// Actor authorization, assignment lifecycle, expected
/// concurrency versions, registration target, and
/// physical capacity must be validated separately.
/// </summary>
internal sealed record EligibleCrabLotStockingContext(
    CrabLot Lot,
    AcceptedCrabLotInspectionContext AcceptedInspection,
    IReadOnlyDictionary<Guid, int>? AreaTargets = null)
{
    public Guid CrabLotId =>
        Lot.Id;

    public Guid InspectionReportId =>
        AcceptedInspection.InspectionReportId;

    public Guid ResponsibleManagerId =>
        AcceptedInspection.ResponsibleManagerId;

    public int TargetQuantity =>
        AcceptedInspection.TargetQuantity;

    public int TargetForArea(Guid areaId) =>
        AreaTargets is null ? TargetQuantity :
        AreaTargets.TryGetValue(areaId, out var quantity) ? quantity :
        throw AppException.Conflict("Khu chưa có số lượng phân bổ hợp lệ.");
}

/// <summary>
/// Enforces common crab lot eligibility requirements before
/// stocking assignment creation, reassignment, or Start Stocking.
///
/// This guard does not authorize the current actor, reserve
/// boxes, create stocking assignments, or modify persisted state.
///
/// Mutation-related validation must execute inside the
/// caller's existing serializable transaction.
/// </summary>
internal sealed class CrabLotStockingEligibilityGuard
{
    private readonly IUnitOfWork _uow;

    private readonly CrabLotAcceptedInspectionResolver
        _inspectionResolver;

    public CrabLotStockingEligibilityGuard(
        IUnitOfWork uow)
    {
        _uow = uow
            ?? throw new ArgumentNullException(nameof(uow));

        _inspectionResolver =
            new CrabLotAcceptedInspectionResolver(uow);
    }

    /// <summary>
    /// Resolves the validated pre-start stocking context.
    ///
    /// Requires an open, unstocked Allocating lot with
    /// a valid canonical accepted Good inspection and
    /// no previously registered crabs.
    /// </summary>
    public async Task<EligibleCrabLotStockingContext>
        RequirePreStartEligibilityAsync(
            CrabLot lot,
            CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lot);

        ct.ThrowIfCancellationRequested();

        // Resolve the persisted plan before allowing another area to start.

        // Version advancement is validated by the mutation service.
        // An identical reassignment may complete without changing
        // the persisted lot concurrency version.

        var acceptedInspection =
            await _inspectionResolver.ResolveAsync(
                lot,
                ct);

        if (acceptedInspection.CrabLotId != lot.Id ||
            acceptedInspection.InspectionAssignmentId ==
                Guid.Empty ||
            acceptedInspection.InspectionReportId ==
                Guid.Empty ||
            acceptedInspection.ResponsibleManagerId ==
                Guid.Empty ||
            acceptedInspection.TargetQuantity <= 0)
        {
            throw AppException.Conflict(
                "The accepted inspection does not provide a valid stocking context.");
        }

        ct.ThrowIfCancellationRequested();

        var targets = await ResolveAreaTargetsAsync(lot.Id, acceptedInspection, ct);
        if (targets is not null && lot.StockedAt.HasValue)
        {
            if (lot.Id == Guid.Empty || lot.ClosedAt.HasValue ||
                lot.Status != CrabLotStatuses.Allocating ||
                lot.StockedAt.Value == default || lot.StockedAt.Value.Kind != DateTimeKind.Utc ||
                lot.StockedAt.Value < acceptedInspection.Report.ReviewedAt)
                throw AppException.Conflict("Lô không đủ điều kiện thực hiện khu tiếp theo.");
            var assignments = (await _uow.CrabLotStockingAssignments.FindAsync(
                a => a.CrabLotId == lot.Id, ct)).Select(a => a.Id).ToArray();
            if (await _uow.Crabs.AnyAsync(c => c.CrabLotId == lot.Id &&
                (!c.InitialStockingAssignmentId.HasValue ||
                 !assignments.Contains(c.InitialStockingAssignmentId.Value)), ct))
                throw AppException.Conflict("Cần đối chiếu cua cũ chưa xác định nhiệm vụ.");
        }
        else
        {
            EnsurePreStartLotState(lot);
            await EnsureNoExistingCrabsAsync(lot.Id, ct);
        }
        return new EligibleCrabLotStockingContext(lot, acceptedInspection, targets);
    }

    /// <summary>
/// Resolves canonical stocking eligibility after stocking
/// has started.
///
/// Previously registered crabs are permitted. Registration
/// target enforcement is performed separately for each
/// registration operation.
///
/// This method does not establish actor authorization,
/// validate assignment lifecycle, or modify persisted state.
/// </summary>
public async Task<EligibleCrabLotStockingContext>
    RequireActiveEligibilityAsync(
        CrabLot lot,
        CancellationToken ct = default)
{
    ArgumentNullException.ThrowIfNull(lot);

    ct.ThrowIfCancellationRequested();

    if (lot.Id == Guid.Empty)
    {
        throw AppException.Conflict(
            "The crab lot identifier is invalid.");
    }

    if (lot.ClosedAt.HasValue)
    {
        throw AppException.Conflict(
            "A closed crab lot cannot participate " +
            "in stocking registration.");
    }

    if (!string.Equals(
            lot.Status,
            CrabLotStatuses.Allocating,
            StringComparison.Ordinal))
    {
        throw AppException.Conflict(
            "Registration requires a crab lot " +
            "in the Allocating state.");
    }

    if (lot.StockedAt is not DateTime stockedAt ||
        stockedAt == default ||
        stockedAt.Kind != DateTimeKind.Utc)
    {
        throw AppException.Conflict(
            "Registration requires valid started " +
            "stocking information.");
    }

    if (lot.Quantity <= 0 ||
        lot.DeadOnArrival < 0 ||
        lot.DeadOnArrival > lot.Quantity)
    {
        throw AppException.Conflict(
            "The crab lot contains invalid " +
            "declared inbound quantities.");
    }

    var acceptedInspection =
        await _inspectionResolver.ResolveAsync(
            lot,
            ct);

    if (acceptedInspection.CrabLotId != lot.Id ||
        acceptedInspection.InspectionAssignmentId ==
            Guid.Empty ||
        acceptedInspection.InspectionReportId ==
            Guid.Empty ||
        acceptedInspection.ResponsibleManagerId ==
            Guid.Empty ||
        acceptedInspection.TargetQuantity <= 0)
    {
        throw AppException.Conflict(
            "The accepted inspection does not provide " +
            "a valid stocking registration context.");
    }

    if (acceptedInspection.Report.ReviewedAt
            is not DateTime reviewedAt ||
        stockedAt < reviewedAt)
    {
        throw AppException.Conflict(
            "Stocking cannot start before the canonical " +
            "inspection report has been accepted.");
    }

    ct.ThrowIfCancellationRequested();

    return new EligibleCrabLotStockingContext(
        lot, acceptedInspection,
        await ResolveAreaTargetsAsync(lot.Id, acceptedInspection, ct));
}


    internal async Task<IReadOnlyDictionary<Guid, int>?> ResolveAreaTargetsAsync(
        Guid lotId, AcceptedCrabLotInspectionContext accepted, CancellationToken ct)
    {
        var acceptedQuantity = accepted.TargetQuantity;
        var links = (await _uow.CrabLotAreas.FindAsync(a => a.CrabLotId == lotId, ct)).ToList();
        var inspections = (await _uow.CrabLotAreaInspections.FindAsync(x => x.CrabLotId == lotId, ct)).ToList();
        if (inspections.Any(x => x.Disposition is not null))
        {
            if (inspections.Count != links.Count || inspections.Any(x => x.Status != "Accepted" ||
                x.Disposition is null || x.AcceptedLiveQuantity is null or < 0 ||
                !links.Any(a => a.FarmingAreaId == x.FarmingAreaId)) ||
                inspections.Select(x => x.FarmingAreaId).Distinct().Count() != inspections.Count ||
                inspections.Sum(x => (long)(x.AcceptedLiveQuantity ?? 0)) != acceptedQuantity)
                throw AppException.Conflict("Số cua tiếp nhận theo khu chưa hợp lệ.");
            return inspections.Where(x => x.AcceptedLiveQuantity > 0)
                .ToDictionary(x => x.FarmingAreaId, x => x.AcceptedLiveQuantity!.Value);
        }
        var planned = links.Where(a => a.PlannedQuantity is > 0).ToList();
        if (planned.Count == 0 && (accepted.Report.AcceptedQuantity.HasValue ||
            (links.Count > 0 && links.All(link => link.PlannedQuantity == 0))))
            throw AppException.Conflict("Hãy lưu phân bổ cua theo khu trước khi phân công thả cua.");

        // Historical single-area lots retain their original stocking target.
        if (!accepted.Report.AcceptedQuantity.HasValue && planned.Count <= 1) return null;
        if (planned.Select(a => a.FarmingAreaId).Distinct().Count() != planned.Count ||
            planned.Sum(a => (long)a.PlannedQuantity!.Value) != acceptedQuantity)
            throw AppException.Conflict("Số cua sau kiểm tra khác kế hoạch nhiều khu. Cần đối chiếu phân bổ trước khi giao nhiệm vụ.");
        return planned.ToDictionary(a => a.FarmingAreaId, a => a.PlannedQuantity!.Value);
    }

    /// <summary>
    /// Validates common pre-start lot lifecycle conditions.
    ///
    /// The canonical Allocating status is required.
    /// Legacy status aliases do not establish eligibility
    /// for the new stocking authorization workflow.
    /// </summary>
    private static void EnsurePreStartLotState(
        CrabLot lot)
    {
        if (lot.Id == Guid.Empty)
        {
            throw AppException.Conflict(
                "The crab lot identifier is invalid.");
        }

        if (lot.ClosedAt.HasValue)
        {
            throw AppException.Conflict(
                "A closed crab lot cannot participate in stocking operations.");
        }

        if (lot.StockedAt.HasValue)
        {
            throw AppException.Conflict(
                "Stocking has already started for this crab lot.");
        }

        if (lot.Status is not (CrabLotStatuses.PendingStocking or CrabLotStatuses.Allocating))
        {
            throw AppException.Conflict(
                "Stocking requires a crab lot in the Allocating state.");
        }

        if (lot.Status == CrabLotStatuses.Allocating && !CrabLotWorkflowRules.CanStartStocking(lot))
        {
            throw AppException.Conflict(
                "The crab lot is not eligible for stocking.");
        }

        if (lot.Quantity <= 0 ||
            lot.DeadOnArrival < 0 ||
            lot.DeadOnArrival > lot.Quantity)
        {
            throw AppException.Conflict(
                "The crab lot contains invalid declared inbound quantities.");
        }
    }

    /// <summary>
    /// Prevents legacy crab registration activity from
    /// bypassing the new stocking authorization workflow.
    /// </summary>
    private async Task EnsureNoExistingCrabsAsync(
        Guid crabLotId,
        CancellationToken ct)
    {
        var hasRegisteredCrabs =
            await _uow.Crabs.AnyAsync(
                crab => crab.CrabLotId == crabLotId,
                ct);

        if (hasRegisteredCrabs)
        {
            throw AppException.Conflict(
                "The crab lot already contains registered crabs. " +
                "Existing registration activity must be resolved before stocking.");
        }
    }

    /// <summary>
    /// Validates the application-managed unsigned lot
    /// concurrency version before a stocking mutation.
    ///
    /// This method does not advance the version.
    /// </summary>
    internal static void EnsureLotVersionCanAdvance(
        CrabLot lot)
    {
        ArgumentNullException.ThrowIfNull(lot);

        if (lot.ConcurrencyVersion == uint.MaxValue)
        {
            throw AppException.Conflict(
                "The crab lot concurrency version cannot be advanced.");
        }
    }
}

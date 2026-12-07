
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Services;

public sealed partial class CrabLotStockingService
{
    /// <summary>
    /// Returns the currently authorized working
    /// stocking summary and its computed validity.
    ///
    /// The entire operation executes within the
    /// existing consistent-read boundary.
    /// </summary>
    public Task<ApiResponse<CrabLotStockingSummaryReviewDto>>
        GetStockingSummaryAsync(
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
                GetStockingSummaryCoreAsync(
                    crabLotId,
                    transactionCt),
            ct);
    }

    /// <summary>
    /// Resolves authorization, registration progress,
    /// persisted summary identity, and dynamic validity
    /// inside one consistent transaction boundary.
    /// </summary>
    private async Task<
        ApiResponse<CrabLotStockingSummaryReviewDto>>
        GetStockingSummaryCoreAsync(
            Guid crabLotId,
            CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // Establish current persisted authorization
        // before accessing summary or registration data.
        var context =
            await _summaryReadAuthorizationGuard
                .RequireReadAccessAsync(
                    crabLotId,
                    ct);

        EnsureAuthorizedSummaryReadMapping(context);

        var lot = context.Lot;

        var assignment = context.Assignment;

        var displayNames = await LoadSummaryDisplayNamesAsync(context, ct);

        // Historical registration progress is
        // independent of current crab lifecycle state.
        var progress =
            await LoadRegistrationProgressAsync(
                lot.Id,
                assignment.TargetQuantity,
                ct);

        // Resolve every summary related to either
        // the authorized lot or canonical assignment.
        var existingSummaries = (
            await _uow.CrabLotStockingSummaries.FindAsync(
                item =>
                    item.CrabLotId == lot.Id ||
                    item.StockingAssignmentId ==
                        assignment.Id,
                ct))
            .ToArray();

        var evaluatedAt = DateTime.UtcNow;

        CrabLotStockingSummaryRevisionContext revisions;

        try
        {
            revisions =
                CrabLotStockingSummaryRevisionResolver.Resolve(
                    lot,
                    assignment,
                    existingSummaries);
        }
        catch (AppException exception)
            when (exception.StatusCode == 409)
        {
            // Preserve the existing invalid-response contract.
            // Never expose metadata from an unverified revision.
            var invalid =
                CrabLotStockingSummaryValidityResult.Invalid(
                    CrabLotStockingSummaryValidityIssue
                        .SummaryIdentityMismatch,
                    "The crab lot contains inconsistent " +
                    "stocking summary revision records.",
                    evaluatedAt);

            return ApiResponse<
                CrabLotStockingSummaryReviewDto>.Ok(
                    MapStockingSummaryReview(
                        context,
                        progress,
                        displayNames,
                        hasSummary: existingSummaries.Length != 0,
                        summary: null,
                        validity: invalid));
        }

        var current =
            ResolveCurrentSummaryForRead(revisions);

        CrabLotStockingSummaryValidityResult validity;

        if (revisions.ApprovedSummary is not null)
        {
            // Approval is a persisted historical decision.
            // Do not reinterpret it as a working draft or
            // revalidate its current source fingerprint.
            validity =
                CrabLotStockingSummaryValidityResult
                    .Ineligible(evaluatedAt);
        }
        else
        {
            var sourceResolver =
                new CrabLotStockingSummarySourceResolver(_uow);

            validity = revisions.PendingSubmission is not null
                ? await CrabLotStockingSummaryValidator
                    .EvaluateSubmittedAsync(
                        lot,
                        assignment,
                        current,
                        sourceResolver,
                        evaluatedAt,
                        ct)
                : await CrabLotStockingSummaryValidator
                    .EvaluateAsync(
                        lot,
                        assignment,
                        current,
                        sourceResolver,
                        evaluatedAt,
                        ct);
        }

        CrabLotStockingSummaryDto? summaryDto = null;

        // Only a validated current payload may be exposed.
        // Invalid and historical payloads remain unparsed.
        if (current is not null &&
            (validity.IsValid || validity.IsStale))
        {
            summaryDto =
                MapStockingSummary(
                    current,
                    lot,
                    assignment,
                    progress.TargetQuantity,
                    progress.RemainingQuantity,
                    validity.IsStale);
        }

        var response =
            MapStockingSummaryReview(
                context,
                progress,
                displayNames,
                hasSummary: current is not null,
                summary: summaryDto,
                validity: validity);

        response.CurrentSummaryMetadata =
            current is null
                ? null
                : MapStockingSummaryRevisionMetadata(current);

        var latestRejected = revisions.History
            .LastOrDefault(item =>
                item.Status ==
                    CrabLotStockingSummaryStatuses.Rejected);

        response.LatestRejectedSummaryMetadata =
            latestRejected is null
                ? null
                : MapStockingSummaryRevisionMetadata(
                    latestRejected);

        response.HistoryCount = revisions.History.Count;

        // A pending revision cannot be regenerated until
        // the responsible Manager has rejected it.
        if (revisions.PendingSubmission is not null ||
            revisions.ApprovedSummary is not null)
        {
            response.Validity.RequiresRegeneration = false;
        }

        ct.ThrowIfCancellationRequested();

        return ApiResponse<
            CrabLotStockingSummaryReviewDto>.Ok(response);
    }

    /// <summary>
    /// Performs defensive consistency checks on
    /// an already authorized summary read context.
    ///
    /// This method does not independently grant
    /// read or mutation authorization.
    /// </summary>
    private static void EnsureAuthorizedSummaryReadMapping(
        AuthorizedCrabLotStockingSummaryReadContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!context.IsAssignedStaff &&
            !context.IsResponsibleManager &&
            !context.IsOwningFarmAdministrator)
        {
            throw new InvalidOperationException(
                "The summary read response does not " +
                "contain an authorized actor.");
        }

        var lot = context.Lot;

        var assignment = context.Assignment;

        var inspection =
            context.AcceptedInspection;

        if (context.Actor.Id == Guid.Empty ||

            context.FarmAdministratorId ==
                Guid.Empty ||

            lot.Id == Guid.Empty ||

            assignment.Id == Guid.Empty ||

            assignment.CrabLotId != lot.Id ||

            assignment.FarmingAreaId ==
                Guid.Empty ||

            assignment.AssignedByUserId ==
                Guid.Empty ||

            assignment.AssignedStaffUserId ==
                Guid.Empty ||

            assignment.AssignedByUserId ==
                assignment.AssignedStaffUserId ||

            assignment.InspectionReportId !=
                inspection.InspectionReportId ||

            inspection.CrabLotId != lot.Id ||

            assignment.AssignedByUserId !=
                inspection.ResponsibleManagerId ||

            assignment.TargetQuantity !=
                inspection.TargetQuantity ||

            assignment.TargetQuantity <= 0)
        {
            throw new InvalidOperationException(
                "The summary read response contains " +
                "inconsistent canonical information.");
        }
    }

    /// <summary>
    /// Maps an authorized summary read result.
    ///
    /// Invalid and ineligible summaries are
    /// represented without their persisted snapshot.
    /// </summary>
    private async Task<SummaryDisplayNames> LoadSummaryDisplayNamesAsync(
        AuthorizedCrabLotStockingSummaryReadContext context,
        CancellationToken ct)
    {
        var area = await _uow.FarmingAreas.GetByIdAsync(
            context.FarmingAreaId,
            ct);
        var manager = await _uow.Users.GetByIdAsync(
            context.ResponsibleManagerId,
            ct);
        var staff = await _uow.Users.GetByIdAsync(
            context.AssignedStaffUserId,
            ct);

        return new SummaryDisplayNames(
            LotName: string.IsNullOrWhiteSpace(context.Lot.Name)
                ? context.Lot.LotCode
                : context.Lot.Name.Trim(),
            FarmingAreaName: area is null
                ? null
                : string.IsNullOrWhiteSpace(area.Name)
                    ? area.Code
                    : $"{area.Code} — {area.Name}",
            ResponsibleManagerName: manager is null
                ? null
                : string.IsNullOrWhiteSpace(manager.FullName)
                    ? manager.Username
                    : manager.FullName.Trim(),
            AssignedStaffName: staff is null
                ? null
                : string.IsNullOrWhiteSpace(staff.FullName)
                    ? staff.Username
                    : staff.FullName.Trim());
    }

    private sealed record SummaryDisplayNames(
        string LotName,
        string? FarmingAreaName,
        string? ResponsibleManagerName,
        string? AssignedStaffName);

    private static CrabLotStockingSummaryReviewDto
        MapStockingSummaryReview(
            AuthorizedCrabLotStockingSummaryReadContext context,
            CrabLotRegistrationProgress progress,
            SummaryDisplayNames displayNames,
            bool hasSummary,
            CrabLotStockingSummaryDto? summary,
            CrabLotStockingSummaryValidityResult validity)
    {
        EnsureAuthorizedSummaryReadMapping(context);

        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(validity);

        var canExposeSummary =
            validity.IsValid || validity.IsStale;

        if (canExposeSummary &&
            (!hasSummary || summary is null))
        {
            throw new InvalidOperationException(
                "A valid or stale summary response " +
                "requires a safe summary payload.");
        }

        if (!canExposeSummary && summary is not null)
        {
            throw new InvalidOperationException(
                "An invalid or ineligible summary " +
                "must not expose snapshot data.");
        }

        if (validity.Status ==
                CrabLotStockingSummaryValidityStatus.Missing &&
            hasSummary)
        {
            throw new InvalidOperationException(
                "A missing summary response cannot " +
                "contain a persisted summary.");
        }

        var lot = context.Lot;

        var assignment = context.Assignment;

        return new CrabLotStockingSummaryReviewDto
        {
            CrabLotId =
                lot.Id,

            StockingAssignmentId =
                assignment.Id,

            InspectionReportId =
                assignment.InspectionReportId,

            FarmingAreaId =
                assignment.FarmingAreaId,

            ResponsibleManagerId =
                assignment.AssignedByUserId,

            AssignedStaffUserId =
                assignment.AssignedStaffUserId,

            LotName = displayNames.LotName,

            FarmingAreaName = displayNames.FarmingAreaName,

            ResponsibleManagerName = displayNames.ResponsibleManagerName,

            AssignedStaffName = displayNames.AssignedStaffName,

            TargetQuantity =
                progress.TargetQuantity,

            RegisteredQuantity =
                progress.RegisteredQuantity,

            RemainingQuantity =
                progress.RemainingQuantity,

            HasSummary =
                hasSummary,

            Summary =
                summary,

            Validity =
                CrabLotStockingSummaryValidityMapper
                    .Map(validity),

            LotStatus =
                lot.Status,

            AssignmentStatus =
                assignment.Status.ToString(),

            StockedAt =
                lot.StockedAt,

            ClosedAt =
                lot.ClosedAt,

            LotConcurrencyVersion =
                lot.ConcurrencyVersion,

            AssignmentConcurrencyVersion =
                assignment.ConcurrencyVersion
        };
    }

    /// <summary>
    /// Returns all canonical revision metadata using
    /// the same persisted authorization as current reads.
    /// </summary>
    public Task<ApiResponse<CrabLotStockingSummaryHistoryDto>>
        GetStockingSummaryHistoryAsync(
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
                GetStockingSummaryHistoryCoreAsync(
                    crabLotId,
                    transactionCt),
            ct);
    }

    private async Task<
        ApiResponse<CrabLotStockingSummaryHistoryDto>>
        GetStockingSummaryHistoryCoreAsync(
            Guid crabLotId,
            CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // Establish authorization before loading history.
        var context =
            await _summaryReadAuthorizationGuard
                .RequireReadAccessAsync(
                    crabLotId,
                    ct);

        EnsureAuthorizedSummaryReadMapping(context);

        var lot = context.Lot;
        var assignment = context.Assignment;

        // Resolve all related records, including conflicting
        // references that must not be silently filtered out.
        var existingSummaries = (
            await _uow.CrabLotStockingSummaries.FindAsync(
                item =>
                    item.CrabLotId == lot.Id ||
                    item.StockingAssignmentId == assignment.Id,
                ct))
            .ToArray();

        // An inconsistent history must fail closed.
        // Do not expose a partially validated history.
        var revisions =
            CrabLotStockingSummaryRevisionResolver.Resolve(
                lot,
                assignment,
                existingSummaries);

        var current =
            ResolveCurrentSummaryForRead(revisions);

        var metadata = revisions.History
            .Select(MapStockingSummaryRevisionMetadata)
            .ToArray();

        var response =
            new CrabLotStockingSummaryHistoryDto
            {
                CrabLotId = lot.Id,

                StockingAssignmentId = assignment.Id,

                FarmingAreaId = assignment.FarmingAreaId,

                ResponsibleManagerId =
                    assignment.AssignedByUserId,

                AssignedStaffUserId =
                    assignment.AssignedStaffUserId,

                LotStatus = lot.Status,

                AssignmentStatus =
                    assignment.Status.ToString(),

                LotConcurrencyVersion =
                    lot.ConcurrencyVersion,

                AssignmentConcurrencyVersion =
                    assignment.ConcurrencyVersion,

                CurrentSummaryId = current?.Id,

                HistoryCount = metadata.Length,

                Revisions = Array.AsReadOnly(metadata)
            };

        ct.ThrowIfCancellationRequested();

        return ApiResponse<
            CrabLotStockingSummaryHistoryDto>.Ok(response);
    }

    /// <summary>
    /// Selects the current revision from an already
    /// validated canonical revision context.
    ///
    /// Rejected revisions are historical records only.
    /// </summary>
    private static CrabLotStockingSummary?
        ResolveCurrentSummaryForRead(
            CrabLotStockingSummaryRevisionContext revisions)
    {
        ArgumentNullException.ThrowIfNull(revisions);

        return revisions.WorkingDraft ??
            revisions.PendingSubmission ??
            revisions.ApprovedSummary;
    }

    /// <summary>
    /// Maps metadata only. The caller must establish
    /// canonical identity and read authorization first.
    ///
    /// This method does not parse persisted snapshots
    /// or evaluate current registration source integrity.
    /// </summary>
    private static CrabLotStockingSummaryRevisionMetadataDto
        MapStockingSummaryRevisionMetadata(
            CrabLotStockingSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);

        return new CrabLotStockingSummaryRevisionMetadataDto
        {
            SummaryId = summary.Id,

            Revision = summary.Revision,

            Status = summary.Status,

            ConcurrencyVersion =
                summary.ConcurrencyVersion,

            GeneratedByUserId =
                summary.GeneratedByUserId,

            GeneratedAt = summary.GeneratedAt,

            SubmittedByUserId =
                summary.SubmittedByUserId,

            SubmittedAt = summary.SubmittedAt,

            ReviewedByUserId =
                summary.ReviewedByUserId,

            ReviewedAt = summary.ReviewedAt,

            ReviewNotes = summary.ReviewNotes,

            InvalidatedAt = summary.InvalidatedAt,

            CreatedAt = summary.CreatedAt,

            UpdatedAt = summary.UpdatedAt
        };
    }
}


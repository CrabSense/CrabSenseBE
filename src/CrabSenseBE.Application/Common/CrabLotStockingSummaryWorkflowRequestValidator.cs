using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Entities;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Captures validated request values before the caller
/// enters the serializable workflow mutation boundary.
///
/// This context does not establish authorization,
/// persisted concurrency equality or summary validity.
/// </summary>
internal sealed record
    ValidatedCrabLotStockingSummaryWorkflowRequest(
        Guid CrabLotId,
        Guid SummaryId,
        uint ExpectedLotVersion,
        long ExpectedAssignmentVersion,
        long ExpectedSummaryVersion,
        string? ReviewNotes);

/// <summary>
/// Validates submission and review request contracts
/// independently of ASP.NET Core model validation.
///
/// The caller remains responsible for persisted
/// authorization, workflow state, canonical revision
/// resolution and transaction coordination.
/// </summary>
internal static class
    CrabLotStockingSummaryWorkflowRequestValidator
{
    internal static
        ValidatedCrabLotStockingSummaryWorkflowRequest
        ValidateSubmission(
            Guid crabLotId,
            Guid summaryId,
            SubmitCrabLotStockingSummaryRequest? request)
    {
        if (request is null)
        {
            throw AppException.BadRequest(
                "A stocking summary submission request " +
                "is required.");
        }

        return ValidateCore(
            crabLotId,
            summaryId,
            request.ExpectedLotVersion,
            request.ExpectedAssignmentVersion,
            request.ExpectedSummaryVersion,
            reviewNotes: null,
            requiresRejectionReason: false);
    }

    internal static
        ValidatedCrabLotStockingSummaryWorkflowRequest
        ValidateApproval(
            Guid crabLotId,
            Guid summaryId,
            ApproveCrabLotStockingSummaryRequest? request)
    {
        if (request is null)
        {
            throw AppException.BadRequest(
                "A stocking summary approval request " +
                "is required.");
        }

        return ValidateCore(
            crabLotId,
            summaryId,
            request.ExpectedLotVersion,
            request.ExpectedAssignmentVersion,
            request.ExpectedSummaryVersion,
            request.ReviewNotes,
            requiresRejectionReason: false);
    }

    internal static
        ValidatedCrabLotStockingSummaryWorkflowRequest
        ValidateRejection(
            Guid crabLotId,
            Guid summaryId,
            RejectCrabLotStockingSummaryRequest? request)
    {
        if (request is null)
        {
            throw AppException.BadRequest(
                "A stocking summary rejection request " +
                "is required.");
        }

        return ValidateCore(
            crabLotId,
            summaryId,
            request.ExpectedLotVersion,
            request.ExpectedAssignmentVersion,
            request.ExpectedSummaryVersion,
            request.RejectionReason,
            requiresRejectionReason: true);
    }

    private static
        ValidatedCrabLotStockingSummaryWorkflowRequest
        ValidateCore(
            Guid crabLotId,
            Guid summaryId,
            uint? expectedLotVersion,
            long? expectedAssignmentVersion,
            long? expectedSummaryVersion,
            string? reviewNotes,
            bool requiresRejectionReason)
    {
        if (crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot identifier is required.");
        }

        if (summaryId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Stocking summary identifier is required.");
        }

        if (!expectedLotVersion.HasValue ||
            !expectedAssignmentVersion.HasValue ||
            !expectedSummaryVersion.HasValue)
        {
            throw AppException.BadRequest(
                "All three expected concurrency versions " +
                "are required.");
        }

        if (expectedAssignmentVersion.Value < 0L ||
            expectedSummaryVersion.Value < 0L)
        {
            throw AppException.BadRequest(
                "Expected concurrency versions " +
                "cannot be negative.");
        }

        if (requiresRejectionReason &&
            string.IsNullOrWhiteSpace(reviewNotes))
        {
            throw AppException.BadRequest(
                "A nonblank rejection reason is required.");
        }

        if (reviewNotes is not null &&
            reviewNotes.Length >
                CrabLotStockingSummary.MaxReviewNotesLength)
        {
            var field = requiresRejectionReason
                ? "Rejection reason"
                : "Review notes";

            throw AppException.BadRequest(
                $"{field} cannot exceed " +
                $"{CrabLotStockingSummary.MaxReviewNotesLength} " +
                "characters.");
        }

        var normalizedNotes =
            string.IsNullOrWhiteSpace(reviewNotes)
                ? null
                : reviewNotes.Trim();

        return new
            ValidatedCrabLotStockingSummaryWorkflowRequest(
                crabLotId,
                summaryId,
                expectedLotVersion.Value,
                expectedAssignmentVersion.Value,
                expectedSummaryVersion.Value,
                normalizedNotes);
    }
}

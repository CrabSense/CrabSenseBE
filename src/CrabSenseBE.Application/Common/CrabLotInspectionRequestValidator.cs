
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Validated and normalized input for a direct Manager inspection.
///
/// Evidence URL ownership and authorization must still be
/// verified before creating the inspection report.
/// </summary>
internal sealed record ValidatedDirectCrabLotInspectionRequest(
    int ActualQuantity,
    int ActualDeadOnArrival,
    CrabLotInspectionResult Result,
    string? ConditionNotes,
    string? RejectionReason,
    IReadOnlyList<string> EvidenceUrls,
    int? HealthyQuantity,
    int? WeakQuantity,
    int? InjuredQuantity,
    int? AcceptedQuantity);

/// <summary>
/// Validated input for creating a delegated inspection assignment.
/// </summary>
internal sealed record ValidatedAssignCrabLotInspectionRequest(
    Guid StaffUserId,
    string? Notes);

/// <summary>
/// Validated input for reassigning a delegated inspection.
/// </summary>
internal sealed record ValidatedReassignCrabLotInspectionRequest(
    Guid StaffUserId,
    string? Notes,
    long ExpectedAssignmentVersion);

/// <summary>
/// Represents validated and normalized input for submitting
/// a new Staff inspection report revision.
///
/// Evidence ownership and current assignment authorization
/// must still be verified inside the mutation transaction.
/// </summary>
internal sealed record ValidatedSubmitCrabLotInspectionReportRequest(
    int ActualQuantity,
    int ActualDeadOnArrival,
    CrabLotInspectionResult Result,
    string? ConditionNotes,
    string? RejectionReason,
    IReadOnlyList<string> EvidenceUrls,
    long ExpectedAssignmentVersion,
    Guid? PreviousReportId);

/// <summary>
/// Represents a validated Staff inspection review action.
///
/// This application-level enum is not persisted
/// as a database workflow status.
/// </summary>
internal enum CrabLotInspectionReviewAction
{
    Accept = 1,
    RequestChanges = 2
}

/// <summary>
/// Represents validated and normalized input for reviewing
/// the latest submitted Staff inspection report.
/// </summary>
internal sealed record ValidatedReviewCrabLotInspectionReportRequest(
    CrabLotInspectionReviewAction Action,
    string? ReviewNotes,
    long ExpectedReportVersion);

/// <summary>
/// Provides application-level validation for direct
/// Farm Manager inspection requests.
///
/// Validation is independent of database persistence,
/// actor authorization, and workflow mutation.
/// </summary>
internal static class CrabLotInspectionRequestValidator
{
    public const int MaxEvidenceCount = 10;

    public const int MaxEvidenceUrlLength = 2048;

    public const int MaxAssignmentNotesLength = 1000;

    /// <summary>
    /// Validates and normalizes the direct inspection request.
    ///
    /// This method does not establish evidence ownership
    /// or authorize access to evidence resources.
    /// </summary>
    public static bool TryValidate(
        Guid crabLotId,
        CreateDirectCrabLotInspectionRequest? request,
        out ValidatedDirectCrabLotInspectionRequest? validated,
        out string? error)
    {
        validated = null;
        error = null;

        if (crabLotId == Guid.Empty)
        {
            error = "Crab lot identifier is required.";
            return false;
        }

        if (request is null)
        {
            error = "Inspection request is required.";
            return false;
        }

        if (!request.ActualQuantity.HasValue ||
            request.ActualQuantity.Value <= 0)
        {
            error = "Actual quantity must be greater than zero.";
            return false;
        }

        if (!request.ActualDeadOnArrival.HasValue)
        {
            error = "Actual dead-on-arrival quantity is required.";
            return false;
        }

        var actualQuantity =
            request.ActualQuantity.Value;

        var actualDeadOnArrival =
            request.ActualDeadOnArrival.Value;

        if (actualDeadOnArrival < 0 ||
            actualDeadOnArrival > actualQuantity)
        {
            error =
                "Actual dead-on-arrival quantity must be between zero and actual quantity.";

            return false;
        }

        if (!TryParseResult(
                request.Result,
                out var result))
        {
            error = "Inspection result must be Good or Bad.";
            return false;
        }

        if (result == CrabLotInspectionResult.Good &&
            actualQuantity <= actualDeadOnArrival)
        {
            error =
                "A Good inspection must contain at least one live crab.";

            return false;
        }

        if (request.AcceptedQuantity.HasValue || request.HealthyQuantity.HasValue ||
            request.WeakQuantity.HasValue || request.InjuredQuantity.HasValue)
        {
            var live = actualQuantity - actualDeadOnArrival;
            if (request.HealthyQuantity is null or < 0 || request.WeakQuantity is null or < 0 ||
                request.InjuredQuantity is null or < 0 ||
                (long)request.HealthyQuantity.Value + request.WeakQuantity.Value + request.InjuredQuantity.Value != live)
            {
                error = "Tổng số cua khỏe, yếu và bị thương phải bằng số cua sống.";
                return false;
            }
            if (request.AcceptedQuantity is not int accepted || accepted < 0 || accepted > live)
            {
                error = "Số cua tiếp nhận phải từ 0 đến số cua sống thực tế.";
                return false;
            }
        }

        var conditionNotes =
            NormalizeOptionalText(request.ConditionNotes);

        if (conditionNotes is
            {
                Length: > CrabLotInspectionReport.MaxConditionNotesLength
            })
        {
            error =
                $"Condition notes must not exceed " +
                $"{CrabLotInspectionReport.MaxConditionNotesLength} characters.";

            return false;
        }

        var rejectionReason =
            NormalizeOptionalText(request.RejectionReason);

        if (rejectionReason is
            {
                Length: > CrabLotInspectionReport.MaxRejectionReasonLength
            })
        {
            error =
                $"Rejection reason must not exceed " +
                $"{CrabLotInspectionReport.MaxRejectionReasonLength} characters.";

            return false;
        }

        if (result == CrabLotInspectionResult.Good &&
            rejectionReason is not null)
        {
            error =
                "A Good inspection cannot contain a rejection reason.";

            return false;
        }

        if (!TryNormalizeEvidenceUrls(
                request.EvidenceUrls,
                out var evidenceUrls,
                out error))
        {
            return false;
        }

        validated =
            new ValidatedDirectCrabLotInspectionRequest(
                actualQuantity,
                actualDeadOnArrival,
                result,
                conditionNotes,
                rejectionReason,
                evidenceUrls,
                request.HealthyQuantity, request.WeakQuantity,
                request.InjuredQuantity, request.AcceptedQuantity);

        return true;
    }

    private static bool TryParseResult(
        string? value,
        out CrabLotInspectionResult result)
    {
        result = default;

        var normalized = value?.Trim();

        if (string.Equals(
                normalized,
                nameof(CrabLotInspectionResult.Good),
                StringComparison.OrdinalIgnoreCase))
        {
            result = CrabLotInspectionResult.Good;
            return true;
        }

        if (string.Equals(
                normalized,
                nameof(CrabLotInspectionResult.Bad),
                StringComparison.OrdinalIgnoreCase))
        {
            result = CrabLotInspectionResult.Bad;
            return true;
        }

        return false;
    }

    private static string? NormalizeOptionalText(
        string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? null
            : value.Trim();
    }

    private static bool TryNormalizeEvidenceUrls(
        IReadOnlyList<string>? input,
        out IReadOnlyList<string> evidenceUrls,
        out string? error)
    {
        evidenceUrls = Array.Empty<string>();
        error = null;

        if (input is null || input.Count == 0)
        {
            return true;
        }

        // Validate the original input size before deduplication.
        if (input.Count > MaxEvidenceCount)
        {
            error =
                $"An inspection may contain at most " +
                $"{MaxEvidenceCount} evidence URLs.";

            return false;
        }

        var normalizedUrls = new List<string>();

        var seenUrls =
            new HashSet<string>(StringComparer.Ordinal);

        foreach (var value in input)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                error = "Evidence URLs must not be empty.";
                return false;
            }

            var normalized = value.Trim();

            if (normalized.Length > MaxEvidenceUrlLength)
            {
                error =
                    $"Evidence URLs must not exceed " +
                    $"{MaxEvidenceUrlLength} characters.";

                return false;
            }

            if (normalized.Any(char.IsControl))
            {
                error =
                    "Evidence URLs must not contain control characters.";

                return false;
            }

            if (!Uri.TryCreate(
                    normalized,
                    UriKind.Absolute,
                    out var uri) ||
                !string.Equals(
                    uri.Scheme,
                    Uri.UriSchemeHttps,
                    StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(uri.Host) ||
                !string.IsNullOrEmpty(uri.UserInfo))
            {
                error =
                    "Evidence URLs must be valid absolute HTTPS URLs.";

                return false;
            }

            if (seenUrls.Add(normalized))
            {
                normalizedUrls.Add(normalized);
            }
        }

        evidenceUrls = normalizedUrls.AsReadOnly();

        return true;
    }

    /// <summary>
    /// Validates and normalizes a Staff inspection assignment request.
    ///
    /// Authorization and workflow eligibility must be evaluated
    /// separately inside the mutation transaction.
    /// </summary>
    public static ValidatedAssignCrabLotInspectionRequest
        ValidateAssignmentRequest(
            Guid crabLotId,
            AssignCrabLotInspectionRequest? request)
    {
        if (crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot identifier is required.");
        }

        if (request is null)
        {
            throw AppException.BadRequest(
                "Inspection assignment request is required.");
        }

        if (request.StaffUserId is not Guid staffUserId ||
            staffUserId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "A valid Staff user identifier is required.");
        }

        var notes =
            ValidateAssignmentNotes(request.Notes);

        return new ValidatedAssignCrabLotInspectionRequest(
            staffUserId,
            notes);
    }

    /// <summary>
    /// Validates and normalizes an inspection reassignment request.
    ///
    /// The expected assignment version must be compared with
    /// persisted state inside the mutation transaction.
    /// </summary>
    public static ValidatedReassignCrabLotInspectionRequest
        ValidateReassignmentRequest(
            Guid crabLotId,
            ReassignCrabLotInspectionRequest? request)
    {
        if (crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot identifier is required.");
        }

        if (request is null)
        {
            throw AppException.BadRequest(
                "Inspection reassignment request is required.");
        }

        if (request.StaffUserId is not Guid staffUserId ||
            staffUserId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "A valid replacement Staff identifier is required.");
        }

        if (request.ExpectedAssignmentVersion
                is not long expectedVersion ||
            expectedVersion < 0L)
        {
            throw AppException.BadRequest(
                "A valid expected assignment version is required.");
        }

        var notes =
            ValidateAssignmentNotes(request.Notes);

        return new ValidatedReassignCrabLotInspectionRequest(
            staffUserId,
            notes,
            expectedVersion);
    }

    private static string? ValidateAssignmentNotes(
        string? value)
    {
        if (value is
            {
                Length: > MaxAssignmentNotesLength
            })
        {
            throw AppException.BadRequest(
                $"Assignment notes must not exceed " +
                $"{MaxAssignmentNotesLength} characters.");
        }

        return NormalizeOptionalText(value);
    }

    /// <summary>
    /// Validates and normalizes a Staff inspection report request.
    ///
    /// Shared inspection quantity, result, notes, and evidence
    /// validation must remain consistent with direct inspection.
    ///
    /// This operation does not establish authorization or
    /// validate the persisted report revision history.
    /// </summary>
    public static ValidatedSubmitCrabLotInspectionReportRequest
        ValidateStaffSubmissionRequest(
            Guid crabLotId,
            SubmitCrabLotInspectionReportRequest? request)
    {
        if (crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot identifier is required.");
        }

        if (request is null)
        {
            throw AppException.BadRequest(
                "Inspection report submission request is required.");
        }

        if (request.ExpectedAssignmentVersion
                is not long expectedVersion ||
            expectedVersion < 0L)
        {
            throw AppException.BadRequest(
                "A valid expected assignment version is required.");
        }

        if (request.PreviousReportId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Previous report identifier must be null or a valid identifier.");
        }

        // Reuse the existing inspection-content validation.
        // Constructing this request does not authorize or execute
        // a direct Manager inspection.
        var inspectionContent =
            new CreateDirectCrabLotInspectionRequest
            {
                ActualQuantity =
                    request.ActualQuantity,

                ActualDeadOnArrival =
                    request.ActualDeadOnArrival,

                Result =
                    request.Result,

                ConditionNotes =
                    request.ConditionNotes,

                RejectionReason =
                    request.RejectionReason,

                EvidenceUrls =
                    request.EvidenceUrls
            };

        if (!TryValidate(
                crabLotId,
                inspectionContent,
                out var validatedContent,
                out var validationError) ||
            validatedContent is null)
        {
            throw AppException.BadRequest(
                validationError ??
                "Invalid inspection report submission request.");
        }

        return new ValidatedSubmitCrabLotInspectionReportRequest(
            ActualQuantity:
                validatedContent.ActualQuantity,

            ActualDeadOnArrival:
                validatedContent.ActualDeadOnArrival,

            Result:
                validatedContent.Result,

            ConditionNotes:
                validatedContent.ConditionNotes,

            RejectionReason:
                validatedContent.RejectionReason,

            EvidenceUrls:
                validatedContent.EvidenceUrls,

            ExpectedAssignmentVersion:
                expectedVersion,

            PreviousReportId:
                request.PreviousReportId);
    }

    /// <summary>
    /// Validates and normalizes a Staff inspection review request.
    ///
    /// Actor authorization, report identity, current report state,
    /// and expected concurrency version must be evaluated
    /// separately inside the mutation transaction.
    /// </summary>
    public static ValidatedReviewCrabLotInspectionReportRequest
        ValidateStaffReviewRequest(
            Guid crabLotId,
            Guid reportId,
            ReviewCrabLotInspectionReportRequest? request)
    {
        if (crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot identifier is required.");
        }

        if (reportId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Inspection report identifier is required.");
        }

        if (request is null)
        {
            throw AppException.BadRequest(
                "Inspection report review request is required.");
        }

        if (request.ExpectedReportVersion
                is not long expectedVersion ||
            expectedVersion < 0L)
        {
            throw AppException.BadRequest(
                "A valid expected report version is required.");
        }

        if (request.Action is { Length: > 32 })
        {
            throw AppException.BadRequest(
                "The inspection review action is invalid.");
        }

        var normalizedAction =
            request.Action?.Trim();

        CrabLotInspectionReviewAction action;

        if (string.Equals(
                normalizedAction,
                nameof(CrabLotInspectionReviewAction.Accept),
                StringComparison.OrdinalIgnoreCase))
        {
            action =
                CrabLotInspectionReviewAction.Accept;
        }
        else if (string.Equals(
                    normalizedAction,
                    nameof(CrabLotInspectionReviewAction.RequestChanges),
                    StringComparison.OrdinalIgnoreCase))
        {
            action =
                CrabLotInspectionReviewAction.RequestChanges;
        }
        else
        {
            throw AppException.BadRequest(
                "Inspection review action must be Accept or RequestChanges.");
        }

        if (request.ReviewNotes is
            {
                Length: > CrabLotInspectionReport.MaxReviewNotesLength
            })
        {
            throw AppException.BadRequest(
                $"Review notes must not exceed " +
                $"{CrabLotInspectionReport.MaxReviewNotesLength} characters.");
        }

        var normalizedReviewNotes =
            NormalizeOptionalText(
                request.ReviewNotes);

        return new ValidatedReviewCrabLotInspectionReportRequest(
            Action: action,
            ReviewNotes: normalizedReviewNotes,
            ExpectedReportVersion: expectedVersion);
    }
}

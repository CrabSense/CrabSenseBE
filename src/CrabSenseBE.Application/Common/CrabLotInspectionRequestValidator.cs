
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
    IReadOnlyList<string> EvidenceUrls);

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
                evidenceUrls);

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
}

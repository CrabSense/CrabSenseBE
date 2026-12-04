
namespace CrabSenseBE.Application.Common;

/// <summary>
/// Represents the current validity of a persisted
/// canonical stocking summary.
///
/// These values describe validation outcomes only.
/// They are not persisted workflow statuses.
/// </summary>
internal enum CrabLotStockingSummaryValidityStatus
{
    Missing = 0,

    Valid = 1,

    Stale = 2,

    Invalid = 3,

    Ineligible = 4
}

/// <summary>
/// Identifies the reason why a canonical stocking
/// summary cannot currently be considered valid.
/// </summary>
internal enum CrabLotStockingSummaryValidityIssue
{
    None = 0,

    SummaryMissing = 1,

    WorkflowIneligible = 2,

    SummaryIdentityMismatch = 3,

    InvalidGenerationMetadata = 4,

    CanonicalSourceUnavailable = 5,

    ExplicitlyInvalidated = 6,

    InvalidSourceFingerprint = 7,

    SourceFingerprintMismatch = 8,

    InvalidSnapshot = 9,

    SnapshotSourceMismatch = 10,

    AggregateMismatch = 11,

    UnsupportedSnapshotSchemaVersion = 12
}

/// <summary>
/// Represents one deterministic summary validation
/// finding.
///
/// Messages must not contain unauthorized entity data
/// or internal database exception details.
/// </summary>
internal sealed record CrabLotStockingSummaryValidationFinding(
    CrabLotStockingSummaryValidityIssue Issue,
    string Message);

/// <summary>
/// Represents a read-only canonical stocking summary
/// validity evaluation.
///
/// A valid result is scoped to the consistency
/// boundary in which it was evaluated. It must not
/// independently authorize a later submission.
/// </summary>
internal sealed class CrabLotStockingSummaryValidityResult
{
    private CrabLotStockingSummaryValidityResult(
        CrabLotStockingSummaryValidityStatus status,
        DateTime evaluatedAt,
        IEnumerable<CrabLotStockingSummaryValidationFinding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);

        if (evaluatedAt == default ||
            evaluatedAt.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "Summary evaluation time must be a valid UTC timestamp.",
                nameof(evaluatedAt));
        }

        if (!Enum.IsDefined(status))
        {
            throw new ArgumentOutOfRangeException(
                nameof(status));
        }

        var materializedFindings = findings
            .ToArray();

        if (status ==
                CrabLotStockingSummaryValidityStatus.Valid &&
            materializedFindings.Length != 0)
        {
            throw new ArgumentException(
                "A valid summary cannot contain validation findings.",
                nameof(findings));
        }

        if (status !=
                CrabLotStockingSummaryValidityStatus.Valid &&
            materializedFindings.Length == 0)
        {
            throw new ArgumentException(
                "A non-valid summary must contain at least one finding.",
                nameof(findings));
        }

        if (materializedFindings.Any(finding =>
                finding is null ||
                !Enum.IsDefined(finding.Issue) ||
                finding.Issue ==
                    CrabLotStockingSummaryValidityIssue.None ||
                string.IsNullOrWhiteSpace(finding.Message)))
        {
            throw new ArgumentException(
                "Summary validation findings contain invalid values.",
                nameof(findings));
        }

        Status = status;
        EvaluatedAt = evaluatedAt;

        Findings = Array.AsReadOnly(
            materializedFindings);
    }

    public CrabLotStockingSummaryValidityStatus Status
    {
        get;
    }

    public DateTime EvaluatedAt
    {
        get;
    }

    public IReadOnlyList<
        CrabLotStockingSummaryValidationFinding> Findings
    {
        get;
    }

    public bool IsValid =>
        Status ==
        CrabLotStockingSummaryValidityStatus.Valid;

    public bool IsStale =>
        Status ==
        CrabLotStockingSummaryValidityStatus.Stale;

    public bool RequiresRegeneration =>
        Status is
            CrabLotStockingSummaryValidityStatus.Missing or
            CrabLotStockingSummaryValidityStatus.Stale;

    public static CrabLotStockingSummaryValidityResult Valid(
        DateTime evaluatedAt)
    {
        return new CrabLotStockingSummaryValidityResult(
            CrabLotStockingSummaryValidityStatus.Valid,
            evaluatedAt,
            Array.Empty<
                CrabLotStockingSummaryValidationFinding>());
    }

    public static CrabLotStockingSummaryValidityResult Missing(
        DateTime evaluatedAt)
    {
        return CreateSingleFinding(
            CrabLotStockingSummaryValidityStatus.Missing,
            CrabLotStockingSummaryValidityIssue.SummaryMissing,
            "The working stocking summary has not been generated.",
            evaluatedAt);
    }

    public static CrabLotStockingSummaryValidityResult Stale(
        CrabLotStockingSummaryValidityIssue issue,
        string message,
        DateTime evaluatedAt)
    {
        if (issue is not (
            CrabLotStockingSummaryValidityIssue.ExplicitlyInvalidated or
            CrabLotStockingSummaryValidityIssue.SourceFingerprintMismatch))
        {
            throw new ArgumentException(
                "The validation issue does not represent a stale summary.",
                nameof(issue));
        }

        return CreateSingleFinding(
            CrabLotStockingSummaryValidityStatus.Stale,
            issue,
            message,
            evaluatedAt);
    }

    public static CrabLotStockingSummaryValidityResult Invalid(
        CrabLotStockingSummaryValidityIssue issue,
        string message,
        DateTime evaluatedAt)
    {
        if (issue is not (
            CrabLotStockingSummaryValidityIssue.SummaryIdentityMismatch or
            CrabLotStockingSummaryValidityIssue.InvalidGenerationMetadata or
            CrabLotStockingSummaryValidityIssue.CanonicalSourceUnavailable or
            CrabLotStockingSummaryValidityIssue.InvalidSourceFingerprint or
            CrabLotStockingSummaryValidityIssue.InvalidSnapshot or
            CrabLotStockingSummaryValidityIssue.SnapshotSourceMismatch or
            CrabLotStockingSummaryValidityIssue.AggregateMismatch or
            CrabLotStockingSummaryValidityIssue.UnsupportedSnapshotSchemaVersion))
        {
            throw new ArgumentException(
                "The validation issue does not represent an invalid summary.",
                nameof(issue));
        }

        return CreateSingleFinding(
            CrabLotStockingSummaryValidityStatus.Invalid,
            issue,
            message,
            evaluatedAt);
    }

    public static CrabLotStockingSummaryValidityResult Ineligible(
        DateTime evaluatedAt)
    {
        return CreateSingleFinding(
            CrabLotStockingSummaryValidityStatus.Ineligible,
            CrabLotStockingSummaryValidityIssue.WorkflowIneligible,
            "The current stocking workflow is not eligible for this operation.",
            evaluatedAt);
    }

    private static CrabLotStockingSummaryValidityResult
        CreateSingleFinding(
            CrabLotStockingSummaryValidityStatus status,
            CrabLotStockingSummaryValidityIssue issue,
            string message,
            DateTime evaluatedAt)
    {
        return new CrabLotStockingSummaryValidityResult(
            status,
            evaluatedAt,
            new[]
            {
                new CrabLotStockingSummaryValidationFinding(
                    issue,
                    message)
            });
    }
}

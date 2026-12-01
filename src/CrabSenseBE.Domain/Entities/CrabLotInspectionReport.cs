
using System.Text.Json;
using CrabSenseBE.Domain.Common;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Rules;

namespace CrabSenseBE.Domain.Entities;

/// <summary>
/// Represents the inspection evidence and quality assessment
/// of an inbound crab lot.
/// </summary>
public class CrabLotInspectionReport : BaseEntity
{
    private CrabLotInspectionReport()
    {
    }

    public const int MaxConditionNotesLength = 2000;

    public const int MaxRejectionReasonLength = 2000;

    /// <summary>
    /// Identifies the inspection assignment associated with this report.
    /// </summary>
    public Guid InspectionAssignmentId { get; private set; }

    /// <summary>
    /// Identifies the user who performed the inspection.
    /// </summary>
    public Guid InspectorUserId { get; private set; }

    /// <summary>
    /// Represents the report revision within its inspection assignment.
    /// Direct Manager inspection always starts with revision one.
    /// </summary>
    public int RevisionNumber { get; private set; }

    /// <summary>
    /// Immutable snapshot of the declared quantity
    /// at the time of inspection.
    /// </summary>
    public int DeclaredQuantity { get; private set; }

    /// <summary>
    /// Immutable snapshot of the declared dead-on-arrival quantity
    /// at the time of inspection.
    /// </summary>
    public int DeclaredDeadOnArrival { get; private set; }

    /// <summary>
    /// Actual total quantity observed during inspection,
    /// including dead-on-arrival crabs.
    /// </summary>
    public int ActualQuantity { get; private set; }

    /// <summary>
    /// Actual dead-on-arrival quantity observed during inspection.
    /// </summary>
    public int ActualDeadOnArrival { get; private set; }

    /// <summary>
    /// Optional condition notes represented by an empty string
    /// when no notes are provided.
    /// </summary>
    public string ConditionNotes { get; private set; } = string.Empty;

    /// <summary>
    /// Actual quality assessment of the inspected crab lot.
    /// </summary>
    public CrabLotInspectionResult Result { get; private set; }

    /// <summary>
    /// Optional explanation for a rejected crab lot.
    /// </summary>
    public string? RejectionReason { get; private set; }

    /// <summary>
    /// Serialized collection of authorized inspection evidence URLs.
    /// </summary>
    public string EvidenceUrlsJson { get; private set; } = "[]";

    /// <summary>
    /// Represents the report review lifecycle status.
    /// </summary>
    public CrabLotInspectionReportStatus Status { get; private set; }

    /// <summary>
    /// UTC timestamp at which the inspection was recorded.
    /// </summary>
    public DateTime InspectedAt { get; private set; }

    /// <summary>
    /// UTC timestamp at which the inspection report was submitted.
    /// </summary>
    public DateTime SubmittedAt { get; private set; }

    /// <summary>
    /// Identifies the Manager who accepted or reviewed the report.
    /// </summary>
    public Guid? ReviewedByUserId { get; private set; }

    /// <summary>
    /// UTC timestamp at which the report was reviewed.
    /// </summary>
    public DateTime? ReviewedAt { get; private set; }

    /// <summary>
    /// Optional notes recorded during report review.
    /// </summary>
    public string? ReviewNotes { get; private set; }

    /// <summary>
    /// Application-managed optimistic concurrency version.
    /// </summary>
    public long ConcurrencyVersion { get; private set; }

    /// <summary>
    /// Calculates the actual number of live crabs observed
    /// during the inspection.
    ///
    /// This value is derived and must not be persisted
    /// as a separate database column.
    /// </summary>
    public int ActualLiveQuantity =>
        ActualQuantity - ActualDeadOnArrival;

    // Navigation properties.

    public CrabLotInspectionAssignment? InspectionAssignment
    {
        get;
        private set;
    }

    public AppUser? InspectorUser { get; private set; }

    public AppUser? ReviewedByUser { get; private set; }

    /// <summary>
    /// Creates an immediately accepted report for a direct
    /// Farm Manager inspection.
    ///
    /// The caller must validate actor authorization, full lot area scope,
    /// assignment uniqueness, evidence ownership, and the absence of
    /// conflicting legacy registration activity.
    ///
    /// The accepted report, completed inspection assignment,
    /// and crab lot workflow transition must be persisted
    /// within the same transaction.
    /// </summary>
    public static CrabLotInspectionReport CreateAcceptedSelfInspection(
        CrabLot lot,
        CrabLotInspectionAssignment assignment,
        int actualQuantity,
        int actualDeadOnArrival,
        CrabLotInspectionResult result,
        DateTime inspectedAt,
        string? conditionNotes = null,
        string? rejectionReason = null,
        IReadOnlyCollection<string>? authorizedEvidenceUrls = null)
    {
        ArgumentNullException.ThrowIfNull(lot);
        ArgumentNullException.ThrowIfNull(assignment);

        ValidateAssignment(
            lot,
            assignment,
            inspectedAt);

        ValidateLotEligibility(lot, result);

        ValidateDeclaredQuantities(
            lot.Quantity,
            lot.DeadOnArrival);

        ValidateActualQuantities(
            actualQuantity,
            actualDeadOnArrival,
            result);

        var normalizedConditionNotes =
            NormalizeOptionalText(
                conditionNotes,
                MaxConditionNotesLength,
                nameof(conditionNotes))
            ?? string.Empty;

        var normalizedRejectionReason =
            NormalizeOptionalText(
                rejectionReason,
                MaxRejectionReasonLength,
                nameof(rejectionReason));

        if (result == CrabLotInspectionResult.Good &&
            normalizedRejectionReason is not null)
        {
            throw new ArgumentException(
                "A Good inspection cannot contain a rejection reason.",
                nameof(rejectionReason));
        }

        var evidenceUrlsJson =
            SerializeEvidenceUrls(authorizedEvidenceUrls);

        return new CrabLotInspectionReport
        {
            Id = Guid.NewGuid(),

            InspectionAssignmentId = assignment.Id,
            InspectionAssignment = assignment,

            InspectorUserId = assignment.InspectorUserId,

            RevisionNumber = 1,

            // Preserve declared inbound data as an immutable snapshot.
            DeclaredQuantity = lot.Quantity,
            DeclaredDeadOnArrival = lot.DeadOnArrival,

            // Actual inspection data remains independent
            // from the original declared values.
            ActualQuantity = actualQuantity,
            ActualDeadOnArrival = actualDeadOnArrival,

            ConditionNotes = normalizedConditionNotes,
            Result = result,
            RejectionReason = normalizedRejectionReason,
            EvidenceUrlsJson = evidenceUrlsJson,

            Status = CrabLotInspectionReportStatus.Accepted,

            InspectedAt = inspectedAt,
            SubmittedAt = inspectedAt,

            // Direct Manager inspection is accepted immediately.
            // No separate review operation is required.
            ReviewedByUserId = assignment.AssignedByUserId,
            ReviewedAt = inspectedAt,

            ReviewNotes = null,

            ConcurrencyVersion = 0L,
            CreatedAt = inspectedAt
        };
    }

    private static void ValidateAssignment(
        CrabLot lot,
        CrabLotInspectionAssignment assignment,
        DateTime inspectedAt)
    {
        if (lot.Id == Guid.Empty)
        {
            throw new ArgumentException(
                "Crab lot identifier is required.",
                nameof(lot));
        }

        if (assignment.Id == Guid.Empty)
        {
            throw new ArgumentException(
                "Inspection assignment identifier is required.",
                nameof(assignment));
        }

        if (assignment.CrabLotId != lot.Id)
        {
            throw new InvalidOperationException(
                "The inspection assignment does not belong to the crab lot.");
        }

        if (assignment.InspectionMode !=
            CrabLotInspectionMode.SelfInspection)
        {
            throw new InvalidOperationException(
                "Direct Manager inspection requires SelfInspection mode.");
        }

        if (assignment.Status !=
            CrabLotInspectionAssignmentStatus.Completed)
        {
            throw new InvalidOperationException(
                "Direct Manager inspection requires a completed assignment.");
        }

        if (assignment.FarmingAreaId.HasValue)
        {
            throw new InvalidOperationException(
                "Direct Manager inspection must apply to the entire crab lot.");
        }

        if (assignment.InspectorUserId == Guid.Empty ||
            assignment.AssignedByUserId == Guid.Empty ||
            assignment.InspectorUserId != assignment.AssignedByUserId)
        {
            throw new InvalidOperationException(
                "Direct Manager inspection requires matching Manager and inspector identities.");
        }

        if (inspectedAt == default ||
            inspectedAt.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "Inspection timestamp must be a valid UTC timestamp.",
                nameof(inspectedAt));
        }

        if (assignment.AssignedAt != inspectedAt)
        {
            throw new InvalidOperationException(
                "Direct inspection assignment and report must use the same operation timestamp.");
        }
    }


    private static void ValidateLotEligibility(
        CrabLot lot,
        CrabLotInspectionResult result)
    {
        var nextStatus = result switch
        {
            CrabLotInspectionResult.Good =>
                CrabLotStatuses.Allocating,

            CrabLotInspectionResult.Bad =>
                CrabLotStatuses.Cancelled,

            _ => throw new ArgumentOutOfRangeException(
                nameof(result),
                result,
                "Unsupported inspection result.")
        };

        // Direct inspection is only allowed for pending lots.
        if (!string.Equals(
                lot.Status,
                CrabLotStatuses.Pending,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Only a pending crab lot can be inspected.");
        }

        if (lot.ClosedAt.HasValue)
        {
            throw new InvalidOperationException(
                "A closed crab lot cannot be inspected.");
        }

        if (lot.StockedAt.HasValue)
        {
            throw new InvalidOperationException(
                "A crab lot that has started stocking cannot be inspected.");
        }

        // Reuse the canonical WF-01 transition rules.
        if (!CrabLotWorkflowRules.CanTransition(
                lot,
                nextStatus))
        {
            throw new InvalidOperationException(
                "The crab lot is not eligible for direct inspection.");
        }
    }


    private static void ValidateDeclaredQuantities(
        int declaredQuantity,
        int declaredDeadOnArrival)
    {
        if (declaredQuantity <= 0)
        {
            throw new InvalidOperationException(
                "Declared quantity must be greater than zero.");
        }

        if (declaredDeadOnArrival < 0 ||
            declaredDeadOnArrival > declaredQuantity)
        {
            throw new InvalidOperationException(
                "Declared dead-on-arrival quantity is invalid.");
        }
    }

    private static void ValidateActualQuantities(
        int actualQuantity,
        int actualDeadOnArrival,
        CrabLotInspectionResult result)
    {
        if (actualQuantity <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(actualQuantity),
                "Actual quantity must be greater than zero.");
        }

        if (actualDeadOnArrival < 0 ||
            actualDeadOnArrival > actualQuantity)
        {
            throw new ArgumentOutOfRangeException(
                nameof(actualDeadOnArrival),
                "Actual dead-on-arrival quantity must be between zero and actual quantity.");
        }

        if (result == CrabLotInspectionResult.Good &&
            actualQuantity <= actualDeadOnArrival)
        {
            throw new ArgumentException(
                "A Good inspection must contain at least one live crab.",
                nameof(actualDeadOnArrival));
        }
    }

    private static string? NormalizeOptionalText(
        string? value,
        int maxLength,
        string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var normalizedValue = value.Trim();

        if (normalizedValue.Length > maxLength)
        {
            throw new ArgumentException(
                $"The value must not exceed {maxLength} characters.",
                parameterName);
        }

        return normalizedValue;
    }

    private static string SerializeEvidenceUrls(
        IReadOnlyCollection<string>? authorizedEvidenceUrls)
    {
        if (authorizedEvidenceUrls is null ||
            authorizedEvidenceUrls.Count == 0)
        {
            return "[]";
        }

        var normalizedUrls = new List<string>();

        foreach (var evidenceUrl in authorizedEvidenceUrls)
        {
            if (string.IsNullOrWhiteSpace(evidenceUrl))
            {
                throw new ArgumentException(
                    "Inspection evidence URLs must not be empty.",
                    nameof(authorizedEvidenceUrls));
            }

            normalizedUrls.Add(evidenceUrl.Trim());
        }

        return JsonSerializer.Serialize(
            normalizedUrls
                .Distinct(StringComparer.Ordinal)
                .ToArray());
    }
}

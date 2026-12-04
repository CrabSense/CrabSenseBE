namespace CrabSenseBE.Application.DTOs.Farm;

/// <summary>
/// Represents the resulting metadata of a successful
/// stocking summary workflow mutation.
///
/// The response does not deserialize or expose the
/// canonical snapshot payload. This allows the same
/// contract to support submission, approval and
/// rejection of a semantically invalid submitted summary.
/// </summary>
public sealed class CrabLotStockingSummaryWorkflowResultDto
{
    public Guid CrabLotId { get; set; }

    public Guid StockingAssignmentId { get; set; }

    public Guid SummaryId { get; set; }

    public int Revision { get; set; }

    public string SummaryStatus { get; set; } = string.Empty;

    public string LotStatus { get; set; } = string.Empty;

    public string AssignmentStatus { get; set; } = string.Empty;

    public Guid? SubmittedByUserId { get; set; }

    public DateTime? SubmittedAt { get; set; }

    public Guid? ReviewedByUserId { get; set; }

    public DateTime? ReviewedAt { get; set; }

    public string? ReviewNotes { get; set; }

    public DateTime? StockedAt { get; set; }

    public DateTime? ClosedAt { get; set; }

    public uint LotConcurrencyVersion { get; set; }

    public long AssignmentConcurrencyVersion { get; set; }

    public long SummaryConcurrencyVersion { get; set; }

    public DateTime? UpdatedAt { get; set; }
}

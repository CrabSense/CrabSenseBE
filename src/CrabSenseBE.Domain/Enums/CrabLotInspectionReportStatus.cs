namespace CrabSenseBE.Domain.Enums;

/// <summary>
/// Represents the review status of a crab lot inspection report.
/// </summary>
public enum CrabLotInspectionReportStatus
{
    /// <summary>
    /// The report has been submitted and is awaiting review.
    /// </summary>
    Submitted = 1,

    /// <summary>
    /// The inspection report has been accepted.
    /// </summary>
    Accepted = 2,

    /// <summary>
    /// The report requires corrections before acceptance.
    /// </summary>
    ChangesRequested = 3
}

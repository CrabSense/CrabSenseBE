using System.ComponentModel.DataAnnotations;
using CrabSenseBE.Domain.Entities;

namespace CrabSenseBE.Application.DTOs.Farm;

/// <summary>
/// Requests submission of the exact current working
/// stocking summary revision.
///
/// Actor identity, lifecycle status, timestamps and
/// canonical summary contents are server controlled.
/// </summary>
public sealed class SubmitCrabLotStockingSummaryRequest
{
    [Required]
    public uint? ExpectedLotVersion { get; set; }

    [Required]
    public long? ExpectedAssignmentVersion { get; set; }

    [Required]
    public long? ExpectedSummaryVersion { get; set; }
}

/// <summary>
/// Requests approval of the exact pending submitted
/// stocking summary revision.
///
/// The responsible Manager and complete canonical
/// summary integrity must be verified by the server.
/// </summary>
public sealed class ApproveCrabLotStockingSummaryRequest
{
    [Required]
    public uint? ExpectedLotVersion { get; set; }

    [Required]
    public long? ExpectedAssignmentVersion { get; set; }

    [Required]
    public long? ExpectedSummaryVersion { get; set; }

    [MaxLength(CrabLotStockingSummary.MaxReviewNotesLength)]
    public string? ReviewNotes { get; set; }
}

/// <summary>
/// Requests rejection of the exact pending submitted
/// stocking summary revision.
///
/// Rejection preserves the original submitted payload
/// and requires a nonblank reason.
/// </summary>
public sealed class RejectCrabLotStockingSummaryRequest
{
    [Required]
    public uint? ExpectedLotVersion { get; set; }

    [Required]
    public long? ExpectedAssignmentVersion { get; set; }

    [Required]
    public long? ExpectedSummaryVersion { get; set; }

    [Required]
    [MaxLength(CrabLotStockingSummary.MaxReviewNotesLength)]
    public string? RejectionReason { get; set; }
}

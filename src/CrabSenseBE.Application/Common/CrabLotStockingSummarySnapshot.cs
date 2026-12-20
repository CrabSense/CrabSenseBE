
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Represents validated initial registration information
/// for one canonically registered crab.
///
/// Current operational measurements and current box
/// occupancy are intentionally excluded.
/// </summary>
internal sealed record CrabLotStockingSummaryCrabSource(
    Guid CrabId,
    string CrabCode,
    string QrCode,
    DateTime RegisteredAt,
    int RegistrationDataVersion,

    Guid InitialAllocationId,
    Guid InitialBoxId,

    Guid InitialMeasurementId,

    decimal InitialWeightGram,
    decimal InitialCarapaceWidthMm,
    decimal InitialCarapaceLengthMm,

    CrabGender InitialGender,
    string? InitialCrabType,
    string? InitialCondition,
    string? InitialRegistrationNotes);

/// <summary>
/// Represents the validated canonical source data
/// required to generate a stocking summary.
/// </summary>
internal sealed record CrabLotStockingSummarySource(
    Guid CrabLotId,
    string LotCode,

    Guid StockingAssignmentId,
    Guid InspectionReportId,

    Guid ResponsibleManagerId,
    Guid AssignedStaffUserId,
    Guid FarmingAreaId,

    DateTime StockedAt,

    int TargetQuantity,
    int RegisteredQuantity,
    int RemainingQuantity,

    IReadOnlyList<CrabLotStockingSummaryCrabSource> Crabs,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<CrabLotStockingAreaSummarySource>? Areas = null);

internal sealed record CrabLotStockingAreaSummarySource(
    Guid AssignmentId, Guid FarmingAreaId, Guid StaffUserId,
    DateTime StartedAt, int TargetQuantity, int RegisteredQuantity);

/// <summary>
/// Represents one category within a summary distribution.
/// </summary>
internal sealed record CrabLotStockingSummaryDistribution(
    string? Value,
    int Count);

/// <summary>
/// Represents server-calculated initial measurement totals
/// and averages.
/// </summary>
internal sealed record CrabLotStockingSummaryMeasurements(
    decimal TotalInitialWeightGram,
    decimal AverageInitialWeightGram,
    decimal MinimumInitialWeightGram,
    decimal MaximumInitialWeightGram,
    decimal AverageInitialCarapaceWidthMm,
    decimal AverageInitialCarapaceLengthMm);

/// <summary>
/// Represents the canonical stocking summary snapshot.
///
/// This contract is versioned independently from
/// workflow submission revisions.
/// </summary>
internal sealed record CrabLotStockingSummarySnapshot(
    int SchemaVersion,

    CrabLotStockingSummarySource Source,

    int DistinctInitialBoxCount,

    CrabLotStockingSummaryMeasurements Measurements,

    IReadOnlyList<CrabLotStockingSummaryDistribution>
        GenderDistribution,

    IReadOnlyList<CrabLotStockingSummaryDistribution>
        CrabTypeDistribution,

    IReadOnlyList<CrabLotStockingSummaryDistribution>
        InitialConditionDistribution);


using System.Text.Json;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Common;

internal static partial class CrabLotStockingSummaryValidator
{
    // Approved snapshots are historical. Validate their stored identity and
    // aggregates without comparing them to today's operational crab data.
    internal static CrabLotStockingSummaryValidityResult? ValidateApprovedSnapshot(
        CrabLot lot, CrabLotStockingAssignment assignment,
        CrabLotStockingSummary summary, DateTime evaluatedAt)
    {
        if (summary.Status != CrabLotStockingSummaryStatuses.Approved ||
            !HasValidSummaryIdentity(lot, assignment, summary) ||
            !HasValidFingerprintFormat(summary.SourceFingerprint))
        {
            return CrabLotStockingSummaryValidityResult.Invalid(
                CrabLotStockingSummaryValidityIssue.SummaryIdentityMismatch,
                "The approved summary identity is inconsistent.", evaluatedAt);
        }

        return ValidateStoredSnapshot(lot, assignment, summary, evaluatedAt);
    }

    /// <summary>
    /// Validates the persisted snapshot independently
    /// from the current operational registration source.
    ///
    /// A null result indicates that stored snapshot
    /// integrity checks passed.
    /// </summary>
    private static CrabLotStockingSummaryValidityResult?
        ValidateStoredSnapshot(
            CrabLot lot,
            CrabLotStockingAssignment assignment,
            CrabLotStockingSummary summary,
            DateTime evaluatedAt)
    {
        try
        {
            using var storedDocument =
                JsonDocument.Parse(summary.SnapshotJson);

            var storedRoot =
                storedDocument.RootElement;

            if (storedRoot.ValueKind !=
                    JsonValueKind.Object ||
                !storedRoot.TryGetProperty(
                    "schemaVersion",
                    out var schemaVersionElement) ||
                schemaVersionElement.ValueKind !=
                    JsonValueKind.Number ||
                !schemaVersionElement.TryGetInt32(
                    out var schemaVersion))
            {
                return InvalidSnapshot(evaluatedAt);
            }

            if (schemaVersion !=
                CrabLotStockingSummaryFingerprint
                    .SnapshotSchemaVersion)
            {
                return CrabLotStockingSummaryValidityResult
                    .Invalid(
                        CrabLotStockingSummaryValidityIssue
                            .UnsupportedSnapshotSchemaVersion,
                        "The stored stocking summary snapshot " +
                        "schema version is unsupported.",
                        evaluatedAt);
            }

            var snapshot =
                CrabLotStockingSummaryFingerprint
                    .DeserializeSnapshot(
                        summary.SnapshotJson);

            if (snapshot.Source is null ||
                snapshot.Source.Crabs is null ||
                snapshot.Measurements is null ||
                snapshot.GenderDistribution is null ||
                snapshot.CrabTypeDistribution is null ||
                snapshot.InitialConditionDistribution is null)
            {
                return InvalidSnapshot(evaluatedAt);
            }

            if (!HasValidSnapshotSourceIdentity(
                    lot,
                    assignment,
                    summary,
                    snapshot.Source))
            {
                return CrabLotStockingSummaryValidityResult
                    .Invalid(
                        CrabLotStockingSummaryValidityIssue
                            .SnapshotSourceMismatch,
                        "The stored snapshot source identity " +
                        "is inconsistent.",
                        evaluatedAt);
            }

            if (!HasValidStoredCrabSources(
                    snapshot.Source,
                    summary.GeneratedAt))
            {
                return InvalidSnapshot(evaluatedAt);
            }

            var storedSourceFingerprint =
                CrabLotStockingSummaryFingerprint
                    .ComputeFingerprint(
                        snapshot.Source);

            if (!string.Equals(
                    summary.SourceFingerprint,
                    storedSourceFingerprint,
                    StringComparison.Ordinal))
            {
                return CrabLotStockingSummaryValidityResult
                    .Invalid(
                        CrabLotStockingSummaryValidityIssue
                            .SnapshotSourceMismatch,
                        "The stored snapshot source does not " +
                        "match its persisted fingerprint.",
                        evaluatedAt);
            }

            // Reconstruct all aggregate values from the
            // stored canonical source.
            var reconstructed =
                CrabLotStockingSummaryFingerprint
                    .CreateSnapshot(snapshot.Source);

            if (summary.RegisteredCount !=
                    reconstructed.Source.RegisteredQuantity ||

                summary.BoxCount !=
                    reconstructed.DistinctInitialBoxCount ||

                summary.TotalInitialWeightGram !=
                    reconstructed.Measurements
                        .TotalInitialWeightGram)
            {
                return CrabLotStockingSummaryValidityResult
                    .Invalid(
                        CrabLotStockingSummaryValidityIssue
                            .AggregateMismatch,
                        "The persisted summary aggregates " +
                        "do not match the snapshot source.",
                        evaluatedAt);
            }

            if (snapshot.DistinctInitialBoxCount !=
                    reconstructed.DistinctInitialBoxCount ||

                snapshot.Measurements !=
                    reconstructed.Measurements ||

                !snapshot.GenderDistribution.SequenceEqual(
                    reconstructed.GenderDistribution) ||

                !snapshot.CrabTypeDistribution.SequenceEqual(
                    reconstructed.CrabTypeDistribution) ||

                !snapshot.InitialConditionDistribution
                    .SequenceEqual(
                        reconstructed.InitialConditionDistribution))
            {
                return CrabLotStockingSummaryValidityResult
                    .Invalid(
                        CrabLotStockingSummaryValidityIssue
                            .AggregateMismatch,
                        "The stored snapshot aggregates " +
                        "are inconsistent with its source.",
                        evaluatedAt);
            }

            // Compare semantic JSON values rather than
            // raw JSON strings. PostgreSQL jsonb does not
            // guarantee object property ordering.
            var reconstructedJson =
                CrabLotStockingSummaryFingerprint
                    .SerializeSnapshot(reconstructed);

            using var reconstructedDocument =
                JsonDocument.Parse(reconstructedJson);

            if (!AreEquivalentSnapshotJsonValues(
                    storedRoot,
                    reconstructedDocument.RootElement))
            {
                return InvalidSnapshot(evaluatedAt);
            }

            return null;
        }
        catch (JsonException)
        {
            return InvalidSnapshot(evaluatedAt);
        }
        catch (OverflowException)
        {
            return InvalidSnapshot(evaluatedAt);
        }
        catch (AppException exception)
            when (exception.StatusCode == 409 ||
                  exception.StatusCode == 400)
        {
            return InvalidSnapshot(evaluatedAt);
        }
    }

    private static bool HasValidSnapshotSourceIdentity(
        CrabLot lot,
        CrabLotStockingAssignment assignment,
        CrabLotStockingSummary summary,
        CrabLotStockingSummarySource source)
    {
        return
            source.CrabLotId == lot.Id &&

            string.Equals(
                source.LotCode,
                lot.LotCode,
                StringComparison.Ordinal) &&

            source.StockingAssignmentId ==
                assignment.Id &&

            source.InspectionReportId != Guid.Empty &&

            source.InspectionReportId ==
                assignment.InspectionReportId &&

            source.ResponsibleManagerId ==
                assignment.AssignedByUserId &&

            source.ResponsibleManagerId ==
                summary.ResponsibleManagerId &&

            source.AssignedStaffUserId ==
                assignment.AssignedStaffUserId &&

            source.FarmingAreaId ==
                assignment.FarmingAreaId &&

            source.FarmingAreaId ==
                summary.FarmingAreaId &&

            IsValidUtcTimestamp(source.StockedAt) &&

            source.StockedAt == lot.StockedAt &&

            (source.Areas is null
                ? source.TargetQuantity == assignment.TargetQuantity
                : source.Areas.Count > 1 &&
                  source.Areas.Select(a => a.AssignmentId).Distinct().Count() == source.Areas.Count &&
                  source.Areas.Select(a => a.FarmingAreaId).Distinct().Count() == source.Areas.Count &&
                  source.Areas.All(a => a.TargetQuantity > 0 && a.RegisteredQuantity == a.TargetQuantity &&
                      IsValidUtcTimestamp(a.StartedAt) && a.StartedAt >= source.StockedAt) &&
                  source.Areas.Any(a => a.AssignmentId == assignment.Id &&
                      a.FarmingAreaId == assignment.FarmingAreaId &&
                      a.StaffUserId == assignment.AssignedStaffUserId &&
                      a.TargetQuantity == assignment.TargetQuantity) &&
                  source.Areas.Sum(a => (long)a.TargetQuantity) == source.TargetQuantity) &&

            source.RegisteredQuantity ==
                source.TargetQuantity &&

            source.RemainingQuantity == 0 &&

            source.Crabs.Count ==
                source.RegisteredQuantity;
    }

    private static bool HasValidStoredCrabSources(
        CrabLotStockingSummarySource source,
        DateTime generatedAt)
    {
        var crabIds = new HashSet<Guid>();

        var allocationIds = new HashSet<Guid>();

        var measurementIds = new HashSet<Guid>();

        var crabCodes =
            new HashSet<string>(
                StringComparer.Ordinal);

        var qrCodes =
            new HashSet<string>(
                StringComparer.Ordinal);

        foreach (var crab in source.Crabs)
        {
            if (crab is null ||

                crab.CrabId == Guid.Empty ||

                !crabIds.Add(crab.CrabId) ||

                string.IsNullOrWhiteSpace(
                    crab.CrabCode) ||

                !crabCodes.Add(crab.CrabCode) ||

                string.IsNullOrWhiteSpace(
                    crab.QrCode) ||

                !qrCodes.Add(crab.QrCode) ||

                crab.RegistrationDataVersion is not (1 or 2) ||

                crab.InitialAllocationId == Guid.Empty ||

                !allocationIds.Add(
                    crab.InitialAllocationId) ||

                crab.InitialBoxId == Guid.Empty ||

                crab.InitialMeasurementId == Guid.Empty ||

                !measurementIds.Add(
                    crab.InitialMeasurementId) ||

                !IsValidUtcTimestamp(
                    crab.RegisteredAt) ||

                crab.RegisteredAt < source.StockedAt ||

                crab.RegisteredAt > generatedAt ||

                !Enum.IsDefined(crab.InitialGender) ||

                crab.InitialCrabType?.Length > 100 ||

                crab.InitialCondition?.Length > 100 ||

                crab.InitialRegistrationNotes?.Length > 1000)
            {
                return false;
            }

            // Reuse the precision limits shared by
            // canonical registration and correction.
            CrabLotRegistrationCorrectionRules
                .ValidateCanonicalMeasurementPrecision(
                    crab.InitialWeightGram,
                    crab.InitialCarapaceWidthMm,
                    crab.InitialCarapaceLengthMm);
        }

        return true;
    }

    /// <summary>
    /// Compares JSON values without relying on object
    /// property order or insignificant decimal scale.
    ///
    /// Missing, additional, or duplicate object
    /// properties are rejected.
    /// </summary>
    private static bool AreEquivalentSnapshotJsonValues(
        JsonElement actual,
        JsonElement expected)
    {
        if (actual.ValueKind != expected.ValueKind)
        {
            return false;
        }

        switch (actual.ValueKind)
        {
            case JsonValueKind.Object:
            {
                var actualProperties =
                    new Dictionary<string, JsonElement>(
                        StringComparer.Ordinal);

                foreach (var property in
                    actual.EnumerateObject())
                {
                    if (!actualProperties.TryAdd(
                            property.Name,
                            property.Value))
                    {
                        return false;
                    }
                }

                var expectedProperties =
                    expected.EnumerateObject().ToArray();

                if (actualProperties.Count !=
                    expectedProperties.Length)
                {
                    return false;
                }

                foreach (var property in expectedProperties)
                {
                    if (!actualProperties.TryGetValue(
                            property.Name,
                            out var actualValue) ||

                        !AreEquivalentSnapshotJsonValues(
                            actualValue,
                            property.Value))
                    {
                        return false;
                    }
                }

                return true;
            }

            case JsonValueKind.Array:
            {
                if (actual.GetArrayLength() !=
                    expected.GetArrayLength())
                {
                    return false;
                }

                for (var index = 0;
                     index < actual.GetArrayLength();
                     index++)
                {
                    if (!AreEquivalentSnapshotJsonValues(
                            actual[index],
                            expected[index]))
                    {
                        return false;
                    }
                }

                return true;
            }

            case JsonValueKind.Number:
            {
                return
                    actual.TryGetDecimal(
                        out var actualNumber) &&

                    expected.TryGetDecimal(
                        out var expectedNumber) &&

                    actualNumber == expectedNumber;
            }

            case JsonValueKind.String:
                return string.Equals(
                    actual.GetString(),
                    expected.GetString(),
                    StringComparison.Ordinal);

            case JsonValueKind.True:
            case JsonValueKind.False:
            case JsonValueKind.Null:
                return true;

            default:
                return false;
        }
    }

    private static CrabLotStockingSummaryValidityResult
        InvalidSnapshot(DateTime evaluatedAt)
    {
        return CrabLotStockingSummaryValidityResult.Invalid(
            CrabLotStockingSummaryValidityIssue
                .InvalidSnapshot,
            "The stored stocking summary snapshot is invalid.",
            evaluatedAt);
    }
}

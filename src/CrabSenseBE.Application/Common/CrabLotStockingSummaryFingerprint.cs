
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Builds deterministic stocking summary snapshots and
/// calculates canonical source fingerprints.
///
/// This component performs no database access or mutations.
/// </summary>
internal static class CrabLotStockingSummaryFingerprint
{
    internal const int SnapshotSchemaVersion = 1;

    /// <summary>
    /// Deserializes a persisted canonical stocking summary
    /// using the existing snapshot serialization contract.
    /// </summary>
    internal static CrabLotStockingSummarySnapshot
        DeserializeSnapshot(string snapshotJson)
    {
        if (string.IsNullOrWhiteSpace(snapshotJson))
        {
            throw new JsonException(
                "The stocking summary snapshot is empty.");
        }

        var options = new JsonSerializerOptions(
            SerializationOptions)
        {
            UnmappedMemberHandling =
                JsonUnmappedMemberHandling.Disallow,

            PropertyNameCaseInsensitive = false
        };

        return JsonSerializer.Deserialize<
            CrabLotStockingSummarySnapshot>(
                snapshotJson,
                options)
            ?? throw new JsonException(
                "The stocking summary snapshot is null.");
    }

    private static readonly JsonSerializerOptions
        SerializationOptions = new()
        {
            PropertyNamingPolicy =
                JsonNamingPolicy.CamelCase,

            DefaultIgnoreCondition =
                JsonIgnoreCondition.Never,

            WriteIndented = false,

            Converters =
            {
                new JsonStringEnumConverter()
            }
        };

    public static CrabLotStockingSummarySnapshot CreateSnapshot(
        CrabLotStockingSummarySource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (source.Crabs.Count == 0 ||
            source.TargetQuantity <= 0 ||
            source.RegisteredQuantity != source.TargetQuantity ||
            source.RegisteredQuantity != source.Crabs.Count ||
            source.RemainingQuantity != 0)
        {
            throw AppException.Conflict(
                "A complete canonical registration source " +
                "is required to generate a stocking summary.");
        }

        var orderedCrabs = source.Crabs
            .OrderBy(crab => crab.CrabId)
            .ToArray();

        var orderedSource = source with
        {
            Crabs = Array.AsReadOnly(orderedCrabs)
        };

        var measurements =
            new CrabLotStockingSummaryMeasurements(
                TotalInitialWeightGram:
                    orderedCrabs.Sum(
                        crab => crab.InitialWeightGram),

                AverageInitialWeightGram:
                    RoundAverage(
                        orderedCrabs.Average(
                            crab => crab.InitialWeightGram)),

                MinimumInitialWeightGram:
                    orderedCrabs.Min(
                        crab => crab.InitialWeightGram),

                MaximumInitialWeightGram:
                    orderedCrabs.Max(
                        crab => crab.InitialWeightGram),

                AverageInitialCarapaceWidthMm:
                    RoundAverage(
                        orderedCrabs.Average(
                            crab => crab.InitialCarapaceWidthMm)),

                AverageInitialCarapaceLengthMm:
                    RoundAverage(
                        orderedCrabs.Average(
                            crab => crab.InitialCarapaceLengthMm)));

        var distinctBoxCount = orderedCrabs
            .Select(crab => crab.InitialBoxId)
            .Distinct()
            .Count();

        return new CrabLotStockingSummarySnapshot(
            SchemaVersion: SnapshotSchemaVersion,

            Source: orderedSource,

            DistinctInitialBoxCount: distinctBoxCount,

            Measurements: measurements,

            GenderDistribution:
                CreateDistribution(
                    orderedCrabs.Select(
                        crab => crab.InitialGender.ToString())),

            CrabTypeDistribution:
                CreateDistribution(
                    orderedCrabs.Select(
                        crab => crab.InitialCrabType)),

            InitialConditionDistribution:
                CreateDistribution(
                    orderedCrabs.Select(
                        crab => crab.InitialCondition)));
    }

    public static string SerializeSnapshot(
        CrabLotStockingSummarySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        return JsonSerializer.Serialize(
            snapshot,
            SerializationOptions);
    }

    public static string ComputeFingerprint(
        CrabLotStockingSummarySource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        var canonicalSource = source with
        {
            Crabs = Array.AsReadOnly(
                source.Crabs
                    .OrderBy(crab => crab.CrabId)
                    .Select(NormalizeFingerprintCrabSource)
                    .ToArray())
        };

        var payload = new
        {
            SchemaVersion = SnapshotSchemaVersion,
            Source = canonicalSource
        };

        var bytes =
            JsonSerializer.SerializeToUtf8Bytes(
                payload,
                SerializationOptions);

        var hash = SHA256.HashData(bytes);

        return Convert.ToHexString(hash)
            .ToLowerInvariant();
    }

    private static decimal RoundAverage(decimal value)
    {
        return decimal.Round(
            value,
            decimals: 2,
            mode: MidpointRounding.AwayFromZero);
    }

    private static IReadOnlyList<
        CrabLotStockingSummaryDistribution>
        CreateDistribution(IEnumerable<string?> values)
    {
        return Array.AsReadOnly(
            values
                .GroupBy(
                    value => value,
                    StringComparer.Ordinal)
                .OrderBy(
                    group => group.Key,
                    StringComparer.Ordinal)
                .Select(
                    group =>
                        new CrabLotStockingSummaryDistribution(
                            Value: group.Key,
                            Count: group.Count()))
                .ToArray());
    }

    /// <summary>
    /// Normalizes numerically equivalent measurement values
    /// before computing the canonical source fingerprint.
    /// </summary>
    private static CrabLotStockingSummaryCrabSource
        NormalizeFingerprintCrabSource(
            CrabLotStockingSummaryCrabSource source)
    {
        return source with
        {
            InitialWeightGram =
                NormalizeDecimal(source.InitialWeightGram),

            InitialCarapaceWidthMm =
                NormalizeDecimal(source.InitialCarapaceWidthMm),

            InitialCarapaceLengthMm =
                NormalizeDecimal(source.InitialCarapaceLengthMm)
        };
    }

    /// <summary>
    /// Removes insignificant decimal scale differences
    /// without intentionally rounding the numeric value.
    /// </summary>
    private static decimal NormalizeDecimal(decimal value)
    {
        return decimal.Parse(
            value.ToString(
                "G29",
                CultureInfo.InvariantCulture),
            NumberStyles.Float,
            CultureInfo.InvariantCulture);
    }
}

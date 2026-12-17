
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Represents normalized and validated replacement values
/// for canonical initial registration data.
/// </summary>
internal sealed record ValidatedCrabRegistrationCorrection(
    decimal WeightGram,
    decimal CarapaceWidthMm,
    decimal CarapaceLengthMm,
    CrabGender Gender,
    string? CrabType,
    string? InitialCondition,
    string? Notes,
    string Reason);

/// <summary>
/// Validates registration correction input and eligibility.
///
/// This component does not establish actor authorization,
/// modify entities, open transactions, or save changes.
/// </summary>
internal static class CrabLotRegistrationCorrectionRules
{
    private const decimal MaxWeightGram =
        99999999.99m;

    private const decimal MaxCarapaceMeasurementMm =
        999999.99m;

    public static ValidatedCrabRegistrationCorrection ValidateRequest(
        Guid crabLotId,
        Guid crabId,
        CorrectCrabLotRegistrationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (crabLotId == Guid.Empty ||
            crabId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot and crab identifiers are required.");
        }

        if (!request.ExpectedLotVersion.HasValue ||
            !request.ExpectedAssignmentVersion.HasValue ||
            !request.ExpectedCrabVersion.HasValue)
        {
            throw AppException.BadRequest(
                "Expected lot, assignment, and crab " +
                "concurrency versions are required.");
        }

        if (request.ExpectedAssignmentVersion < 0L ||
            request.ExpectedCrabVersion < 0L ||
            request.ExpectedSummaryVersion < 0L)
        {
            throw AppException.BadRequest(
                "Expected concurrency versions " +
                "cannot be negative.");
        }

        CrabRegistrationRules.ValidateMeasurements(
            request.WeightGram,
            request.CarapaceWidthMm,
            request.CarapaceLengthMm);

        var weight = request.WeightGram!.Value;
        var width = request.CarapaceWidthMm!.Value;
        var length = request.CarapaceLengthMm!.Value;

        ValidateCanonicalMeasurementPrecision(
            weight,
            width,
            length);

        var gender = ValidateGender(request.Gender);

        var crabType = NormalizeOptionalText(
            request.CrabType,
            100,
            nameof(request.CrabType));

        var initialCondition = NormalizeOptionalText(
            request.InitialCondition,
            100,
            nameof(request.InitialCondition));

        var notes = NormalizeOptionalText(
            request.Notes,
            1000,
            nameof(request.Notes));

        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            throw AppException.BadRequest(
                "A registration correction reason is required.");
        }

        if (request.Reason.Length > 500)
        {
            throw AppException.BadRequest(
                "The registration correction reason " +
                "cannot exceed 500 characters.");
        }

        return new ValidatedCrabRegistrationCorrection(
            WeightGram: weight,
            CarapaceWidthMm: width,
            CarapaceLengthMm: length,
            Gender: gender,
            CrabType: crabType,
            InitialCondition: initialCondition,
            Notes: notes,
            Reason: request.Reason.Trim());
    }

    /// <summary>
    /// Requires the target crab to remain eligible for
    /// a canonical initial registration correction.
    ///
    /// Current task authorization must be validated
    /// independently by the caller.
    /// </summary>
    public static void EnsureCrabEligibility(
        CrabLot lot,
        CrabLotStockingAssignment assignment,
        Crab crab,
        long expectedCrabVersion)
    {
        ArgumentNullException.ThrowIfNull(lot);
        ArgumentNullException.ThrowIfNull(assignment);
        ArgumentNullException.ThrowIfNull(crab);

        if (assignment.CrabLotId != lot.Id ||
            crab.Id == Guid.Empty ||
            crab.CrabLotId != lot.Id)
        {
            throw AppException.Conflict(
                "The registered crab does not belong " +
                "to the canonical stocking assignment.");
        }

        if (crab.Status is not (
            CrabStatus.Alive or
            CrabStatus.Molting or
            CrabStatus.Quarantined))
        {
            throw AppException.Conflict(
                "The current crab lifecycle state does " +
                "not permit registration correction.");
        }

        if (crab.InitialRegistrationDataVersion is not (1 or 2))
        {
            throw AppException.Conflict(
                "The canonical initial registration " +
                "source has not been verified.");
        }

        if (crab.ConcurrencyVersion < 0L ||
            crab.ConcurrencyVersion == long.MaxValue)
        {
            throw AppException.Conflict(
                "The registered crab contains an invalid " +
                "concurrency version.");
        }

        if (expectedCrabVersion < 0L)
        {
            throw AppException.BadRequest(
                "The expected crab concurrency version " +
                "cannot be negative.");
        }

        if (crab.ConcurrencyVersion != expectedCrabVersion)
        {
            throw AppException.Conflict(
                "The registered crab has changed since " +
                "it was loaded. Reload the current crab " +
                "state before submitting a correction.");
        }
    }

    /// <summary>
    /// Determines whether the requested replacement
    /// changes any canonical initial registration value.
    ///
    /// Correction reason is audit metadata and does not
    /// independently constitute a source mutation.
    /// </summary>
    public static bool HasEffectiveChange(
        CrabLotStockingSummaryCrabSource previous,
        ValidatedCrabRegistrationCorrection requested)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(requested);

        return
            previous.InitialWeightGram !=
                requested.WeightGram ||

            previous.InitialCarapaceWidthMm !=
                requested.CarapaceWidthMm ||

            previous.InitialCarapaceLengthMm !=
                requested.CarapaceLengthMm ||

            previous.InitialGender !=
                requested.Gender ||

            !string.Equals(
                previous.InitialCrabType,
                requested.CrabType,
                StringComparison.Ordinal) ||

            !string.Equals(
                previous.InitialCondition,
                requested.InitialCondition,
                StringComparison.Ordinal) ||

            !string.Equals(
                previous.InitialRegistrationNotes,
                requested.Notes,
                StringComparison.Ordinal);
    }

    private static CrabGender ValidateGender(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw AppException.BadRequest(
                "A valid initial gender is required.");
        }

        var normalized = value.Trim();

        // Accept defined enum names only.
        // Numeric enum representations are rejected.
        var isDefinedName =
            Enum.GetNames<CrabGender>()
                .Any(name =>
                    string.Equals(
                        name,
                        normalized,
                        StringComparison.OrdinalIgnoreCase));

        if (!isDefinedName ||
            !Enum.TryParse<CrabGender>(
                normalized,
                ignoreCase: true,
                out var gender) ||
            !Enum.IsDefined(gender))
        {
            throw AppException.BadRequest(
                "The initial gender value is invalid.");
        }

        return gender;
    }

    private static void ValidateMeasurementPrecision(
        decimal value,
        decimal maximum,
        string fieldName)
    {
        if (value <= 0m ||
            value > maximum ||
            decimal.Round(value, 2) != value)
        {
            throw AppException.BadRequest(
                $"{fieldName} exceeds the supported " +
                "measurement precision or range.");
        }
    }

    private static string? NormalizeOptionalText(
        string? value,
        int maximumLength,
        string fieldName)
    {
        if (value?.Length > maximumLength)
        {
            throw AppException.BadRequest(
                $"{fieldName} exceeds the permitted length.");
        }

        return string.IsNullOrWhiteSpace(value)
            ? null
            : value.Trim();
    }


    /// <summary>
    /// Validates the supported precision of canonical
    /// initial registration measurements.
    /// </summary>
    internal static void ValidateCanonicalMeasurementPrecision(
        decimal weight,
        decimal width,
        decimal length)
    {
        ValidateMeasurementPrecision(
            weight,
            MaxWeightGram,
            "WeightGram");

        ValidateMeasurementPrecision(
            width,
            MaxCarapaceMeasurementMm,
            "CarapaceWidthMm");

        ValidateMeasurementPrecision(
            length,
            MaxCarapaceMeasurementMm,
            "CarapaceLengthMm");
    }

}

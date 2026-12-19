using System.Text.Json;
using CrabSenseBE.Domain.Entities;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Creates canonical crab identity information using
/// the existing CrabSense traceability representation.
///
/// This component does not allocate identifiers, perform
/// database queries, or persist entities.
/// </summary>
internal static class CrabRegistrationIdentity
{
    private const string CrabCodePrefix = "CRAB-";

    private const string QrCodePrefix = "QR-";

    internal static string CreateQrCode(string crabCode)
    {
        if (string.IsNullOrWhiteSpace(crabCode) ||
            !crabCode.StartsWith(
                CrabCodePrefix,
                StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "A valid canonical crab code is required.",
                nameof(crabCode));
        }

        var numericPart =
            crabCode[CrabCodePrefix.Length..];

        if (!int.TryParse(
                numericPart,
                System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,
                out var number) ||
            number <= 0)
        {
            throw new ArgumentException(
                "The crab code contains an invalid " +
                "numeric identifier.",
                nameof(crabCode));
        }

        var canonicalCode =
            CrabCodePrefix +
            number.ToString(
                "D4",
                System.Globalization.CultureInfo.InvariantCulture);

        if (!string.Equals(
                crabCode,
                canonicalCode,
                StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "The crab code is not in canonical format.",
                nameof(crabCode));
        }

        return QrCodePrefix + crabCode;
    }

    /// <summary>
    /// Creates the traceability record associated with
    /// a newly registered individual crab.
    ///
    /// The Crab and QrCode entities must be persisted
    /// together inside the registration transaction.
    /// </summary>
    internal static QrCode CreateTraceabilityRecord(
        Crab crab,
        Guid? boxId)
    {
        ArgumentNullException.ThrowIfNull(crab);

        if (crab.Id == Guid.Empty ||
            crab.CrabLotId == Guid.Empty ||
            boxId == Guid.Empty ||
            crab.BoxId != boxId)
        {
            throw new InvalidOperationException(
                "The crab contains invalid registration " +
                "or allocation identity information.");
        }

        var expectedQrCode = CreateQrCode(crab.Code);

        if (!string.Equals(
                crab.QrCode,
                expectedQrCode,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "The crab QR code does not match " +
                "its canonical crab identity.");
        }

        return new QrCode
        {
            Code = expectedQrCode,

            EntityType = "crab",

            CrabId = crab.Id,

            BoxId = boxId,

            IsActive = true,

            Payload = JsonSerializer.Serialize(new
            {
                type = "crab",

                crabId = crab.Id,

                crabCode = crab.Code,

                crabsense = $"CRABSENSE:CRAB:{crab.Code}"
            })
        };
    }
}

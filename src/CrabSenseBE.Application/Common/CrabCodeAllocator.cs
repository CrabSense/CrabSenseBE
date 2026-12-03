
using System.Globalization;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Allocates crab identity candidates across legacy and
/// canonical registration workflows.
/// Database constraints provide final concurrency protection.
/// </summary>
public static class CrabCodeAllocator
{
    private const string Prefix = "CRAB-";
    private const string QrPrefix = "QR-";

    /// <summary>
    /// Returns the next available numeric crab identity.
    /// </summary>
    public static async Task<int> NextNumberAsync(
        IUnitOfWork uow,
        CancellationToken ct = default)
    {
        var codes = await AllocateCandidatesAsync(uow, 1, ct);

        return int.Parse(
            codes[0][Prefix.Length..],
            CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Returns a preview without reserving an identity.
    /// </summary>
    public static async Task<string> PeekNextAsync(
        IUnitOfWork uow,
        CancellationToken ct = default)
    {
        var codes = await AllocateCandidatesAsync(uow, 1, ct);

        return codes[0];
    }

    /// <summary>
    /// Allocates a single identity candidate.
    /// </summary>
    public static Task<string> AllocateAsync(
        IUnitOfWork uow,
        CancellationToken ct = default)
        => PeekNextAsync(uow, ct);

    /// <summary>
    /// Allocates distinct candidates for a legacy bulk request.
    /// </summary>
    internal static Task<IReadOnlyList<string>>
        AllocateLegacyBatchAsync(
            IUnitOfWork uow,
            int quantity,
            CancellationToken ct = default)
        => AllocateCandidatesAsync(uow, quantity, ct);

    /// <summary>
    /// Allocates distinct candidates for canonical registration.
    /// </summary>
    internal static Task<IReadOnlyList<string>>
        AllocateRegistrationBatchAsync(
            IUnitOfWork uow,
            int quantity,
            CancellationToken ct = default)
    {
        if (quantity < 1 ||
            quantity > CrabLotStockingRegistrationGuard.MaxBatchSize)
        {
            throw AppException.BadRequest(
                "Invalid registration batch quantity.");
        }

        return AllocateCandidatesAsync(uow, quantity, ct);
    }

    /// <summary>
    /// Considers crab codes, tags, crab QR values,
    /// and existing traceability QR codes.
    ///
    /// Candidates are not reservations.
    /// Callers must persist changes atomically and handle
    /// database uniqueness conflicts.
    /// </summary>
    private static async Task<IReadOnlyList<string>>
        AllocateCandidatesAsync(
            IUnitOfWork uow,
            int quantity,
            CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(uow);

        if (quantity < 1)
        {
            throw AppException.BadRequest(
                "Invalid crab allocation quantity.");
        }

        ct.ThrowIfCancellationRequested();

        var existingCrabs =
            await uow.Crabs.GetAllAsync(ct);

        var existingQrCodes =
            await uow.QrCodes.GetAllAsync(ct);

        var occupiedNumbers = new HashSet<int>();

        foreach (var crab in existingCrabs)
        {
            ct.ThrowIfCancellationRequested();

            AddOccupiedNumber(occupiedNumbers, crab.Code);
            AddOccupiedNumber(occupiedNumbers, crab.Tag);
            AddOccupiedNumber(occupiedNumbers, crab.QrCode);
        }

        foreach (var qr in existingQrCodes)
        {
            ct.ThrowIfCancellationRequested();

            AddOccupiedNumber(occupiedNumbers, qr.Code);
        }

        var result = new List<string>(quantity);

        for (long candidate = 1;
             candidate <= int.MaxValue &&
             result.Count < quantity;
             candidate++)
        {
            ct.ThrowIfCancellationRequested();

            var number = (int)candidate;

            if (!occupiedNumbers.Add(number))
            {
                continue;
            }

            result.Add(
                Prefix +
                number.ToString(
                    "D4",
                    CultureInfo.InvariantCulture));
        }

        if (result.Count != quantity)
        {
            throw AppException.Conflict(
                "Could not allocate enough unique crab codes.");
        }

        return result.AsReadOnly();
    }

    /// <summary>
    /// Recognizes both CRAB- and QR-CRAB- identifiers.
    /// Non-numeric legacy tags are ignored.
    /// </summary>
    private static void AddOccupiedNumber(
        HashSet<int> occupiedNumbers,
        string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        var value = raw.Trim();

        if (value.StartsWith(
                QrPrefix,
                StringComparison.OrdinalIgnoreCase))
        {
            value = value[QrPrefix.Length..];
        }

        if (!value.StartsWith(
                Prefix,
                StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (int.TryParse(
                value[Prefix.Length..],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var number) &&
            number > 0)
        {
            occupiedNumbers.Add(number);
        }
    }
}

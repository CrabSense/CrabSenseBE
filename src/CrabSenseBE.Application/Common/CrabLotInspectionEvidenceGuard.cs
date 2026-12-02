
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Protects registered crab lot evidence images from generic
/// media mutations and external storage deletion.
///
/// Retention begins when the image is registered through the
/// dedicated crab lot image workflow.
/// </summary>
internal static class CrabLotInspectionEvidenceGuard
{
    public const string ReservedEvidenceMarker = "crab-lot-image";

    public static bool IsRegisteredLotEvidence(MediaAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);

        return string.Equals(
                   asset.Notes?.Trim(),
                   ReservedEvidenceMarker,
                   StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Prevents generic uploads from claiming server-controlled
    /// crab lot evidence metadata.
    /// </summary>
    public static void EnsureMarkerIsNotReserved(string? notes)
    {
        if (string.Equals(
                notes?.Trim(),
                ReservedEvidenceMarker,
                StringComparison.OrdinalIgnoreCase))
        {
            throw AppException.BadRequest(
                "The crab lot evidence marker is reserved " +
                "for the dedicated crab lot image upload workflow.");
        }
    }

    /// <summary>
    /// Rejects generic mutations of registered evidence images
    /// and aliases referencing the same storage object.
    /// </summary>
    public static async Task EnsureMediaMutationAllowedAsync(
        IUnitOfWork uow,
        MediaAsset asset,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(uow);
        ArgumentNullException.ThrowIfNull(asset);

        ct.ThrowIfCancellationRequested();

        // Protect evidence before, during, and after inspection.
        if (IsRegisteredLotEvidence(asset))
        {
            throw AppException.Conflict(
                "Registered crab lot evidence images are retained " +
                "and cannot be modified or deleted through generic media operations.");
        }

        if (string.IsNullOrWhiteSpace(asset.StorageKey))
        {
            return;
        }

        // A different MediaAsset may reference the same physical
        // storage object. Protect that object through all aliases.
        var relatedAssets = await uow.MediaAssets.FindAsync(
            item =>
                item.StorageKey == asset.StorageKey,
            ct);

        if (relatedAssets.Any(item =>
                string.Equals(
                    item.Provider,
                    asset.Provider,
                    StringComparison.OrdinalIgnoreCase) &&
                IsRegisteredLotEvidence(item)))
        {
            throw AppException.Conflict(
                "The storage object is referenced by registered " +
                "crab lot evidence and cannot be modified or deleted.");
        }
    }
}

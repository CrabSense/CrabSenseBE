
namespace CrabSenseBE.Application.Common;

/// <summary>
/// Represents registration progress independently of
/// crab lifecycle status and current box occupancy.
/// </summary>
internal sealed record CrabLotRegistrationProgress(
    int TargetQuantity,
    int RegisteredQuantity,
    int RemainingQuantity)
{
    /// <summary>
    /// Creates progress for a validated canonical stocking target.
    /// Invalid persisted quantities must not be silently normalized.
    /// </summary>
    public static CrabLotRegistrationProgress CreateCanonical(
        int targetQuantity,
        int registeredQuantity)
    {
        if (targetQuantity <= 0)
        {
            throw AppException.Conflict(
                "The canonical registration target is invalid.");
        }

        if (registeredQuantity < 0 ||
            registeredQuantity > targetQuantity)
        {
            throw AppException.Conflict(
                "The registered crab quantity is inconsistent " +
                "with the canonical registration target.");
        }

        return new CrabLotRegistrationProgress(
            targetQuantity,
            registeredQuantity,
            targetQuantity - registeredQuantity);
    }

    public static CrabLotRegistrationProgress CreateAdjusted(int targetQuantity, int registeredQuantity)
        => targetQuantity == 0 && registeredQuantity == 0
            ? new CrabLotRegistrationProgress(0, 0, 0)
            : CreateCanonical(targetQuantity, registeredQuantity);

    /// <summary>
    /// Preserves historical legacy quantity calculations.
    /// </summary>
    public static CrabLotRegistrationProgress CreateLegacy(
        int declaredQuantity,
        int declaredDeadOnArrival,
        int registeredQuantity)
    {
        var targetQuantity = Math.Max(
            0,
            declaredQuantity - declaredDeadOnArrival);

        return new CrabLotRegistrationProgress(
            targetQuantity,
            registeredQuantity,
            Math.Max(0, targetQuantity - registeredQuantity));
    }
}

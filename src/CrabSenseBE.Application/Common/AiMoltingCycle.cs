using System.Linq.Expressions;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Common;

public static class AiMoltingCycle
{
    public static readonly TimeSpan Window = TimeSpan.FromHours(3);

    public static Expression<Func<Crab, bool>> ImageOccupant(Guid boxId, Guid? taggedCrabId) =>
        crab => crab.BoxId == boxId
            && (taggedCrabId == null || crab.Id == taggedCrabId)
            && (crab.Status == CrabStatus.Alive
                || crab.Status == CrabStatus.Molting
                || crab.Status == CrabStatus.Quarantined
                || crab.Status == CrabStatus.PendingDeath);

    public static (bool Changed, bool Started) ApplyDetection(
        Crab crab, string label, DateTime observedAt, DateTime now)
    {
        if (crab.Status != CrabStatus.Alive || observedAt <= crab.MoltedAt)
            return default;

        if (crab.MoltingStartedAt is DateTime previousStart)
        {
            // Require a fresh normal result before starting another cycle after a timeout.
            if (label != "normal" || observedAt <= previousStart + Window)
                return default;

            crab.MoltingStartedAt = null;
            crab.UpdatedAt = now;
            return (true, false);
        }

        if (label != "molt")
            return default;

        crab.Status = CrabStatus.Molting;
        crab.Condition = CrabCondition.Molting;
        crab.MoltingStage = "molting";
        crab.MoltingStartedAt = now;
        crab.UpdatedAt = now;
        return (true, true);
    }
}

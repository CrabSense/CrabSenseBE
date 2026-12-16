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

    public static Expression<Func<Crab, bool>> ReviewableOccupant(
        Guid boxId, Guid? taggedCrabId, DateTime observedAt) =>
        crab => crab.BoxId == boxId
            && (taggedCrabId == null || crab.Id == taggedCrabId)
            && crab.Status == CrabStatus.Alive
            && crab.Condition != CrabCondition.Softshell
            && crab.StockedAt <= observedAt
            && (crab.MoltedAt == null || crab.MoltedAt < observedAt);
}

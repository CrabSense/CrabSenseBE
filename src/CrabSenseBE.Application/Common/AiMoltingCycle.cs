using System.Linq.Expressions;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Common;

public static class AiMoltingCycle
{
    public static readonly TimeSpan Window = TimeSpan.FromHours(3);

    // Use the first open alert for a box, even if the notification feed is unavailable.
    public static DateTime? FirstOpenAlert(IEnumerable<Alert> alerts, DateTime now, DateTime since = default) =>
        alerts.Where(a => (a.Status is AlertStatus.Active or AlertStatus.Acknowledged or AlertStatus.InProgress)
                && a.CreatedAt >= since && a.CreatedAt <= now)
            .Select(a => (DateTime?)a.CreatedAt).Min();

    public static DateTime? ActiveDeadline(IEnumerable<Alert> alerts, DateTime now, DateTime since = default)
    {
        var deadline = FirstOpenAlert(alerts, now, since) + Window;
        return deadline > now ? deadline : null;
    }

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

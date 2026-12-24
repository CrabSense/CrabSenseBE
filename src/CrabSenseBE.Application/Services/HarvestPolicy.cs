using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Services;

internal static class HarvestPolicy
{
    public static async Task<FrozenLot> OpenLotAsync(IUnitOfWork uow, Guid area, CancellationToken ct)
    {
        var today = FrozenLotExpiry.BusinessDate(DateTimeOffset.UtcNow);
        var lots = (await uow.FrozenLots.FindAsync(x => x.FarmingAreaId == area
            && x.IsOpenForInbound && x.Status == FrozenLotStatus.Available
            && x.ExpiryDate >= today, ct)).ToList();
        if (lots.Count != 1)
            throw AppException.Conflict("Khu phải có đúng một lô cấp đông còn hạn đang mở.");
        FrozenMonthPolicy.EnsureNewInbound(lots[0], DateTimeOffset.UtcNow);
        return lots[0];
    }

    public static async Task NotifyAfterSaveAsync(this INotificationService notifications,
        string typeCode, string message, Guid? alertId = null, Guid? areaId = null,
        string? severity = null, IReadOnlyDictionary<string, string?>? tokens = null,
        CancellationToken ct = default, IReadOnlyCollection<Guid>? recipientUserIds = null)
    {
        try
        {
            await notifications.NotifyAsync(typeCode, message, alertId, areaId, severity, tokens, ct, recipientUserIds);
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceWarning("Committed {0}, notification failed ({1})", typeCode, error.GetType().Name);
        }
    }
}

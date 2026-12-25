using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Services;

internal static class BoxActivityLog
{
    internal static async Task AddAsync(IUnitOfWork uow, Guid? boxId, Guid userId,
        string action, DateTime at, CancellationToken ct)
    {
        if (boxId is not Guid id || id == Guid.Empty || userId == Guid.Empty)
            return;
        var box = await uow.Boxes.GetByIdAsync(id, ct);
        if (box is null)
            return;
        await uow.OperationLogs.AddAsync(new OperationLog
        {
            UserId = userId,
            EntityType = "Box",
            EntityId = id,
            Action = action,
            Details = box.Code,
            CreatedAt = at.ToUniversalTime()
        }, ct);
    }
}

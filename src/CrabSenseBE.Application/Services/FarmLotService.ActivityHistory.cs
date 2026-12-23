using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

public partial class FarmLotService
{
    public async Task<CrabLotActivityHistoryDto> GetActivityHistoryAsync(Guid id, int offset, CancellationToken ct = default)
    {
        if (offset < 0 || offset > int.MaxValue - 201)
            throw AppException.BadRequest("Offset không hợp lệ.");
        if (await _uow.CrabLots.GetByIdAsync(id, ct) is null)
            throw AppException.NotFound("CrabLot");
        await EnsureLotManageAsync(await LoadLinksAsync(ct), id, ct);

        var logs = await _uow.OperationLogs.Query().AsNoTracking()
            .Where(x => x.EntityType == "CrabLot" && x.EntityId == id)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Select(x => new { x.Id, x.CreatedAt, x.UserId, UserName = x.User == null ? null : x.User.FullName, x.Action, x.Details })
            .Take(offset + 201).ToListAsync(ct);
        var events = logs.Select(x => new CrabLotActivityDto(
            "log:" + x.Id, x.CreatedAt, x.UserId, x.UserName, x.Action, x.Details)).ToList();

        // Area inspection events are persisted in HistoryJson, independently of OperationLog.
        var tasks = await _uow.CrabLotAreaInspections.FindAsync(x => x.CrabLotId == id, ct);
        var incomplete = false;
        var areaEvents = new List<(Guid TaskId, Guid AreaId, int Index, AreaInspectionEvent Event)>();
        foreach (var task in tasks)
        {
            try
            {
                var history = JsonSerializer.Deserialize<List<AreaInspectionEvent>>(task.HistoryJson);
                if (history is null) { incomplete = true; continue; }
                for (var i = 0; i < history.Count; i++)
                    areaEvents.Add((task.Id, task.FarmingAreaId, i, history[i]));
            }
            catch (JsonException) { incomplete = true; }
        }
        var userIds = areaEvents.Select(x => x.Event.ActorId).Distinct().ToArray();
        var areaIds = areaEvents.Select(x => x.AreaId).Distinct().ToArray();
        var users = await _uow.Users.Query().AsNoTracking().Where(x => userIds.Contains(x.Id))
            .Select(x => new { x.Id, x.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var areas = await _uow.FarmingAreas.Query().AsNoTracking().Where(x => areaIds.Contains(x.Id))
            .Select(x => new { x.Id, x.Name }).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        foreach (var item in areaEvents)
        {
            var e = item.Event;
            events.Add(new CrabLotActivityDto($"area:{item.TaskId}:{item.Index}", e.At,
                e.ActorId, users.GetValueOrDefault(e.ActorId), "Area:" + e.Action, e.Notes,
                item.AreaId, areas.GetValueOrDefault(item.AreaId), e.Result, e.ActualQuantity, e.DeadQuantity));
        }
        var ordered = events.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).ToList();
        return new CrabLotActivityHistoryDto(ordered.Skip(offset).Take(200).ToList(), ordered.Count > (long)offset + 200, incomplete);
    }
}

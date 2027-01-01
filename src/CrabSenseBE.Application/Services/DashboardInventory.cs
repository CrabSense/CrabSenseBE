using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

public partial class DashboardService
{
    public async Task<ApiResponse<InventoryDetailDto>> GetInventoryDetailAsync(
        string card, Guid itemId, Guid? farmingAreaId, CancellationToken ct = default)
    {
        var allowed = await AdminSelectionAsync(farmingAreaId, ct);
        if (card is not ("boxes" or "crabs") || itemId == Guid.Empty)
            throw AppException.BadRequest("Thẻ hoặc mã đối tượng không hợp lệ.");
        var now = DateTime.UtcNow;
        var cards = new DashboardCards(_uow, allowed, now);
        var detail = await cards.InventoryDetailAsync(card, itemId, farmingAreaId,
            ScopeVersion(farmingAreaId, allowed), ct);
        return ApiResponse<InventoryDetailDto>.Ok(detail);
    }
}

internal sealed partial class DashboardCards
{
    // The list, detail and area rollups use the same current occupancy and molt evidence.
    private IQueryable<DashboardCardRowDto> InventoryRows(string card) =>
        card == "crabs" ? Living() : Boxes().Select(b => new DashboardCardRowDto
        {
            Id = b.Id, BoxId = b.Id, Code = b.Code, AreaId = b.AreaId, RowId = b.RowId, RowCode = b.RowCode,
            BoxCapacity = CrabRegistrationRules.BoxCapacity,
            RowName = b.RowName, TierNumber = b.TierNumber, ColumnNumber = b.ColumnNumber,
            State = b.Occupied ? "occupied" : b.Available ? "available" : "unavailable",
            ReasonCode = b.Occupied || b.Available ? null : b.BlockReason
        });

    internal async Task<DashboardCardPageDto> InventoryPageAsync(string card, int page, string? state,
        DashboardCardFilters filters, string? search, CancellationToken ct, Guid[]? matchingBoxes = null,
        bool reviewOnly = false)
    {
        if (filters.CrabLotId == Guid.Empty ||
            filters.Reason is not (null or "maintenance" or "held" or "inactiveArea" or "inactiveRow" or "notReady"))
            throw AppException.BadRequest("Bộ lọc không hợp lệ.");

        var options = await Boxes().Select(b => new { b.RowId, b.AreaId, b.RowCode, b.RowName })
            .Distinct().OrderBy(r => r.RowCode).ThenBy(r => r.RowId)
            .Select(r => new DashboardRowOptionDto(r.RowId, r.AreaId, r.RowCode, r.RowName)).ReadListAsync(ct);
        if (filters.RowId is Guid requested && !options.Any(r => r.Id == requested))
            throw AppException.BadRequest("Dãy không thuộc phạm vi đã chọn hoặc không còn hộp.");

        var query = InventoryRows(card);
        List<InventoryLotDto>? lots = null;
        if (card == "crabs")
        {
            lots = await (from c in query
                          join l in uow.CrabLots.Query() on c.LotId equals l.Id
                          select new { l.Id, l.LotCode }).Distinct().OrderBy(l => l.LotCode)
                .Select(l => new InventoryLotDto(l.Id, l.LotCode)).ReadListAsync(ct);
            if (filters.CrabLotId is Guid lotId)
            {
                if (!lots.Any(l => l.Id == lotId)) throw AppException.BadRequest("Lô không thuộc danh sách cua đang nuôi.");
                query = query.Where(c => c.LotId == lotId);
            }
            if (filters.Condition != null)
            {
                if (!Enum.TryParse<CrabCondition>(filters.Condition, out var condition) ||
                    !Enum.IsDefined(condition) || condition.ToString() != filters.Condition)
                    throw AppException.BadRequest("Tình trạng cua không hợp lệ.");
                var matches = uow.Crabs.Query().Where(c => c.Condition == condition).Select(c => c.Id);
                query = query.Where(c => matches.Contains(c.Id));
            }
            if (!string.IsNullOrEmpty(search))
            {
                var matchingLots = uow.CrabLots.Query().Where(l => l.LotCode.ToLower().Contains(search));
                query = query.Where(c => c.Code.ToLower().Contains(search) || c.BoxCode!.ToLower().Contains(search)
                    || matchingLots.Any(l => l.Id == c.LotId));
            }
        }
        else
        {
            if (filters.Reason != null) query = query.Where(b => b.ReasonCode == filters.Reason);
            if (!string.IsNullOrEmpty(search))
            {
                var matches = Living().Where(c => c.Code.ToLower().Contains(search));
                query = query.Where(b => b.Code.ToLower().Contains(search) || matches.Any(c => c.BoxId == b.Id));
            }
        }

        if (filters.RowId is Guid rowId) query = query.Where(x => x.RowId == rowId);
        if (filters.ItemId is Guid itemId) query = query.Where(x => x.Id == itemId);
        if (matchingBoxes != null) query = query.Where(x => matchingBoxes.Contains(x.Id));
        if (reviewOnly)
        {
            // Apply the very same reconciliation as the drawer before counting/paging.
            // Only occupied boxes can have a current resident, pending death or open assignment.
            var candidates = await query.Where(x => x.State == "occupied").ReadListAsync(ct);
            await AttachOccupantsAsync(candidates, card, ct);
            var flagged = candidates.Where(x => x.ReviewReason != null).Select(x => x.Id).ToArray();
            query = query.Where(x => flagged.Contains(x.Id));
        }
        // Facets cover every matching page, before filtering by state.
        var groups = await query.GroupBy(x => new { x.State, ReasonCode = card == "boxes" ? x.ReasonCode : null })
            .Select(g => new { g.Key.State, g.Key.ReasonCode, Count = g.Count() }).ReadListAsync(ct);
        var counts = groups.GroupBy(g => g.State!).ToDictionary(g => g.Key, g => g.Sum(x => x.Count));
        var reasons = groups.Where(g => g.ReasonCode != null).ToDictionary(g => g.ReasonCode!, g => g.Count);
        var total = state == null ? counts.Values.Sum() : counts.GetValueOrDefault(state);
        if (state != null) query = query.Where(x => x.State == state);
        var sorted = filters.Sort == "desc" ? query.OrderByDescending(x => x.Code) : query.OrderBy(x => x.Code);
        var offset = (page - 1) * filters.PageSize;
        var items = await sorted.ThenBy(x => x.Id).Skip(offset).Take(filters.PageSize).ReadListAsync(ct);
        await AttachOccupantsAsync(items, card, ct);
        return new(items, page, total > offset + filters.PageSize, now)
        {
            PageSize = filters.PageSize, TotalCount = total, StateCounts = counts, RowOptions = options,
            LotOptions = lots, ReasonCounts = card == "boxes" ? reasons : null
        };
    }

    // Only enrich the requested page. Compare the flag, current location and open allocations
    // independently. Never choose an arbitrary occupant if several crabs reference one box.
    private async Task AttachOccupantsAsync(IReadOnlyList<DashboardCardRowDto> items, string card, CancellationToken ct)
    {
        if (items.Count == 0) return;
        var ids = items.Select(i => i.BoxId!.Value).Distinct().ToArray();
        var crabs = uow.Crabs.Query();
        var flags = (await uow.Boxes.Query().Where(b => ids.Contains(b.Id))
            .Select(b => new
            {
                b.Id, b.IsOccupied, b.Status,
                Pending = crabs.Any(c => c.BoxId == b.Id && c.StockedAt <= now && c.Status == CrabStatus.PendingDeath)
            }).ReadListAsync(ct)).ToDictionary(b => b.Id);
        var residents = (await (from row in Living()
                                where ids.Contains(row.BoxId!.Value)
                                join c in uow.Crabs.Query() on row.Id equals c.Id
                                join l in uow.CrabLots.Query() on c.CrabLotId equals l.Id into lots
                                from lot in lots.DefaultIfEmpty()
                                select new { row.BoxId, row.State, c.Id, c.Code, c.Condition, c.Status,
                                    c.StockedAt, c.InitialWeightGram, c.WeightGram, LotCode = lot == null ? null : lot.LotCode })
            .ReadListAsync(ct)).ToLookup(c => c.BoxId!.Value);
        var residentIds = residents.SelectMany(g => g.Select(c => c.Id)).ToArray();
        var open = await uow.CrabBoxAllocations.Query()
            .Where(a => a.StartTime <= now && a.EndTime == null &&
                (ids.Contains(a.BoxId) || residentIds.Contains(a.CrabId)))
            .Select(a => new { a.BoxId, a.CrabId }).ReadListAsync(ct);
        var byBox = open.ToLookup(a => a.BoxId);
        var byCrab = open.ToLookup(a => a.CrabId);
        foreach (var item in items)
        {
            var boxId = item.BoxId!.Value;
            var occupants = residents[boxId].ToList();
            var assignments = byBox[boxId].ToList();
            var crab = card == "crabs" ? occupants.FirstOrDefault(c => c.Id == item.Id)
                : occupants.Count == 1 ? occupants[0] : null;
            if (crab != null)
            {
                item.CurrentCrab = new(crab.Id, crab.Code, crab.LotCode, crab.StockedAt, crab.InitialWeightGram,
                    crab.WeightGram, crab.Status.ToString(), crab.Condition.ToString(), crab.State == "molted");
                item.LotCode = crab.LotCode;
            }
            var box = flags.GetValueOrDefault(boxId);
            item.ReviewReason = occupants.Count > 1 || assignments.Count > 1 ||
                (crab != null && byCrab[crab.Id].Count() > 1) ? "duplicate"
                : box?.Pending == true ? "pendingDeath"
                : assignments.SingleOrDefault()?.CrabId != crab?.Id ? "allocationMismatch"
                : box == null || box.IsOccupied != (crab != null) ||
                    (card == "crabs" && crab == null) ||
                    (card == "boxes" && (item.State == "occupied") != (crab != null)) ||
                    (crab != null && box.Status?.Trim().ToLowerInvariant() is "empty" or "maintenance")
                    ? "boxMismatch" : null;
        }
    }

    internal async Task<DashboardCardRowDto> BoxAsync(Guid id, CancellationToken ct)
    {
        var items = await InventoryRows("boxes").Where(x => x.Id == id).ReadListAsync(ct);
        var box = items.SingleOrDefault() ?? throw AppException.NotFound("Box");
        await AttachOccupantsAsync(items, "boxes", ct);
        return box;
    }

    internal async Task<InventoryDetailDto> InventoryDetailAsync(string card, Guid itemId,
        Guid? areaId, string scopeVersion, CancellationToken ct)
    {
        var items = await InventoryRows(card).Where(x => x.Id == itemId).ReadListAsync(ct);
        var item = items.SingleOrDefault() ?? throw AppException.NotFound("Dashboard item");
        await AttachOccupantsAsync(items, card, ct);
        // Check historical box scope too: a crab may have moved between farms.
        var history = await (from a in uow.CrabBoxAllocations.Query()
                             join b in Boxes() on a.BoxId equals b.Id
                             join c in uow.Crabs.Query() on a.CrabId equals c.Id
                             where a.StartTime <= now && (card == "boxes" ? a.BoxId == itemId : a.CrabId == itemId)
                             orderby a.StartTime descending, a.Id
                             select new InventoryAssignmentDto(b.Code, c.Code, a.StartTime, a.EndTime))
            .Take(11).ReadListAsync(ct);
        return new(areaId, scopeVersion, now, item, history.Take(10).ToList(), history.Count > 10);
    }
}

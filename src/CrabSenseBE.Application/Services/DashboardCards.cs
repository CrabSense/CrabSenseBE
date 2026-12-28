using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

/// <summary>Shared projections for the overview and its drill-downs. Lot/period filters belong to KPI Summary only.</summary>
internal sealed class DashboardCards(IUnitOfWork uow, HashSet<Guid>? areas, DateTime now)
{
    private readonly Guid[]? _ids = areas?.ToArray();
    // UTC+7 midnight, inclusive. Keep all comparisons against the same UTC instant.
    private readonly DateTime _start = now.AddHours(7).Date.AddHours(-7);

    private sealed class Location
    {
        public Guid Id { get; init; }
        public Guid AreaId { get; init; }
        public string Code { get; init; } = "";
        public bool Active { get; init; }
        public bool Occupied { get; init; }
        public bool Available { get; init; }
    }

    private IQueryable<Location> Boxes()
    {
        var allocations = uow.CrabBoxAllocations.Query();
        var crabs = uow.Crabs.Query();
        return from b in uow.Boxes.Query().AsNoTracking()
               join row in uow.FarmingRows.Query() on b.FarmingRowId equals row.Id
               join area in uow.FarmingAreas.Query() on row.FarmingAreaId equals area.Id
               where _ids == null || _ids.Contains(row.FarmingAreaId)
               let status = (b.Status ?? "").Trim().ToLower()
               let occupied = b.IsOccupied
                    || allocations.Any(a => a.BoxId == b.Id && a.StartTime <= now && a.EndTime == null)
                    || crabs.Any(c => c.BoxId == b.Id && c.StockedAt <= now &&
                        (c.Status == CrabStatus.Alive || c.Status == CrabStatus.Molting ||
                         c.Status == CrabStatus.Quarantined || c.Status == CrabStatus.PendingDeath))
               select new Location
               {
                   Id = b.Id, AreaId = row.FarmingAreaId, Code = b.Code,
                   Active = b.IsOccupied || status == BoxStatuses.Active || status == BoxStatuses.Molting,
                   Occupied = occupied,
                   Available = !occupied && status == BoxStatuses.Empty && row.IsActive && area.IsActive
                       && row.Status == FarmStatus.Active && area.Status == FarmStatus.Active
                       && (b.StockingHoldExpiresAt == null || b.StockingHoldExpiresAt <= now)
               };
    }

    private IQueryable<DashboardCardRowDto> Living()
    {
        var molts = uow.MoltingRecords.Query();
        return from crab in uow.Crabs.Query().AsNoTracking()
               join box in Boxes() on crab.BoxId equals box.Id
               where crab.StockedAt <= now && (crab.Status == CrabStatus.Alive ||
                    crab.Status == CrabStatus.Molting || crab.Status == CrabStatus.Quarantined)
               // A legacy timestamp must never resurrect a voided record.
               let molted = molts.Any(m => m.CrabId == crab.Id && !m.IsVoided &&
                       m.Result.ToLower() == "success" && (m.CompletedAt ?? m.MoltTime) <= now)
                   || (crab.MoltedAt != null && crab.MoltedAt <= now &&
                       !molts.Any(m => m.CrabId == crab.Id))
               select new DashboardCardRowDto
               {
                   Id = crab.Id, Code = crab.Code, AreaId = box.AreaId, BoxCode = box.Code,
                   State = molted ? "molted" : "unmolted"
               };
    }

    private IQueryable<DashboardCardRowDto> Devices()
    {
        // Explicit area or row only. Do not multiply a controller by its number of probes.
        var rows = uow.FarmingRows.Query();
        return from device in uow.Devices.Query().AsNoTracking()
               where device.EdgeState != "Revoked" && device.EdgeState != "Rejected"
               let rowArea = rows.Where(r => r.Id == device.FarmingRowId).Select(r => (Guid?)r.FarmingAreaId).FirstOrDefault()
               let area = device.FarmingAreaId ?? rowArea
               where area.HasValue && (_ids == null || _ids.Contains(area.Value))
                    && (device.FarmingRowId == null || rowArea == area)
               select new DashboardCardRowDto
               {
                   Id = device.Id, Code = device.DeviceCode, AreaId = area.Value,
                   OccurredAt = device.LastSeenAt,
                   State = device.Status == DeviceStatus.Maintenance ? "maintenance"
                        : device.EdgeState == "Pending" || device.EdgeState == "Unprovisioned" ? "unknown"
                        : device.Status == DeviceStatus.Online ? "online"
                        : device.Status == DeviceStatus.Offline ? "offline" : "unknown"
               };
    }

    private sealed class ProductionEvent
    {
        public Guid CrabId { get; init; }
        public Guid? BoxId { get; init; }
        public DateTime At { get; init; }
        public decimal? Weight { get; init; }
    }

    private IQueryable<ProductionEvent> Events(string card)
    {
        var allocations = uow.CrabBoxAllocations.Query();
        return card switch
        {
            // Registration can precede approval. Only the first physical allocation counts.
            "stocking" => from a in allocations
                          join c in uow.Crabs.Query() on a.CrabId equals c.Id
                          where c.InitialBoxAllocationId != null
                              ? c.InitialBoxAllocationId == a.Id
                              : !allocations.Any(prev => prev.CrabId == a.CrabId && prev.StartTime < a.StartTime)
                          select new ProductionEvent { CrabId = a.CrabId, BoxId = a.BoxId, At = a.StartTime },
            "molting" => uow.MoltingRecords.Query()
                .Where(m => !m.IsVoided && m.Result.ToLower() == "success")
                .Select(m => new ProductionEvent { CrabId = m.CrabId, BoxId = m.BoxId, At = m.CompletedAt ?? m.MoltTime }),
            "harvest" => uow.CrabHarvestHistories.Query()
                .Select(h => new ProductionEvent
                {
                    CrabId = h.CrabId, BoxId = h.HarvestLine == null ? null : h.HarvestLine.BoxId,
                    At = h.HarvestedAt, Weight = h.WeightGram
                }),
            "mortality" => uow.CrabMortalityRecords.Query()
                .Where(d => d.ConfirmationStatus == "Confirmed")
                .Select(d => new ProductionEvent { CrabId = d.CrabId, BoxId = d.BoxId, At = d.MortalityDate }),
            _ => throw AppException.BadRequest("Thẻ tổng quan không hợp lệ.")
        };
    }

    private IQueryable<DashboardCardRowDto> Today(string card)
    {
        var allocations = uow.CrabBoxAllocations.Query();
        // Preserve the event's box, including after transfer, death or harvest. Legacy
        // rows without a snapshot use the allocation at the event time, never the whole lot.
        var events = from e in Events(card)
                     where e.At >= _start && e.At <= now
                     let boxId = e.BoxId ?? allocations.Where(a => a.CrabId == e.CrabId &&
                             a.StartTime <= e.At && (a.EndTime == null || a.EndTime >= e.At))
                         .OrderByDescending(a => a.StartTime).ThenBy(a => a.Id)
                         .Select(a => (Guid?)a.BoxId).FirstOrDefault()
                     join box in Boxes() on boxId equals box.Id
                     join crab in uow.Crabs.Query() on e.CrabId equals crab.Id
                     select new DashboardCardRowDto
                     {
                         Id = crab.Id, Code = crab.Code, AreaId = box.AreaId, BoxCode = box.Code,
                         LotId = crab.CrabLotId,
                         OccurredAt = e.At, WeightGram = e.Weight
                     };
        return events;
    }

    private async Task<int> DailyCountAsync(string card, CancellationToken ct) =>
        (await Today(card).GroupBy(_ => 1)
            .Select(g => g.Select(e => e.Id).Distinct().Count()).ReadListAsync(ct)).SingleOrDefault();

    public async Task<DashboardCardPageDto> PageAsync(string card, int page, CancellationToken ct)
    {
        const int size = 25;
        if (page < 1 || page > 100000) throw AppException.BadRequest("Trang không hợp lệ.");
        IQueryable<DashboardCardRowDto>? current = card switch
        {
            "crabs" => Living(),
            "boxes" => Boxes().Select(b => new DashboardCardRowDto
            {
                Id = b.Id, Code = b.Code, AreaId = b.AreaId,
                State = b.Occupied ? "occupied" : b.Available ? "available" : "unavailable"
            }),
            "devices" => Devices(),
            _ => null
        };
        var offset = (page - 1) * size;
        // Page by crab, so multiple successful records never split one crab across pages.
        var rows = current is not null
            ? await current.OrderBy(c => c.Code).ThenBy(c => c.Id).Skip(offset).Take(size + 1).ReadListAsync(ct)
            : await Today(card).GroupBy(e => e.Id)
                .OrderByDescending(g => g.Max(e => e.OccurredAt)).ThenBy(g => g.Key)
                .Skip(offset).Take(size + 1)
                .Select(g => g.OrderByDescending(e => e.OccurredAt).ThenBy(e => e.BoxCode).First())
                .ReadListAsync(ct);
        if (current is null && rows.Count > 0)
        {
            var lotIds = rows.Select(row => row.LotId).Distinct().ToArray();
            var codes = (await uow.CrabLots.Query().Where(l => lotIds.Contains(l.Id))
                .Select(l => new { l.Id, l.LotCode }).ReadListAsync(ct)).ToDictionary(l => l.Id, l => l.LotCode);
            foreach (var row in rows)
                if (row.LotId is Guid id) row.LotCode = codes.GetValueOrDefault(id);
        }
        return new(rows.Take(size).ToList(), page, rows.Count > size, now);
    }

    public async Task<DashboardOverviewDto> OverviewAsync(
        UserRole? role, DashboardKpiSummaryDto summary, CancellationToken ct)
    {
        var boxes = Boxes();
        var boxCounts = (await boxes.GroupBy(_ => 1).Select(g => new
        {
            Total = g.Count(), Active = g.Count(b => b.Active),
            Occupied = g.Count(b => b.Occupied), Available = g.Count(b => b.Available)
        }).ReadListAsync(ct)).SingleOrDefault();
        var totalCrabs = (await (from crab in uow.Crabs.Query()
                                join box in boxes on crab.BoxId equals box.Id
                                select crab.Id).GroupBy(_ => 1).Select(g => g.Count()).ReadListAsync(ct)).SingleOrDefault();
        var living = await Living().GroupBy(c => c.State)
            .Select(g => new { State = g.Key, Count = g.Count() }).ReadListAsync(ct);
        var equipment = await Devices().GroupBy(d => d.State)
            .Select(g => new { State = g.Key, Count = g.Count() }).ReadListAsync(ct);
        int DeviceCount(string state) => equipment.Where(d => d.State == state).Sum(d => d.Count);
        var totalDevices = equipment.Sum(d => d.Count);
        var online = DeviceCount("online");
        var alerts = (await AlertService.Open(AlertService.VisibleAlerts(uow, areas, role))
            .GroupBy(_ => 1).Select(g => new
            {
                Total = g.Count(),
                Critical = g.Count(a => a.Severity == AlertSeverity.Critical),
                Eligible = g.Count(a => a.Status == AlertStatus.Active && a.IncidentType != "crab_molting")
            }).ReadListAsync(ct)).SingleOrDefault();

        var stocked = (await Today("stocking").GroupBy(_ => 1).Select(g => new
        {
            Crabs = g.Select(e => e.Id).Distinct().Count(),
            Lots = g.Select(e => e.LotId).Distinct().Count()
        }).ReadListAsync(ct)).SingleOrDefault();
        var molted = await DailyCountAsync("molting", ct);
        var dead = await DailyCountAsync("mortality", ct);
        var weights = await Today("harvest").GroupBy(e => e.Id)
            .Select(g => g.OrderByDescending(e => e.OccurredAt).ThenBy(e => e.BoxCode)
                .Select(e => e.WeightGram).First()).ReadListAsync(ct);
        return new DashboardOverviewDto(boxCounts?.Total ?? 0, totalCrabs, boxCounts?.Active ?? 0,
            alerts?.Total ?? 0, totalDevices == 0 ? null : Math.Round(online * 100d / totalDevices, 1), now, summary)
        {
            LivingCrabs = living.Sum(c => c.Count),
            MoltedCrabs = living.Where(c => c.State == "molted").Sum(c => c.Count),
            OccupiedBoxes = boxCounts?.Occupied ?? 0, AvailableBoxes = boxCounts?.Available ?? 0,
            CriticalAlerts = alerts?.Critical ?? 0,
            AcknowledgeableAlerts = role == UserRole.FarmAdministrator ? (alerts?.Eligible ?? 0) : 0,
            TotalDevices = totalDevices, OnlineDevices = online,
            OfflineDevices = DeviceCount("offline"), MaintenanceDevices = DeviceCount("maintenance"),
            StockedToday = stocked?.Crabs ?? 0, StockedLotsToday = stocked?.Lots ?? 0,
            MoltedToday = molted, HarvestedToday = weights.Count, DeathsToday = dead,
            HarvestWeightTodayKg = weights.Contains(null) ? null : weights.Sum() / 1000m
        };
    }
}

using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

/// <summary>Shared projections for the overview and its drill-downs. Lot/period filters belong to KPI Summary only.</summary>
internal sealed partial class DashboardCards(IUnitOfWork uow, HashSet<Guid>? areas, DateTime now)
{
    private readonly Guid[]? _ids = areas?.ToArray();
    // UTC+7 midnight, inclusive. Keep all comparisons against the same UTC instant.
    private readonly DateTime _start = now.AddHours(7).Date.AddHours(-7);

    internal sealed class Location
    {
        public Guid Id { get; init; }
        public Guid RowId { get; init; }
        public string RowCode { get; init; } = "";
        public string RowName { get; init; } = "";
        public int? TierNumber { get; init; }
        public int? ColumnNumber { get; init; }
        public string? BlockReason { get; init; }
        public bool Maintenance { get; init; }
        public Guid AreaId { get; init; }
        public string Code { get; init; } = "";
        public bool Active { get; init; }
        public bool Occupied { get; init; }
        public bool Available { get; init; }
    }

    internal IQueryable<Location> Boxes()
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
                   Id = b.Id, AreaId = row.FarmingAreaId, RowId = row.Id, Code = b.Code,
                   RowCode = row.Code, RowName = row.Name, TierNumber = b.TierNumber, ColumnNumber = b.ColumnNumber,
                   BlockReason = !area.IsActive || area.Status != FarmStatus.Active ? "inactiveArea"
                       : !row.IsActive || row.Status != FarmStatus.Active ? "inactiveRow"
                       : status == BoxStatuses.Maintenance ? "maintenance"
                       : b.StockingHoldExpiresAt > now ? "held" : "notReady",
                   Maintenance = !occupied && status == BoxStatuses.Maintenance,
                   Active = b.IsOccupied || status == BoxStatuses.Active || status == BoxStatuses.Molting,
                   Occupied = occupied,
                   Available = !occupied && status == BoxStatuses.Empty && row.IsActive && area.IsActive
                       && row.Status == FarmStatus.Active && area.Status == FarmStatus.Active
                       && (b.StockingHoldExpiresAt == null || b.StockingHoldExpiresAt <= now)
               };
    }

    internal IQueryable<DashboardCardRowDto> Living()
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
                   Id = crab.Id, Code = crab.Code, AreaId = box.AreaId, RowId = box.RowId, BoxCode = box.Code,
                   RowCode = box.RowCode, RowName = box.RowName, TierNumber = box.TierNumber,
                   ColumnNumber = box.ColumnNumber, LotId = crab.CrabLotId,
                   State = molted ? "molted" : "unmolted"
               };
    }

    private readonly FarmDeviceInventory _inventory = new(uow, areas, now);

    internal IQueryable<DashboardCardRowDto> DeviceIdentities() =>
        _inventory.Scope().Select(x => new DashboardCardRowDto
        {
            Id = x.Device.Id, Code = x.Device.DeviceCode, DeviceName = x.Device.Name,
            AreaId = x.AreaId, RowId = x.Device.FarmingRowId
        });

    private sealed class ProductionEvent
    {
        public Guid EventId { get; init; }
        public Guid CrabId { get; init; }
        public Guid? BoxId { get; init; }
        public DateTime At { get; init; }
        public decimal? Weight { get; init; }
        public string? Source { get; init; }
        public MortalityCause? Cause { get; init; }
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
                          select new ProductionEvent { EventId = a.Id, CrabId = a.CrabId, BoxId = a.BoxId,
                              At = a.StartTime, Weight = c.InitialWeightGram },
            "molting" => uow.MoltingRecords.Query()
                .Where(m => !m.IsVoided && m.Result.ToLower() == "success")
                .Select(m => new ProductionEvent { EventId = m.Id, CrabId = m.CrabId, BoxId = m.BoxId,
                    At = m.CompletedAt ?? m.MoltTime, Source = m.Source }),
            "harvest" => uow.CrabHarvestHistories.Query()
                .Select(h => new ProductionEvent
                {
                    EventId = h.Id, CrabId = h.CrabId, BoxId = h.HarvestLine == null ? null : h.HarvestLine.BoxId,
                    At = h.HarvestedAt, Weight = h.WeightGram
                }),
            "mortality" => uow.CrabMortalityRecords.Query()
                .Where(d => d.ConfirmationStatus == "Confirmed")
                .Select(d => new ProductionEvent { EventId = d.Id, CrabId = d.CrabId, BoxId = d.BoxId,
                    At = d.MortalityDate, Weight = d.WeightGram, Cause = d.Cause }),
            _ => throw AppException.BadRequest("Thẻ tổng quan không hợp lệ.")
        };
    }

    private IQueryable<DashboardCardRowDto> Today(string card) => ProductionRows(card, _start);

    internal IQueryable<DashboardCardRowDto> ProductionRows(string card, DateTime fromUtc)
    {
        var allocations = uow.CrabBoxAllocations.Query();
        // Preserve the event's box, including after transfer, death or harvest. Legacy
        // rows without a snapshot use the allocation at the event time, never the whole lot.
        var events = from e in Events(card)
                     where e.At >= fromUtc && e.At <= now
                     let boxId = e.BoxId ?? allocations.Where(a => a.CrabId == e.CrabId &&
                             a.StartTime <= e.At && (a.EndTime == null || a.EndTime >= e.At))
                         .OrderByDescending(a => a.StartTime).ThenBy(a => a.Id)
                         .Select(a => (Guid?)a.BoxId).FirstOrDefault()
                     join box in Boxes() on boxId equals box.Id
                     join crab in uow.Crabs.Query() on e.CrabId equals crab.Id
                     select new DashboardCardRowDto
                     {
                         Id = crab.Id, EventId = e.EventId, Code = crab.Code, AreaId = box.AreaId, BoxCode = box.Code,
                         EventBoxId = box.Id,
                         LotId = crab.CrabLotId, RowId = box.RowId, RowCode = box.RowCode, RowName = box.RowName,
                         TierNumber = box.TierNumber, ColumnNumber = box.ColumnNumber,
                         OccurredAt = e.At, WeightGram = e.Weight, EventSource = e.Source, DeathCause = e.Cause
                     };
        return events;
    }

    public async Task<DashboardCardPageDto> PageAsync(string card, int page, CancellationToken ct,
        string? state = null, DashboardCardFilters? filters = null)
    {
        filters ??= new();
        var size = filters.PageSize;
        var search = filters.Search?.Trim().ToLowerInvariant();
        if (page is < 1 or > 100000 || size is not (10 or 25 or 50))
            throw AppException.BadRequest("Phân trang không hợp lệ.");
        if (search?.Length > 80 || filters.RowId == Guid.Empty || filters.ItemId == Guid.Empty ||
            (filters.ItemId.HasValue && card is not ("boxes" or "crabs")) ||
            (filters.RowId.HasValue && card is not ("boxes" or "devices")) ||
            (filters.Sort != null && (card is not ("boxes" or "crabs") || filters.Sort is not ("asc" or "desc"))))
            throw AppException.BadRequest("Bộ lọc không hợp lệ.");
        var validState = card switch
        {
            "devices" => state is null or "online" or "offline" or "unknown" or "maintenance" or "error",
            "boxes" => state is null or "occupied" or "available" or "unavailable",
            "crabs" => state is null or "molted" or "unmolted",
            "stocking" or "molting" or "harvest" or "mortality" => state is null,
            _ => false
        };
        if (!validState) throw AppException.BadRequest("Thẻ hoặc trạng thái không hợp lệ.");

        var offset = (page - 1) * size;
        if (card == "devices")
        {
            var all = await _inventory.ReadAsync(ct, details: true);
            if (filters.RowId is Guid selectedRow)
            {
                if (_ids?.Length != 1 || !await uow.FarmingRows.AnyAsync(r =>
                        r.Id == selectedRow && r.FarmingAreaId == _ids[0], ct))
                    throw AppException.BadRequest("Dãy không thuộc khu nuôi đã chọn.");
                all = all.Where(d => d.RowId == selectedRow).ToList();
            }
            var filtered = all.Where(d => (state == null || d.State == state) &&
                (string.IsNullOrEmpty(search) || d.Code.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    d.DeviceName?.Contains(search, StringComparison.OrdinalIgnoreCase) == true)).ToList();
            var devices = filtered.OrderBy(d => d.DeviceKind == "camera").ThenBy(d => d.Code, StringComparer.Ordinal)
                .ThenBy(d => d.Id).Skip(offset).Take(size).ToList();
            return new(devices, page, filtered.Count > offset + size, now)
                { DeviceTotals = FarmDeviceInventory.Counts(all), PageSize = size, TotalCount = filtered.Count };
        }

        List<DashboardRowOptionDto>? options = null;
        if (card == "boxes")
        {
            // Derive choices from the whole authorized inventory, never just the current page.
            options = await Boxes().Select(b => new { b.RowId, b.AreaId, b.RowCode, b.RowName })
                .Distinct().OrderBy(r => r.RowCode).ThenBy(r => r.RowId)
                .Select(r => new DashboardRowOptionDto(r.RowId, r.AreaId, r.RowCode, r.RowName)).ReadListAsync(ct);
            if (filters.RowId is Guid requested && !options.Any(r => r.Id == requested))
                throw AppException.BadRequest("Dãy không thuộc phạm vi đã chọn hoặc không còn hộp.");
        }
        var query = card switch
        {
            "crabs" => Living(),
            "boxes" => Boxes().Select(b => new DashboardCardRowDto
            {
                Id = b.Id, Code = b.Code, AreaId = b.AreaId, RowId = b.RowId, RowCode = b.RowCode,
                RowName = b.RowName, TierNumber = b.TierNumber, ColumnNumber = b.ColumnNumber,
                State = b.Occupied ? "occupied" : b.Available ? "available" : "unavailable",
                ReasonCode = b.Occupied || b.Available ? null : b.BlockReason
            }),
            _ => Today(card)
        };
        if (filters.RowId is Guid rowId) query = query.Where(x => x.RowId == rowId);
        if (filters.ItemId is Guid itemId) query = query.Where(x => x.Id == itemId);
        if (!string.IsNullOrEmpty(search)) query = query.Where(x => x.Code.ToLower().Contains(search));

        int total;
        Dictionary<string, int>? counts = null;
        List<DashboardCardRowDto> items;
        if (card is "crabs" or "boxes")
        {
            // State tiles reflect the same search and row, before the state filter.
            counts = (await query.GroupBy(x => x.State)
                .Select(g => new { State = g.Key, Count = g.Count() }).ReadListAsync(ct))
                .ToDictionary(x => x.State!, x => x.Count);
            total = state == null ? counts.Values.Sum() : counts.GetValueOrDefault(state);
            if (state != null) query = query.Where(x => x.State == state);
            var sorted = filters.Sort == "desc" ? query.OrderByDescending(x => x.Code) : query.OrderBy(x => x.Code);
            items = await sorted.ThenBy(x => x.Id).Skip(offset).Take(size).ReadListAsync(ct);
        }
        else
        {
            // A crab is counted once per Vietnam day, even with multiple successful records.
            total = (await query.GroupBy(_ => 1).Select(g => g.Select(x => x.Id).Distinct().Count())
                .ReadListAsync(ct)).SingleOrDefault();
            items = await query.GroupBy(e => e.Id)
                .OrderByDescending(g => g.Max(e => e.OccurredAt)).ThenBy(g => g.Key)
                .Skip(offset).Take(size)
                .Select(g => g.OrderByDescending(e => e.OccurredAt).ThenBy(e => e.BoxCode).ThenBy(e => e.EventId).First())
                .ReadListAsync(ct);
        }
        if (card != "boxes" && items.Count > 0)
        {
            var lotIds = items.Select(row => row.LotId).Distinct().ToArray();
            var codes = (await uow.CrabLots.Query().Where(l => lotIds.Contains(l.Id))
                .Select(l => new { l.Id, l.LotCode }).ReadListAsync(ct)).ToDictionary(l => l.Id, l => l.LotCode);
            foreach (var row in items)
                if (row.LotId is Guid id) row.LotCode = codes.GetValueOrDefault(id);
        }
        return new(items, page, total > offset + size, now)
            { PageSize = size, TotalCount = total, StateCounts = counts, RowOptions = options };
    }

    internal IQueryable<Alert> OpenAlerts(UserRole? role) =>
        AlertService.Open(AlertService.VisibleAlerts(uow, areas, role))
            .AsNoTracking().Select(a => new Alert
            {
                Id = a.Id, FarmingAreaId = a.FarmingAreaId, SensorId = a.SensorId, ReviewCrabId = a.ReviewCrabId,
                SourceId = a.SourceId, SourceType = a.SourceType, IncidentType = a.IncidentType,
                AcknowledgedAt = a.AcknowledgedAt, ProcessingStartedAt = a.ProcessingStartedAt,
                Status = a.Status, Severity = a.Severity, CreatedAt = a.CreatedAt,
                LastOccurredAt = a.LastOccurredAt, OccurrenceCount = a.OccurrenceCount
            });

    public async Task<DashboardOverviewDto> OverviewAsync(
        UserRole? role, DashboardKpiSummaryDto? summary, CancellationToken ct, bool allowPartial = false)
    {
        var unavailable = new List<string>();
        var anySuccess = false;
        // Run sequentially on one DbContext. Never suppress validation, permission or cancellation errors.
        async Task<T?> Read<T>(string section, Func<Task<T>> load) where T : class
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var result = await load();
                anySuccess = true;
                return result;
            }
            catch (Exception error) when (allowPartial && !ct.IsCancellationRequested &&
                error is TimeoutException or System.Data.Common.DbException { IsTransient: true })
            {
                unavailable.Add(section);
                return null;
            }
        }

        var capacity = await Read("boxes", async () =>
            (await Boxes().GroupBy(_ => 1).Select(g => new
            {
                Total = g.Count(), Active = g.Count(b => b.Active),
                Occupied = g.Count(b => b.Occupied), Available = g.Count(b => b.Available)
            }).ReadListAsync(ct)).SingleOrDefault() ?? new { Total = 0, Active = 0, Occupied = 0, Available = 0 });
        var crabs = await Read("crabs", async () =>
        {
            var total = (await (from crab in uow.Crabs.Query()
                               join box in Boxes() on crab.BoxId equals box.Id
                               select crab.Id).GroupBy(_ => 1).Select(g => g.Count()).ReadListAsync(ct)).SingleOrDefault();
            var living = await Living().GroupBy(c => c.State)
                .Select(g => new { State = g.Key, Count = g.Count() }).ReadListAsync(ct);
            return new { Total = total, Living = living.Sum(c => c.Count),
                Molted = living.Where(c => c.State == "molted").Sum(c => c.Count) };
        });
        var equipment = await Read("devices", async () => FarmDeviceInventory.Counts(await _inventory.ReadAsync(ct)));
        var incidents = await Read("alerts", async () =>
        {
            var alerts = await OpenAlerts(role).ReadListAsync(ct);
            var sources = await AlertSource.ResolveAsync(uow, alerts, ct, now);
            return new { Alerts = alerts, Sources = sources };
        });
        var admin = role == UserRole.FarmAdministrator && areas != null;
        var reviews = admin ? await Read("moltingReview", () =>
            new DashboardMoltingReviews(uow, areas!, now).ReadAsync(1, 5, ct, incidents?.Alerts)) : null;
        var stocked = await Read("stocking", () => DailySummaryAsync("stocking", ct));
        var molted = await Read("molting", () => DailySummaryAsync("molting", ct));
        var dead = await Read("mortality", () => DailySummaryAsync("mortality", ct));
        var harvest = await Read("harvest", () => DailySummaryAsync("harvest", ct));
        ct.ThrowIfCancellationRequested();
        if (!anySuccess) throw new TimeoutException("Dashboard unavailable.");
        return new DashboardOverviewDto(capacity?.Total, crabs?.Total, capacity?.Active,
            incidents?.Alerts.Count, equipment?.IotOnlinePercentage, now, summary)
        {
            UnavailableSections = unavailable, MissingWeightCount = harvest?.MissingWeightCount,
            LivingCrabs = crabs?.Living, MoltedCrabs = crabs?.Molted,
            OccupiedBoxes = capacity?.Occupied, AvailableBoxes = capacity?.Available,
            CriticalAlerts = incidents?.Alerts.Count(a => a.Severity == AlertSeverity.Critical),
            NewAlerts = incidents?.Alerts.Count(a => a.Status == AlertStatus.Active),
            OperationalOpenAlerts = incidents?.Alerts.Count(a => a.IncidentType != "crab_molting"),
            OperationalCriticalAlerts = incidents?.Alerts.Count(a =>
                a.IncidentType != "crab_molting" && a.Severity == AlertSeverity.Critical),
            AcknowledgedAlerts = incidents?.Alerts.Count(a => a.Status == AlertStatus.Acknowledged && a.IncidentType != "crab_molting"),
            InProgressAlerts = incidents?.Alerts.Count(a => a.Status == AlertStatus.InProgress && a.IncidentType != "crab_molting"),
            UnverifiedSourceAlerts = incidents?.Alerts.Count(a => incidents.Sources[a.Id].NeedsVerification),
            AcknowledgeableAlerts = incidents?.Alerts.Count(a => incidents.Sources[a.Id].CanAcknowledge(a, role)),
            MoltingReview = reviews,
            AlertGroups = incidents == null ? [] : GroupAlerts(admin
                ? incidents.Alerts.Where(a => a.IncidentType != "crab_molting") : incidents.Alerts, incidents.Sources, role),
            TotalDevices = equipment?.TotalDevices, OnlineDevices = equipment?.OnlineDevices,
            OfflineDevices = equipment?.OfflineDevices, MaintenanceDevices = equipment?.MaintenanceDevices,
            ErrorDevices = equipment?.ErrorDevices, StockedToday = stocked?.TotalCrabs, StockedLotsToday = stocked?.LotCount,
            StockedBoxesToday = stocked?.BoxCount, MoltedToday = molted?.TotalCrabs,
            MoltedAtHarvestToday = molted?.HarvestObservationCount, MoltsToReviewToday = molted?.PendingReconciliationCount,
            HarvestedToday = harvest?.TotalCrabs, HarvestVouchersToday = harvest?.VoucherCount,
            HarvestWeightTodayKg = harvest?.TotalWeightKg, DeathsToday = dead?.TotalCrabs,
            UnknownCauseDeathsToday = dead?.UnknownCauseCount
        };
    }

    private static DashboardAlertGroupDto[] GroupAlerts(IEnumerable<Alert> alerts,
        IReadOnlyDictionary<Guid, AlertSource> sources, UserRole? role)
    {
        // Counts cover every open incident, independent of the bounded dashboard preview.
        return alerts.GroupBy(a => (sources[a.Id].AreaId, sources[a.Id].Kind))
            .OrderByDescending(g => g.Max(a => a.Severity))
            .ThenBy(g => g.Key.Kind switch { "kiosk" => 0, "waterbench" => 1, "verify" => 3, _ => 2 })
            .ThenByDescending(g => g.Max(a => a.LastOccurredAt ?? a.CreatedAt))
            .ThenBy(g => g.Key.AreaId).ThenBy(g => g.Key.Kind, StringComparer.Ordinal)
            .Take(3).Select(g =>
            {
                var items = g.OrderByDescending(a => sources[a.Id].CanAcknowledge(a, role))
                    .ThenByDescending(a => a.Severity).ThenByDescending(a => sources[a.Id].StationLinked)
                    .ThenBy(a => sources[a.Id].Board).ThenByDescending(a => a.CreatedAt)
                    .ThenBy(a => a.Id).Take(10).Select(a =>
                    {
                        var source = sources[a.Id];
                        return new DashboardAlertItemDto(a.Id, a.IncidentType, a.Status.ToString(),
                            a.Severity.ToString(), source.Label, source.LastSeenAt, a.CreatedAt,
                            a.LastOccurredAt ?? a.CreatedAt, Math.Max(1, a.OccurrenceCount),
                            source.CanAcknowledge(a, role))
                        {
                            FarmingAreaId = source.AreaId, Source = source.Describe(a, role),
                            AcknowledgedAt = a.AcknowledgedAt, ProcessingStartedAt = a.ProcessingStartedAt
                        };
                    }).ToArray();
                int Boards(string type) => g.Where(a => sources[a.Id].Board == type)
                    .Select(a => Guid.Parse(a.SourceId!)).Distinct().Count();
                return new DashboardAlertGroupDto(g.Key.AreaId, g.Key.Kind, g.Max(a => a.Severity).ToString(),
                    g.Count(), Boards("Master"), Boards("Slave"), items)
                {
                    AcknowledgedCount = g.Count(a => a.Status == AlertStatus.Acknowledged),
                    InProgressCount = g.Count(a => a.Status == AlertStatus.InProgress),
                    AcknowledgeableCount = g.Count(a => sources[a.Id].CanAcknowledge(a, role)),
                    UpstreamOfflineCount = g.Count(a => sources[a.Id].Reason == "upstream_kiosk_offline")
                };
            }).ToArray();
    }
}

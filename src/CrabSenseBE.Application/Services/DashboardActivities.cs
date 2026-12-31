using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Services;

internal sealed partial class DashboardActivities(IUnitOfWork uow, HashSet<Guid> allowed, DateTime now)
{
    private static readonly string[] Categories = ["stocking", "care", "molting", "mortality", "harvest", "devices"];

    // Keep full database precision. Category breaks ties even if two sources share an ID.
    private sealed record Cursor(DateTime At, string Category, Guid Id)
    {
        public static Cursor? Parse(string? value, string filter)
        {
            if (value is null) return null;
            if (value.Length > 80 || value.Split('.') is not [var time, var kind, var key]
                || !long.TryParse(time, out var ticks) || ticks <= 0 || ticks > DateTime.MaxValue.Ticks
                || !Categories.Contains(kind) || (filter != "all" && filter != kind)
                || !Guid.TryParseExact(key, "N", out var id))
                throw AppException.BadRequest("Mốc phân trang không hợp lệ.");
            return new(new DateTime(ticks, DateTimeKind.Utc), kind, id);
        }
    }

    public Task<DashboardActivityPageDto> ReadAsync(Guid? areaId, string category, int limit,
        string? cursor, CancellationToken ct, string range = "all", string? search = null)
        => QueryAsync(areaId, category, limit, cursor, range, search, null, ct);

    private async Task<DashboardActivityPageDto> QueryAsync(Guid? areaId, string category, int limit,
        string? cursor, string range, string? search, Guid? eventId, CancellationToken ct)
    {
        search = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (search?.Length > 80 || search?.Any(char.IsControl) == true)
            throw AppException.BadRequest("Từ khóa tìm kiếm không hợp lệ.");
        var term = search?.ToLowerInvariant();
        // Inclusive Vietnam calendar days, with a single UTC upper bound for every source.
        var today = now.AddHours(7).Date.AddHours(-7);
        DateTime? from = range switch
        {
            "all" => null, "today" => today, "7d" => today.AddDays(-6), "30d" => today.AddDays(-29),
            _ => throw AppException.BadRequest("Khoảng thời gian không hợp lệ.")
        };
        if (areaId.HasValue && !allowed.Contains(areaId.Value)) throw AppException.Forbidden();
        if (category != "all" && !Categories.Contains(category) || limit is < 1 or > 50)
            throw AppException.BadRequest("Nhóm hoạt động hoặc số dòng không hợp lệ.");
        var after = Cursor.Parse(cursor, category);
        HashSet<Guid> scope = areaId is Guid id ? [id] : allowed;
        var areaIds = scope.ToArray();
        var cards = new DashboardCards(uow, scope, now);
        var includeBoxes = category is "care" or "all";
        var locations = cards.Boxes();
        var layout = await uow.FarmingAreas.Query().Where(a => areaIds.Contains(a.Id))
            .Select(a => new
            {
                a.Id, a.Code,
                Boxes = locations.Where(b => includeBoxes && b.AreaId == a.Id)
                    .Select(b => new CareBox(b.Id, b.AreaId, b.Code, b.RowCode)).ToList()
            }).ReadListAsync(ct);
        var areas = layout.ToDictionary(a => a.Id, a => a.Code);
        if (areas.Count == 0) return new(areaId, category, [], null) { AsOfUtc = now, Range = range, Search = search };

        var items = new List<DashboardActivityDto>();
        IQueryable<Event>? production = null;
        foreach (var kind in Categories.Where(k => category == "all" || k == category))
        {
            var order = string.CompareOrdinal(kind, after?.Category);
            if (kind == "care")
            {
                var boxes = layout.SelectMany(a => a.Boxes).ToDictionary(b => b.Id);
                items.AddRange(await CareAsync(cards, areas, boxes, after, order, limit + 1, from, term, eventId, ct));
                continue;
            }

            var query = Events(kind, cards, areaIds);
            if (eventId.HasValue) query = query.Where(e => e.Id == eventId.Value);
            if (from.HasValue) query = query.Where(e => e.At >= from.Value);
            if (term != null) query = Search(query, kind, term, cards);
            if (after != null)
                query = query.Where(e => e.At < after.At || e.At == after.At &&
                    (order > 0 || order == 0 && e.Id.CompareTo(after.Id) < 0));
            // Keep each source's keyset and limit before merging like-shaped projections.
            var top = query.OrderByDescending(e => e.At).ThenByDescending(e => e.Id).Take(limit + 1);
            if (kind is "stocking" or "molting" or "mortality")
                production = production == null ? top : production.Concat(top);
            else
                Append(await top.ReadListAsync(ct));
        }
        if (production != null) Append(await production.ReadListAsync(ct));

        void Append(IEnumerable<Event> rows)
        {
            foreach (var row in rows)
                items.Add(new(row.Id, row.Kind, row.At, [areas[row.AreaId]], row.Box == null ? [] : [row.Box],
                    row.Crab, row.Lot, row.Voucher, row.Count, row.Weight, DeviceCode: row.Device,
                    ConnectionStatus: row.Status)
                {
                    AreaId = row.AreaId, BoxId = row.BoxId, RowCode = row.RowCode, CrabId = row.CrabId,
                    LotId = row.LotId, DeviceId = row.DeviceId, DeviceName = row.DeviceName,
                    DeviceKind = row.DeviceKind, PreviousStatus = row.PreviousStatus, ReasonCode = row.ReasonCode
                });
        }

        var page = items.OrderByDescending(x => x.OccurredAt).ThenBy(x => x.Category, StringComparer.Ordinal)
            .ThenByDescending(x => x.Id).Take(limit).ToList();
        var next = items.Count > limit
            ? $"{page[^1].OccurredAt.Ticks}.{page[^1].Category}.{page[^1].Id:N}" : null;
        return new(areaId, category, page, next) { AsOfUtc = now, Range = range, Search = search };
    }

    private IQueryable<Event> Search(IQueryable<Event> query, string kind, string term, DashboardCards cards)
    {
        if (kind == "devices")
        {
            var code = term.Replace(" ", "-");
            return query.Where(e => e.Device!.ToLower().Contains(code) ||
                (e.DeviceName != null && e.DeviceName.ToLower().Contains(term)));
        }
        if (kind == "harvest")
        {
            var lines = HarvestItems(cards);
            return query.Where(e => e.Voucher!.ToLower().Contains(term) ||
                lines.Any(l => l.VoucherId == e.Id && l.AreaId == e.AreaId &&
                    (l.BoxCode.ToLower().Contains(term) || l.CrabCode != null && l.CrabCode.ToLower().Contains(term) ||
                     l.LotCode != null && l.LotCode.ToLower().Contains(term))));
        }
        return query.Where(e => e.Crab!.ToLower().Contains(term) || e.Box!.ToLower().Contains(term)
            || e.Lot != null && e.Lot.ToLower().Contains(term));
    }

    private sealed class Event
    {
        public required string Kind { get; init; }
        public Guid Id { get; init; }
        public Guid AreaId { get; init; }
        public DateTime At { get; init; }
        public string? Crab { get; init; }
        public string? Box { get; init; }
        public string? Lot { get; init; }
        public string? Voucher { get; init; }
        public int? Count { get; init; }
        public decimal? Weight { get; init; }
        public string? Device { get; init; }
        public string? Status { get; init; }
        public Guid? BoxId { get; init; }
        public string? RowCode { get; init; }
        public Guid? CrabId { get; init; }
        public Guid? LotId { get; init; }
        public Guid? DeviceId { get; init; }
        public string? DeviceName { get; init; }
        public string? DeviceKind { get; init; }
        public string? ReasonCode { get; init; }
        public string? PreviousStatus { get; init; }
    }

    private IQueryable<Event> Events(string kind, DashboardCards cards, Guid[] areaIds)
    {
        // One completed voucher, not one row per crab or a pending approval.
        if (kind == "harvest")
            return from v in uow.HarvestVouchers.Query()
                   where v.Status == HarvestStatus.Completed && v.FarmingAreaId.HasValue
                         && areaIds.Contains(v.FarmingAreaId.Value)
                   let at = v.ExecutionCompletedAt ?? v.ConfirmedAt ?? v.HarvestDate
                   where at <= now
                   select new Event { Kind = kind, Id = v.Id, AreaId = v.FarmingAreaId!.Value, At = at,
                       Voucher = v.VoucherCode, Count = v.TotalQuantity, Weight = v.TotalWeightKg };

        // Limit to real connection transitions of devices in the same dashboard scope.
        if (kind == "devices")
            return from e in uow.DeviceConnectionEvents.Query()
                   join d in cards.DeviceIdentities() on e.SourceId equals d.Id
                   where (e.SourceType == "controller" || e.SourceType == "camera")
                         && e.FarmingAreaId == d.AreaId && e.OccurredAt <= now
                         && (e.PreviousStatus == "Online" && e.NewStatus == "Offline"
                             || e.PreviousStatus == "Offline" && e.NewStatus == "Online")
                   select new Event { Kind = kind, Id = e.Id, AreaId = d.AreaId, At = e.OccurredAt,
                       Device = d.Code, DeviceId = d.Id, DeviceName = d.DeviceName, DeviceKind = e.SourceType,
                       ReasonCode = e.ReasonCode, PreviousStatus = e.PreviousStatus, Status = e.NewStatus };

        // Reuse the card's historical box and eligibility. Death confirmation can occur later.
        var records = cards.ProductionRows(kind, DateTime.MinValue);
        var deaths = uow.CrabMortalityRecords.Query();
        var lots = uow.CrabLots.Query();
        return from r in records
               let confirmed = kind == "mortality"
                   ? deaths.Where(m => m.Id == r.EventId).Select(m => m.ConfirmedAt).FirstOrDefault() : null
               let at = confirmed ?? r.OccurredAt!.Value
               where at <= now
               select new Event { Kind = kind, Id = r.EventId, At = at, AreaId = r.AreaId, Crab = r.Code, Box = r.BoxCode,
                   BoxId = r.EventBoxId, RowCode = r.RowCode, CrabId = r.Id, LotId = r.LotId,
                   Lot = lots.Where(l => l.Id == r.LotId).Select(l => l.LotCode).FirstOrDefault() };
    }

    private sealed record CareBox(Guid Id, Guid AreaId, string Code, string RowCode);

    private async Task<List<DashboardActivityDto>> CareAsync(DashboardCards cards, Dictionary<Guid, string> areas,
        Dictionary<Guid, CareBox> boxes,
        Cursor? after, int order, int take, DateTime? from, string? term, Guid? eventId, CancellationToken ct)
    {
        if (boxes.Count == 0) return [];
        // Every reference has to belong to this scope, so the first canonical UUID
        // is a cheap necessary condition. Preserve the legacy filter for other encodings.
        var keys = boxes.Keys.Select(id => id.ToString("N")).ToArray();
        var scopedBoxes = cards.Boxes().Select(b => b.Id);
        var operations = uow.FarmOperations.Filter(startDate: from, endDate: now);
        var query = from o in operations
                    let json = o.BoxIdsJson.Trim().ToLower().Replace("-", "")
                    where json == "[]" ? o.BoxIdsJson.Trim() == "[]" && o.CrabIdsJson != "[]"
                        : json.Length >= 35 && json.StartsWith("[\"") && json.Substring(34, 1) == "\""
                            ? keys.Contains(json.Substring(2, 32))
                            : scopedBoxes.Any(id => json.Contains(id.ToString().Replace("-", "")))
                    select o;
        if (eventId.HasValue) query = query.Where(o => o.Id == eventId.Value);
        if (after != null)
            query = query.Where(o => o.Timestamp < after.At || o.Timestamp == after.At &&
                (order > 0 || order == 0 && o.Id.CompareTo(after.Id) < 0));

        // Text matching only narrows SQL candidates. Reject the entire operation if any
        // reference is malformed, outside scope or cannot be placed at the event time.
        var result = new List<DashboardActivityDto>();
        await query.Select(o => new FarmOperation { Id = o.Id, Timestamp = o.Timestamp, Type = o.Type,
                BoxIdsJson = o.BoxIdsJson, CrabIdsJson = o.CrabIdsJson })
            .ReadPageAsync(1, take, ct, async batch =>
            {
                var candidates = batch.Select(o => (Op: o, Boxes: Ids(o.BoxIdsJson), Crabs: Ids(o.CrabIdsJson)))
                    .Where(x => x.Boxes != null && x.Crabs != null && x.Boxes.All(boxes.ContainsKey)).ToList();
                var ids = candidates.SelectMany(x => x.Crabs!).Distinct().ToArray();
                var first = batch[^1].Timestamp;
                var last = batch[0].Timestamp;
                // Keep missing and out-of-area allocations in the validation set. Joining
                // optional crab metadata must never turn a partial match into an authorized one.
                var lots = uow.CrabLots.Query();
                var allocations = ids.Length == 0 ? [] : await (
                    from a in uow.CrabBoxAllocations.Query()
                    where ids.Contains(a.CrabId) && a.StartTime <= last && (a.EndTime == null || a.EndTime > first)
                    join crab in uow.Crabs.Query() on a.CrabId equals crab.Id into matched
                    from c in matched.DefaultIfEmpty()
                    select new
                    {
                        a.CrabId, a.BoxId, a.StartTime, a.EndTime,
                        Code = c == null ? null : c.Code, LotId = c == null ? (Guid?)null : c.CrabLotId,
                        Lot = c == null ? null : lots.Where(l => l.Id == c.CrabLotId)
                            .Select(l => l.LotCode).FirstOrDefault()
                    }).ReadListAsync(ct);
                var crabInfo = allocations.Where(a => a.Code != null).DistinctBy(a => a.CrabId)
                    .Select(a => new { Id = a.CrabId, Code = a.Code!, CrabLotId = a.LotId, a.Lot }).ToArray();
                var accepted = new List<FarmOperation>();
                foreach (var (op, locations, crabs) in candidates)
                {
                    var at = op.Timestamp;
                    var history = allocations.Where(a => crabs!.Contains(a.CrabId) && a.StartTime <= at
                        && (a.EndTime == null || a.EndTime > at)).ToList();
                    if (history.Select(a => a.CrabId).Distinct().Count() != crabs!.Count
                        || history.Any(a => !boxes.ContainsKey(a.BoxId))) continue;
                    var targets = locations!.Union(history.Select(a => a.BoxId)).Select(id => boxes[id]).ToList();
                    if (targets.Count == 0) continue;
                    var occupants = crabInfo.Where(c => crabs.Contains(c.Id)).ToList();
                    if (term != null && !targets.Any(b => b.Code.Contains(term, StringComparison.OrdinalIgnoreCase))
                        && !occupants.Any(c => c.Code.Contains(term, StringComparison.OrdinalIgnoreCase)
                            || c.Lot?.Contains(term, StringComparison.OrdinalIgnoreCase) == true)) continue;
                    var single = targets.Count == 1 ? targets[0] : null;
                    var singleCrab = occupants.Count == 1 ? occupants[0] : null;
                    var areaIds = targets.Select(b => b.AreaId).Distinct().ToArray();
                    result.Add(new(op.Id, "care", at,
                        targets.Select(b => areas[b.AreaId]).Distinct().Order().ToArray(),
                        targets.Select(b => b.Code).Order().ToArray(), singleCrab?.Code, singleCrab?.Lot, CareType: op.Type)
                    {
                        AreaId = areaIds.Length == 1 ? areaIds[0] : null, BoxId = single?.Id, RowCode = single?.RowCode,
                        CrabId = singleCrab?.Id, LotId = singleCrab?.CrabLotId,
                        CrabCodes = occupants.Select(c => c.Code).Order().ToArray()
                    });
                    accepted.Add(op);
                    if (result.Count == take) break;
                }
                return accepted;
            });
        return result;
    }

    private static HashSet<Guid>? Ids(string json)
    {
        try
        {
            var values = JsonSerializer.Deserialize<string[]>(json);
            if (values == null) return null;
            var ids = new HashSet<Guid>();
            foreach (var value in values)
            {
                if (!Guid.TryParse(value, out var id) || id == Guid.Empty) return null;
                ids.Add(id);
            }
            return ids;
        }
        catch (JsonException) { return null; }
    }
}

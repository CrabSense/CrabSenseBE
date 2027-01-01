using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace CrabSenseBE.Api.Services;

internal sealed class DashboardWaterQuality(AppDbContext db, IMemoryCache cache)
{
    private static readonly string[] Kinds = ["temperature", "ph", "tds"];
    private static string Unit(string kind) => kind switch { "temperature" => "°C", "ph" => "pH", _ => "ppm" };

    internal async Task<DashboardWaterDto> ReadAsync(Guid area, string range, CancellationToken ct, bool liveOnly = false)
    {
        var hours = range switch
        {
            "1h" => 1, "6h" => 6, "24h" => 24, "7d" => 168,
            _ => throw AppException.BadRequest("Khoảng thời gian hợp lệ là 1h, 6h, 24h hoặc 7d.")
        };
        var stations = await (from s in db.WaterBenchStations.AsNoTracking()
            join k in db.FarmKiosks on s.KioskId equals k.Id
            where k.FarmingAreaId == area && k.Status != "Revoked" && s.RevokedAt == null
            select s).Take(2).ToListAsync(ct);
        var station = stations.Count == 1 ? stations[0] : null;
        var snapshot = station == null ? null : await db.WaterBenchControlSnapshots.AsNoTracking()
            .SingleOrDefaultAsync(s => s.StationId == station.Id, ct);
        var field = station == null ? null : await db.Set<WaterBenchFieldReading>().AsNoTracking()
            .Where(p => p.StationId == station.Id && p.AreaId == area && p.Peer == station.SlaveHardwareId)
            .OrderByDescending(p => p.MinuteUtc).FirstOrDefaultAsync(ct);
        var now = DateTime.UtcNow;
        var from = now.AddHours(-hours);
        var state = station == null ? new BenchState(stations.Count == 0 ? "not_configured" : "ambiguous")
            : WaterBenchTelemetry.Read(station, snapshot, now);
        // Prefer valid production telemetry. Never blend instruments, use the same source for all three charts.
        var useField = field != null && state.Reading?.HasValue != true &&
            (snapshot == null || field.ReceivedAt > snapshot.ReceivedAt);
        if (useField) state = FieldState(field!, now);
        var receivedAt = useField ? field!.ReceivedAt : snapshot?.ReceivedAt;
        var thresholds = await db.AlertThresholds.AsNoTracking()
            .Where(t => t.FarmingAreaId == area && t.IsActive && t.WaterSystemId == null)
            .ToListAsync(ct);
        var history = station == null || liveOnly ? [] : useField
            ? await FieldHistoryAsync(field!, from, hours, ct)
            : await HistoryAsync(area, station.Id, from, now, hours, ct);
        var metrics = new List<DashboardWaterMetric>();
        // Keep an area's existing RAS source when no WaterBench is configured. Never splice
        // readings from different instruments into one line or mix areas/rows.
        var sensors = stations.Count == 0 ? await AreaSensorsAsync(area, ct) : [];
        var rasIds = sensors.Where(s => AreaWaterPolicy.Matches(s.SensorType.Trim().ToLowerInvariant(), s.Unit))
            .Select(s => s.Id).ToArray();
        var latest = rasIds.Length == 0 ? [] : await db.WaterMeasurements.AsNoTracking()
            .Where(m => rasIds.Contains(m.SensorId)).GroupBy(m => m.SensorId)
            .Select(g => g.OrderByDescending(m => m.MeasuredAt).ThenByDescending(m => m.Id).First()).ToListAsync(ct);
        var errors = rasIds.Length == 0 ? [] : await db.Alerts.AsNoTracking()
            .Where(a => a.FarmingAreaId == area && a.SensorId.HasValue && rasIds.Contains(a.SensorId.Value) &&
                a.IncidentType == "sensor_read_error" && (a.Status == AlertStatus.Active ||
                a.Status == AlertStatus.Acknowledged || a.Status == AlertStatus.InProgress))
            .Select(a => a.SensorId).ToListAsync(ct);
        var ports = sensors.Select(s => s.ControllerPortId ?? s.BusPortId).OfType<Guid>().ToArray();
        var portMap = ports.Length == 0 ? [] : await db.ControllerPorts.AsNoTracking()
            .Where(p => ports.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        foreach (var kind in Kinds)
        {
            var points = new List<Reading>();
            var unit = Unit(kind);
            var status = state.Status;
            var connection = state.Status == "stale" ? "unverified" : state.Status;
            var until = state.FreshUntil;
            var received = receivedAt;
            string? reason = null;
            DateTime? currentAt = null, lastValid = null;
            Sensor? sensor = null;
            if (station != null)
            {
                foreach (var item in history)
                    if (item.Value(kind) is decimal value) points.Add(new(item.At, value, value, value));
                if (state.Reading?.Value(kind) is decimal current)
                {
                    currentAt = state.Reading.At;
                    if (liveOnly || !useField) points.Add(new(currentAt.Value, current, current, current));
                    status = "live";
                }
                else if (status == "connected")
                {
                    status = "invalid";
                    reason = state.Error(kind);
                }
                lastValid = points.Max(p => (DateTime?)p.At);
                if (!liveOnly && !lastValid.HasValue && !useField)
                    lastValid = await LastBenchReadingAsync(area, station.Id, kind, from, ct);
            }
            else if (stations.Count == 0)
            {
                var matches = sensors.Where(s => s.SensorType.Trim().ToLowerInvariant() == kind &&
                    AreaWaterPolicy.Matches(kind, s.Unit)).ToArray();
                status = matches.Length > 1 ? "ambiguous" : "missing";
                connection = matches.Length > 1 ? "ambiguous" : "not_configured";
                if (matches.Length == 1)
                {
                    sensor = matches[0];
                    unit = sensor.Unit == "C" ? "°C" : sensor.Unit!;
                    var row = latest.SingleOrDefault(r => r.SensorId == sensor.Id);
                    var port = portMap.GetValueOrDefault(sensor.ControllerPortId ?? sensor.BusPortId ?? Guid.Empty);
                    var health = SensorStatusPolicy.Status(sensor, sensor.Device, port, errors.Contains(sensor.Id), now);
                    connection = health switch { "Online" => "connected", "Offline" => "disconnected",
                        "Error" => "error", _ => "unverified" };
                    if (!liveOnly) points = await RasHistoryAsync(area, sensor, from, now, hours, ct);
                    var valid = row != null && AreaWaterPolicy.Qualified(row, sensor, new(area, null), now);
                    // An unqualified latest row must not expose another area's timestamps.
                    received = valid ? row!.ReceivedAt : null;
                    lastValid = valid ? row!.MeasuredAt : liveOnly ? null : points.Max(p => (DateTime?)p.At) ??
                        await RasReadings(area, sensor, now).MaxAsync(m => (DateTime?)m.MeasuredAt, ct);
                    if (valid)
                    {
                        until = row!.MeasuredAt.AddMinutes(5);
                        var disconnectAt = sensor.LastSeenAt?.AddSeconds(sensor.DisconnectTimeoutSeconds ?? 900);
                        if (disconnectAt < until) until = disconnectAt;
                    }
                    status = connection != "connected" ? connection : row == null ? "missing" :
                        !valid ? "unverified" : until <= now ? "stale" : "live";
                    if (status == "live")
                    {
                        if (liveOnly) points.Add(new(row!.MeasuredAt, row.Value, row.Value, row.Value));
                        if (points.Max(p => (DateTime?)p.At) == row!.MeasuredAt) currentAt = row.MeasuredAt;
                        else status = "unverified";
                    }
                }
                else reason = matches.Length == 0 ? "no_sensor" : "ambiguous";
            }
            var limits = useField ? new WaterLimits(null, null, "reference_only", null)
                : station == null && sensor == null ? new WaterLimits(null, null, "missing", null)
                : AreaWaterPolicy.Limits(kind, thresholds, sensor);
            metrics.Add(Summarize(kind, unit, stations.Count == 0 ? "ras" : "waterbench",
                status, currentAt, limits.Lower, limits.Upper, from, now, points) with
            {
                IsFieldEstimate = useField, ReferenceAtUtc = useField ? field!.ReferenceAt : null,
                SourceId = station?.Id ?? sensor?.Id, SensorCode = sensor?.SensorCode,
                ConnectionStatus = connection, ReasonCode = status == "live" ? null : reason ?? status,
                FreshUntilUtc = until, LastValidMeasuredAt = lastValid, LastReceivedAt = received,
                ThresholdStatus = limits.Status, ThresholdSource = limits.Source
            });
        }
        var samples = liveOnly ? [] : await DashboardWaterSamples.LatestAsync(db, station?.Id, now, ct);
        return new(area, range, from, now, state.Status, receivedAt, state.FreshUntil, metrics, samples);
    }

    internal static BenchState FieldState(WaterBenchFieldReading field, DateTime now)
    {
        var until = field.MeasuredAt.AddSeconds(15);
        if (field.MeasuredAt > now || field.ReceivedAt > now || until <= now)
            return new("stale");
        return new("connected", new(field.MeasuredAt, field.TemperatureC, field.Ph, field.TdsPpm), until,
            field.TemperatureStatus, field.PhStatus, field.TdsStatus);
    }

    private async Task<BenchReading[]> FieldHistoryAsync(WaterBenchFieldReading latest, DateTime from,
        int hours, CancellationToken ct)
    {
        // Only completed minutes are stable. Exclude earlier calibrations and other Slaves.
        var key = ("bench-field", latest.AreaId, latest.StationId, latest.Peer, latest.ReferenceAt, latest.MinuteUtc, hours);
        if (!cache.TryGetValue(key, out BenchReading[]? rows) || rows == null)
        {
            rows = await db.Set<WaterBenchFieldReading>().AsNoTracking().Where(p =>
                p.StationId == latest.StationId && p.AreaId == latest.AreaId && p.Peer == latest.Peer &&
                p.ReferenceAt == latest.ReferenceAt && p.MinuteUtc < latest.MinuteUtc && p.MeasuredAt >= from)
                .Select(p => new BenchReading(p.MeasuredAt, p.TemperatureC, p.Ph, p.TdsPpm)).ToArrayAsync(ct);
            cache.Set(key, rows, TimeSpan.FromMinutes(1));
        }
        // The latest point also remains in history when it ceases to be live.
        return rows.Append(new BenchReading(latest.MeasuredAt, latest.TemperatureC, latest.Ph, latest.TdsPpm))
            .Where(p => p.At >= from).ToArray();
    }

    private async Task<BenchReading[]> HistoryAsync(Guid area, Guid station, DateTime from,
        DateTime now, int hours, CancellationToken ct)
    {
        // Authorization and live status are checked on every request. Only cache the immutable minute samples.
        var key = ("ras-history", area, station, hours);
        if (!cache.TryGetValue(key, out BenchReading[]? history) || history == null)
        {
            var rows = await db.WaterBenchEvidence.AsNoTracking().Where(e => e.StationId == station &&
                e.Kind == WaterBenchTelemetry.Observation && e.CreatedAt >= from && e.KioskReceivedAt >= from &&
                e.KioskReceivedAt <= now && e.CreatedAt <= now)
                .Select(e => new { e.KioskReceivedAt, e.PayloadJson, e.PayloadSha256 }).ToListAsync(ct);
            history = rows.Select(e => WaterBenchTelemetry.Restore(area, station, e.KioskReceivedAt,
                e.PayloadJson, e.PayloadSha256)).OfType<BenchReading>().ToArray();
            cache.Set(key, history, TimeSpan.FromSeconds(55));
        }
        return history.Where(p => p.At >= from && p.At <= now).ToArray();
    }

    // Check older immutable observations independently of the selected chart range.
    private async Task<DateTime?> LastBenchReadingAsync(Guid area, Guid station, string kind, DateTime before,
        CancellationToken ct)
    {
        var key = ("water-last", area, station, kind, before.Ticks / TimeSpan.TicksPerMinute);
        if (cache.TryGetValue(key, out DateTime? saved)) return saved;
        var absent = kind switch { "temperature" => "\"Temperature\":null", "ph" => "\"Ph\":null", _ => "\"Tds\":null" };
        var query = db.WaterBenchEvidence.AsNoTracking().Where(e => e.StationId == station &&
            e.Kind == WaterBenchTelemetry.Observation && e.KioskReceivedAt < before && !e.PayloadJson.Contains(absent))
            .OrderByDescending(e => e.KioskReceivedAt).ThenByDescending(e => e.Id)
            .Select(e => new { e.KioskReceivedAt, e.PayloadJson, e.PayloadSha256 });
        DateTime? at = null;
        await foreach (var e in query.AsAsyncEnumerable().WithCancellation(ct))
        {
            var reading = WaterBenchTelemetry.Restore(area, station, e.KioskReceivedAt, e.PayloadJson, e.PayloadSha256);
            if (reading?.Value(kind) == null) continue;
            at = reading.At;
            break;
        }
        return cache.Set(key, at, TimeSpan.FromSeconds(55));
    }

    private Task<List<Sensor>> AreaSensorsAsync(Guid area, CancellationToken ct) =>
        db.Sensors.AsNoTracking().Include(s => s.Device).Where(s => s.IsActive && s.FarmingRowId == null &&
            (s.DeviceId == null || s.Device != null && s.Device.FarmingRowId == null &&
                (s.Device.FarmingAreaId == null || s.Device.FarmingAreaId == area)) &&
            (s.WaterSystemId == null || s.WaterSystem!.FarmingAreaId == area) &&
            (s.RasComponentId == null || s.RasComponent!.WaterSystem!.FarmingAreaId == area &&
                (s.WaterSystemId == null || s.RasComponent.WaterSystemId == s.WaterSystemId)) &&
            (s.FarmingAreaId == area || s.FarmingAreaId == null && (s.WaterSystemId != null ||
                s.RasComponentId != null || s.Device!.FarmingAreaId == area))).ToListAsync(ct);

    internal sealed record Reading(DateTime At, decimal Value, decimal Min, decimal Max);

    private IQueryable<WaterMeasurement> RasReadings(Guid area, Sensor sensor, DateTime now) =>
        db.WaterMeasurements.AsNoTracking().Where(m => m.SensorId == sensor.Id &&
            m.ObservedAreaId == area && m.ObservedRowId == null && m.ObservedSensorType == sensor.SensorType &&
            m.Unit == sensor.Unit && m.DataQuality == "Realtime" &&
            m.ReceivedAt >= m.MeasuredAt && m.ReceivedAt <= now);

    private async Task<List<Reading>> RasHistoryAsync(Guid area, Sensor sensor, DateTime from, DateTime now,
        int hours, CancellationToken ct)
    {
        var minutes = hours switch { 1 => 1, 6 => 3, 24 => 10, _ => 60 };
        var query = RasReadings(area, sensor, now).Where(m => m.MeasuredAt >= from);
        var rows = await query
            .GroupBy(m => new { m.MeasuredAt.Date, m.MeasuredAt.Hour, Slot = m.MeasuredAt.Minute / minutes })
            .Select(g => new Reading(g.Max(m => m.MeasuredAt),
                g.OrderByDescending(m => m.MeasuredAt).ThenByDescending(m => m.Id).First().Value,
                g.Min(m => m.Value), g.Max(m => m.Value))).ToListAsync(ct);
        if (rows.Count > 0)
        {
            var first = await query.OrderBy(m => m.MeasuredAt).ThenByDescending(m => m.Id)
                .Select(m => new Reading(m.MeasuredAt, m.Value, m.Value, m.Value)).FirstOrDefaultAsync(ct);
            if (first != null && first.At < rows.Min(r => r.At)) rows.Add(first);
        }
        return rows;
    }

    // Latest actual reading per bucket. A null separator breaks the curve over missing intervals.
    // Extrema are computed before reduction. Delta is the current reading minus the first of this range.
    internal static DashboardWaterMetric Summarize(string kind, string unit, string source, string status,
        DateTime? currentAt, decimal? lower, decimal? upper, DateTime from, DateTime now, List<Reading> readings)
    {
        var duration = (now - from).Ticks;
        var width = Math.Max(TimeSpan.TicksPerMinute, duration / 120);
        var ordered = readings.Where(p => p.At >= from && p.At <= now).OrderBy(p => p.At).ToList();
        var points = new List<DashboardWaterPoint>();
        var groups = ordered.GroupBy(p => (p.At - from).Ticks / width);
        long? previous = null;
        foreach (var bucket in groups)
        {
            if (previous != null && bucket.Key > previous + 1)
                points.Add(new(from.AddTicks((previous.Value + 1) * width), null));
            var last = bucket.Last();
            if (previous == null && ordered[0].At < last.At)
                points.Add(new(ordered[0].At, ordered[0].Value));
            points.Add(new(last.At, last.Value));
            previous = bucket.Key;
        }
        var live = currentAt != null && ordered.LastOrDefault()?.At == currentAt;
        decimal? current = live ? ordered[^1].Value : null;
        var change = live && ordered[0].At < currentAt ? current - ordered[0].Value : null;
        return new(kind, unit, source, status, current, live ? currentAt : null, change,
            ordered.Min(p => (decimal?)p.Min), ordered.Max(p => (decimal?)p.Max), lower, upper, points);
    }
}

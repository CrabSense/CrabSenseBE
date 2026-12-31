using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

public sealed record WaterLimits(decimal? Lower, decimal? Upper, string Status, string? Source);

// Shared by the area dashboard and the IoT live snapshot. Never reinterpret salinity (ppt) as TDS.
public static class AreaWaterPolicy
{
    public static bool Qualified(WaterMeasurement m, Sensor sensor, SensorHistoryLocation? scope, DateTime now) =>
        scope != null && sensor.IsActive && m.SensorId == sensor.Id && m.ObservedAreaId == scope.AreaId &&
        m.ObservedRowId == scope.RowId && m.ObservedSensorType == sensor.SensorType &&
        !string.IsNullOrWhiteSpace(m.Unit) && m.Unit == sensor.Unit && m.DataQuality == "Realtime" &&
        m.ReceivedAt >= m.MeasuredAt && m.ReceivedAt <= now;

    public static bool Matches(string kind, string? unit) => kind switch
    {
        "temperature" => unit is "°C" or "C",
        "ph" => unit == "pH",
        "tds" => unit is "ppm" or "mg/L",
        _ => false
    };

    public static WaterLimits Limits(string kind, IEnumerable<AlertThreshold> thresholds, Sensor? sensor)
    {
        if (sensor != null && (sensor.MinThreshold.HasValue || sensor.MaxThreshold.HasValue))
            return sensor.MinThreshold >= sensor.MaxThreshold ? new(null, null, "invalid", "sensor")
                : new(sensor.MinThreshold, sensor.MaxThreshold, "configured", "sensor");
        // The area's TDS profile is in ppm, not mg/L.
        if (kind == "tds" && sensor?.Unit == "mg/L") return new(null, null, "missing", null);
        var matching = thresholds.Where(t => t.IsActive && t.WaterSystemId == null &&
            t.SensorType.Trim().Equals(kind, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matching.Count == 0) return new(null, null, "missing", null);
        var warnings = matching.Where(t => t.Severity == AlertSeverity.Warning).ToList();
        var selected = warnings.Count == 1 ? warnings[0] : matching.Count == 1 ? matching[0] : null;
        if (selected == null) return new(null, null, "ambiguous", "area");
        return selected.MinValue >= selected.MaxValue ? new(null, null, "invalid", "area")
            : new(selected.MinValue, selected.MaxValue, "configured", "area");
    }

    // The same incident verifier as the Dashboard alert drawer checks current links and captured area.
    public static async Task<DashboardWaterDto> WithAlertsAsync(IUnitOfWork uow, DashboardWaterDto water, CancellationToken ct)
    {
        if (water.Metrics.Any(m => m.IsFieldEstimate)) return water;
        var ids = water.Metrics.Select(m => m.SourceId).OfType<Guid>().Distinct().ToArray();
        if (ids.Length == 0) return water;
        var bench = water.Metrics[0].Source == "waterbench";
        var incidents = await uow.Alerts.Query().AsNoTracking().Where(a => a.FarmingAreaId == water.FarmingAreaId &&
            (a.Status == AlertStatus.Active || a.Status == AlertStatus.Acknowledged || a.Status == AlertStatus.InProgress) &&
            (bench ? a.IncidentType == "device_disconnect" :
                a.IncidentType == "sensor_disconnect" || a.IncidentType == "sensor_read_error" || a.IncidentType == "threshold_violation"))
            .OrderByDescending(a => a.CreatedAt).ToListAsync(ct);
        if (incidents.Count == 0) return water;
        var sources = await AlertSource.ResolveAsync(uow, incidents, ct, water.AsOfUtc);
        return water with { Metrics = water.Metrics.Select(m => m with
        {
            RelatedAlertIds = incidents.Where(a =>
            {
                var source = sources[a.Id];
                if (source.AreaId != water.FarmingAreaId || source.VerifiedId == null || m.SourceId == null) return false;
                return bench ? source.Kind == "waterbench" && source.StationLinked == true
                    : source.Kind is "sensor" or "threshold" && source.VerifiedId == m.SourceId;
            }).Select(a => a.Id).ToArray()
        }).ToArray() };
    }
}

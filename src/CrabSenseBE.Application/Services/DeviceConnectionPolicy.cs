using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

/// <summary>One UTC evaluation for the farm and technical views. Never authorizes control.</summary>
public sealed class DeviceConnectionPolicy(IEnumerable<DeviceMonitoringPolicy> policies)
{
    public const string WaterBenchCameraCode = "CAM_WATER_BEND";
    public const int CameraProbeTimeout = 180;
    public static bool IsBenchCamera(Device d) =>
        d.DeviceCode == WaterBenchCameraCode && d.DeviceType == "usb-camera";
    public const string PeerLoss = "waterbench_peer_offline";
    private readonly Dictionary<(string, Guid), int> _timeouts = policies
        .Where(p => !p.IsInherited).ToDictionary(p => (p.SourceType, p.SourceId), p => p.TimeoutSeconds);

    public int Timeout(string type, Guid id, int fallback = 900) =>
        _timeouts.TryGetValue((type, id), out var own) ? own :
        _timeouts.GetValueOrDefault((type, Guid.Empty), fallback);

    internal static async Task<DeviceConnectionPolicy> LoadAsync(IUnitOfWork uow, Guid[] ids, CancellationToken ct) =>
        ids.Length == 0 ? new([]) : new(await uow.DeviceMonitoringPolicies.Query().AsNoTracking()
            .Where(p => !p.IsInherited && (p.SourceId == Guid.Empty || ids.Contains(p.SourceId))).ReadListAsync(ct));

    public int DeviceTimeout(Device device, int fallback = 900) =>
        Timeout(CameraConfiguration.IsCamera(device) ? "camera" : "controller", device.Id,
            IsBenchCamera(device) ? CameraProbeTimeout : fallback);

    internal string KioskStatus(FarmKiosk kiosk, DateTime now) =>
        Kiosk(kiosk, now, Timeout("kiosk", kiosk.Id, 120));

    public static string Fresh(DateTime? seen, DateTime now, int seconds) =>
        seen == null || seen > now.AddSeconds(5) ? "Unknown" :
        seen < now.AddSeconds(-seconds) ? "Offline" : "Online";

    public static string Kiosk(FarmKiosk kiosk, DateTime now, int seconds) =>
        kiosk.Status == "Revoked" ? "Disabled" :
        kiosk.Status == "Created" ? "Unknown" : Fresh(kiosk.LastSeenAt, now, seconds);

    public static string Status(Device device, DateTime now, int seconds, DateTime? lastLoss = null)
    {
        if (device.EdgeState is "Rejected" or "Revoked") return "Disabled";
        if (device.Status == DeviceStatus.Maintenance) return "Maintenance";
        if (device.EdgeState is "Unprovisioned" or "Pending") return "Unknown";
        if (IsBenchCamera(device))
        {
            if (device.WaterBenchCameraStationId == null) return "Unknown";
            var check = Fresh(device.CameraProbedAt, now, seconds);
            if (check != "Online") return check;
            // Only a verified image advances both timestamps. A failed probe preserves the last frame.
            if (device.Status == DeviceStatus.Error || device.CameraProbedAt > device.LastSeenAt ||
                device.LastSeenAt == null) return "Error";
            return device.CameraProbedAt == device.LastSeenAt ? "Online" : "Unknown";
        }
        var fresh = Fresh(device.LastSeenAt, now, seconds);
        if (fresh != "Online") return fresh;
        // Only an authenticated negative observation supersedes a valid heartbeat.
        // The disconnect sweep's cached Status can be older than a policy override.
        if (lastLoss >= device.LastSeenAt && lastLoss <= now) return "Offline";
        return device.Status == DeviceStatus.Error ? "Error" : "Online";
    }

    public static string? Reason(string status, string? kioskStatus, Device device, DateTime? loss, DateTime now) =>
        status switch
        {
            "Offline" when kioskStatus == "Offline" => "upstream_kiosk_offline",
            "Offline" when IsBenchCamera(device) => "waterbench_camera_stale",
            "Offline" when loss >= device.LastSeenAt && loss <= now => PeerLoss,
            "Offline" => "heartbeat_timeout",
            "Unknown" when device.EdgeState is "Pending" or "Unprovisioned" => "pending_approval",
            "Unknown" when IsBenchCamera(device) => "waterbench_camera_unverified",
            "Unknown" => "no_verified_heartbeat",
            "Error" when IsBenchCamera(device) => "waterbench_camera_failed",
            "Error" => "device_error",
            _ => null
        };

    public static async Task<Dictionary<Guid, DateTime?>> PeerLossesAsync(
        IQueryable<ControllerEvent> events, IEnumerable<Device> devices, CancellationToken ct)
    {
        var ids = devices.Where(d => d.FirmwareVersion == "waterbench-wifi-onboarding" && d.LastSeenAt.HasValue)
            .Select(d => d.Id).ToArray();
        if (ids.Length == 0) return [];
        var losses = await events.AsNoTracking().Where(e => ids.Contains(e.DeviceId) && e.Kind == PeerLoss)
            .GroupBy(e => e.DeviceId).Select(g => new { Id = g.Key, Last = g.Max(e => (DateTime?)e.CreatedAt) })
            .ReadListAsync(ct);
        return losses.ToDictionary(e => e.Id, e => e.Last);
    }
}

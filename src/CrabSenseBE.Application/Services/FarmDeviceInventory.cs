using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

/// <summary>One controller or camera per device ID. Never inherit a location through probes.</summary>
internal sealed class FarmDeviceInventory(IUnitOfWork uow, HashSet<Guid>? areas, DateTime now)
{
    internal sealed class Located
    {
        public required Device Device { get; init; }
        public Guid AreaId { get; init; }
    }

    public IQueryable<Located> Scope()
    {
        var ids = areas?.ToArray();
        var rows = uow.FarmingRows.Query();
        return from d in uow.Devices.Query().AsNoTracking()
               where d.EdgeState != "Revoked" && d.EdgeState != "Rejected"
               let rowArea = rows.Where(r => r.Id == d.FarmingRowId).Select(r => (Guid?)r.FarmingAreaId).FirstOrDefault()
               let area = d.FarmingAreaId ?? rowArea
               where area.HasValue && (ids == null || ids.Contains(area.Value))
                   && (d.FarmingRowId == null || rowArea == area)
               select new Located { Device = d, AreaId = area.Value };
    }

    public async Task<List<DashboardCardRowDto>> ReadAsync(CancellationToken ct, bool details = false, Guid? deviceId = null)
    {
        var scoped = Scope();
        if (deviceId is Guid id) scoped = scoped.Where(x => x.Device.Id == id);
        var rows = await scoped.Select(x => new
        {
            x.AreaId,
            Camera = CameraConfiguration.IsCamera(x.Device.DeviceType, x.Device.StreamUrl, x.Device.SnapshotUrl),
            Device = new Device
            {
                Id = x.Device.Id, DeviceCode = x.Device.DeviceCode, Name = x.Device.Name,
                FarmingRowId = x.Device.FarmingRowId, KioskId = x.Device.KioskId,
                EdgeState = x.Device.EdgeState, Status = x.Device.Status, LastSeenAt = x.Device.LastSeenAt,
                FirmwareVersion = x.Device.FirmwareVersion, DeviceType = x.Device.DeviceType,
                CameraProbedAt = x.Device.CameraProbedAt, WaterBenchCameraStationId = x.Device.WaterBenchCameraStationId
            }
        }).ReadListAsync(ct);
        if (rows.Count == 0) return [];
        var devices = rows.Select(x => x.Device).ToArray();
        var ids = devices.Select(d => d.Id).ToArray();
        var cameraIds = details ? rows.Where(x => x.Camera).Select(x => x.Device.Id).ToArray() : [];
        Dictionary<Guid, Guid?> agents = cameraIds.Length == 0 ? [] :
            (await uow.CameraRecordingAgents.Query().Where(a => cameraIds.Contains(a.DeviceId))
                .Select(a => new { a.DeviceId, a.KioskId }).ReadListAsync(ct)).ToDictionary(a => a.DeviceId, a => a.KioskId);
        Guid? KioskId(Device d, bool camera) => camera ? agents.GetValueOrDefault(d.Id) : d.KioskId;
        var kioskIds = details ? rows.Select(row => KioskId(row.Device, row.Camera)).OfType<Guid>().Distinct().ToArray() : [];
        var areaIds = rows.Select(x => x.AreaId).Distinct().ToArray();
        Dictionary<Guid, FarmKiosk> kiosks = kioskIds.Length == 0 ? [] :
            (await uow.FarmKiosks.Query().Where(k => kioskIds.Contains(k.Id) && areaIds.Contains(k.FarmingAreaId))
                .Select(k => new FarmKiosk { Id = k.Id, FarmingAreaId = k.FarmingAreaId,
                    Status = k.Status, LastSeenAt = k.LastSeenAt }).ReadListAsync(ct)).ToDictionary(k => k.Id);
        var policy = await DeviceConnectionPolicy.LoadAsync(uow, [.. ids, .. kioskIds], ct);
        var losses = devices.Any(d => d.FirmwareVersion == "waterbench-wifi-onboarding")
            ? await DeviceConnectionPolicy.PeerLossesAsync(uow.ControllerEvents.Query(), devices, ct) : [];
        return rows.Select(row =>
        {
            var d = row.Device;
            var type = row.Camera ? "camera" : "controller";
            var loss = losses.GetValueOrDefault(d.Id);
            var timeout = DeviceConnectionPolicy.IsBenchCamera(d) ? policy.DeviceTimeout(d) : policy.Timeout(type, d.Id);
            var status = DeviceConnectionPolicy.Status(d, now, timeout, loss);
            var kiosk = kiosks.GetValueOrDefault(KioskId(d, row.Camera) ?? Guid.Empty);
            var upstream = kiosk?.FarmingAreaId == row.AreaId
                ? policy.KioskStatus(kiosk, now) : null;
            return new DashboardCardRowDto
            {
                Id = d.Id, AreaId = row.AreaId, RowId = d.FarmingRowId, Code = d.DeviceCode, DeviceName = d.Name,
                DeviceKind = type, State = status.ToLowerInvariant(),
                CameraProbedAt = DeviceConnectionPolicy.IsBenchCamera(d) ? d.CameraProbedAt : null,
                OccurredAt = d.LastSeenAt > now.AddSeconds(5) ? null : d.LastSeenAt,
                ReasonCode = DeviceConnectionPolicy.Reason(status, upstream, d, loss, now)
            };
        }).ToList();
    }

    public static DeviceCountsDto Counts(IEnumerable<DashboardCardRowDto> rows)
    {
        var counts = rows.GroupBy(d => d.State!).ToDictionary(g => g.Key, g => g.Count());
        return new(counts.Values.Sum(), counts.GetValueOrDefault("online"), counts.GetValueOrDefault("offline"),
            counts.GetValueOrDefault("maintenance"), counts.GetValueOrDefault("error"), counts.GetValueOrDefault("unknown"));
    }
}

using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

public sealed record MonitoringOverview(Guid? FarmingAreaId, string ScopeVersion, DateTime AsOfUtc,
    int TotalBoxes, int OccupiedBoxes, int AvailableBoxes, int MaintenanceBoxes, string? MaintenanceCode,
    int OperationalOpenAlerts, int AcknowledgedAlerts, int AcknowledgeableAlerts, int UnverifiedSourceAlerts,
    IReadOnlyList<DashboardAlertGroupDto> AlertGroups, int TotalKiosks, int OnlineKiosks, int OfflineKiosks);

public sealed record MonitoringBoxDetail(Guid? FarmingAreaId, string ScopeVersion, DateTime AsOfUtc,
    DashboardCardRowDto Item, DateTime? LastOperationAt, Guid[] RelatedAlertIds);

public sealed record MonitoringDeviceDetail(Guid? FarmingAreaId, string ScopeVersion, DateTime AsOfUtc,
    DashboardCardRowDto Item, Guid[] RelatedAlertIds);

/// <summary>Read-only farm view. Never infer box incidents from messages or duplicate area sensors per box.</summary>
public sealed class FarmMonitoringService(IUnitOfWork uow, ICurrentUserService user)
{
    private async Task<HashSet<Guid>> ScopeAsync(Guid? areaId, CancellationToken ct)
    {
        var (role, areas) = await new FarmAreaScope(uow, user).DashboardSelectionAsync(areaId, ct);
        if (role != UserRole.FarmAdministrator || areas == null) throw AppException.Forbidden();
        return areas;
    }

    public async Task<MonitoringOverview> OverviewAsync(Guid? areaId, CancellationToken ct)
    {
        var scope = await ScopeAsync(areaId, ct);
        var now = DateTime.UtcNow;
        var cards = new DashboardCards(uow, scope, now);
        var counts = (await cards.Boxes().GroupBy(_ => 1).Select(g => new
        {
            Total = g.Count(), Occupied = g.Count(x => x.Occupied), Available = g.Count(x => x.Available),
            Maintenance = g.Count(x => !x.Occupied && x.BlockReason == "maintenance"),
            Code = g.Min(x => !x.Occupied && x.BlockReason == "maintenance" ? x.Code : null)
        }).ReadListAsync(ct)).SingleOrDefault();

        var alerts = await cards.OpenAlerts(UserRole.FarmAdministrator)
            .Where(a => a.IncidentType != "crab_molting").ReadListAsync(ct);
        var sources = await AlertSource.ResolveAsync(uow, alerts, ct, now);
        var ids = scope.ToArray();
        var kiosks = await uow.FarmKiosks.Query().AsNoTracking()
            .Where(k => ids.Contains(k.FarmingAreaId) && k.Status != "Revoked")
            .Select(k => new Domain.Entities.FarmKiosk { Id = k.Id, Status = k.Status, LastSeenAt = k.LastSeenAt })
            .ReadListAsync(ct);
        var policy = await DeviceConnectionPolicy.LoadAsync(uow, kiosks.Select(k => k.Id).ToArray(), ct);
        var states = kiosks.Select(k => policy.KioskStatus(k, now)).ToArray();
        return new(areaId, DashboardService.ScopeVersion(areaId, scope), now,
            counts?.Total ?? 0, counts?.Occupied ?? 0, counts?.Available ?? 0, counts?.Maintenance ?? 0,
            counts?.Maintenance == 1 ? counts.Code : null, alerts.Count,
            alerts.Count(a => a.Status == AlertStatus.Acknowledged),
            alerts.Count(a => sources[a.Id].CanAcknowledge(a, UserRole.FarmAdministrator)),
            alerts.Count(a => sources[a.Id].NeedsVerification),
            DashboardCards.GroupAlerts(alerts, sources, UserRole.FarmAdministrator),
            states.Length, states.Count(s => s == "Online"), states.Count(s => s == "Offline"));
    }

    public async Task<DashboardCardPageDto> DevicesAsync(Guid? areaId, int page, CancellationToken ct)
    {
        var scope = await ScopeAsync(areaId, ct);
        var result = await new DashboardCards(uow, scope, DateTime.UtcNow).PageAsync("devices", page, ct,
            filters: new DashboardCardFilters { PageSize = 10 });
        return result with { FarmingAreaId = areaId, ScopeVersion = DashboardService.ScopeVersion(areaId, scope) };
    }

    public async Task<MonitoringDeviceDetail> DeviceAsync(Guid? areaId, Guid id, CancellationToken ct)
    {
        var scope = await ScopeAsync(areaId, ct);
        var now = DateTime.UtcNow;
        var devices = await new FarmDeviceInventory(uow, scope, now).ReadAsync(ct, details: true, deviceId: id);
        var device = devices.SingleOrDefault() ?? throw AppException.NotFound("Device");
        var alerts = await new DashboardCards(uow, scope, now).OpenAlerts(UserRole.FarmAdministrator)
            .Where(a => a.IncidentType == "device_disconnect" && a.FarmingAreaId == device.AreaId)
            .ReadListAsync(ct);
        var sources = await AlertSource.ResolveAsync(uow, alerts, ct, now);
        return new(areaId, DashboardService.ScopeVersion(areaId, scope), now, device,
            alerts.Where(a => sources[a.Id].VerifiedId == id).Select(a => a.Id).ToArray());
    }

    private async Task<ILookup<Guid?, Guid>> BoxAlertsAsync(DashboardCards cards, CancellationToken ct)
    {
        var incidents = await cards.OpenAlerts(UserRole.FarmAdministrator)
            .Where(a => a.IncidentType == "rail_capture_failed" || a.IncidentType == "rail_ai_failed")
            .ReadListAsync(ct);
        var sources = await AlertSource.ResolveAsync(uow, incidents, ct);
        return sources.Where(p => p.Value.BoxId.HasValue).ToLookup(p => p.Value.BoxId, p => p.Key);
    }

    public async Task<DashboardCardPageDto> BoxesAsync(Guid? areaId, int page, Guid? rowId, string? state,
        string? search, CancellationToken ct)
    {
        var scope = await ScopeAsync(areaId, ct);
        search = search?.Trim().ToLowerInvariant();
        if (page is < 1 or > 100000 || rowId == Guid.Empty || search?.Length > 80 ||
            state is not (null or "occupied" or "available" or "unavailable" or "maintenance" or "review" or "alerts"))
            throw AppException.BadRequest("Bộ lọc hộp nuôi không hợp lệ.");
        var cards = new DashboardCards(uow, scope, DateTime.UtcNow);
        var alerts = await BoxAlertsAsync(cards, ct);
        var filters = new DashboardCardFilters { PageSize = 5, RowId = rowId,
            Reason = state == "maintenance" ? "maintenance" : null };
        var status = state is "occupied" or "available" or "unavailable" ? state : null;
        var result = await cards.InventoryPageAsync("boxes", page, status, filters, search, ct,
            state == "alerts" ? alerts.Select(g => g.Key!.Value).ToArray() : null, state == "review");
        foreach (var box in result.Items) box.BoxAlertCount = alerts[box.Id].Count();
        return result with { FarmingAreaId = areaId, ScopeVersion = DashboardService.ScopeVersion(areaId, scope) };
    }

    public async Task<MonitoringBoxDetail> BoxAsync(Guid? areaId, Guid id, CancellationToken ct)
    {
        var scope = await ScopeAsync(areaId, ct);
        var now = DateTime.UtcNow;
        var cards = new DashboardCards(uow, scope, now);
        var version = DashboardService.ScopeVersion(areaId, scope);
        var item = await cards.BoxAsync(id, ct);
        var alerts = await BoxAlertsAsync(cards, ct);
        var operations = await uow.FarmOperations.LatestByBoxAsync(new HashSet<Guid> { id }, ct);
        return new(areaId, version, now, item,
            operations.TryGetValue(id, out var at) && at <= now ? at : null, alerts[id].ToArray());
    }
}

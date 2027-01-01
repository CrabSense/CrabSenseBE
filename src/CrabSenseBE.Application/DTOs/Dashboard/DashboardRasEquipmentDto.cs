namespace CrabSenseBE.Application.DTOs.Dashboard;

public sealed record DashboardRasEquipmentDto(
    Guid FarmingAreaId, bool HasRasSystem, DashboardRasSummary Summary,
    IReadOnlyList<DashboardRasGroup> Equipment)
{
    public DateTime AsOfUtc { get; init; }
    public string ScopeVersion => $"area:{FarmingAreaId:D}";
    public DateTime? SourceUpdatedAtUtc => Equipment.Max(row => row.ReportedAt);
    public string DataStatus => !HasRasSystem ? "not_configured" : Equipment.Count == 0 ? "empty"
        : Summary.Unconfirmed > 0 || Summary.Offline > 0 ? "partial" : "ready";
    public string? ReasonCode => !HasRasSystem ? "no_ras_system" : Equipment.Count == 0 ? "no_pumps" : null;
}

public sealed record DashboardRasSummary(
    int InventoryCount, int TotalGroups, int ConfiguredGroups,
    int On, int Off, int Offline, int Unconfirmed);

// A row and its drawer describe the same observation. No control bindings or credentials.
public sealed record DashboardRasGroup(
    Guid Id, string Group, string Name, string Location, string State,
    DateTime? ReportedAt, int? ValidForMs, string? ControllerName, string? ControllerCode,
    string? PortCode, int? Channel, string ConnectionStatus, IReadOnlyList<Guid> RelatedAlertIds);

namespace CrabSenseBE.Application.DTOs.Dashboard;

public sealed record DashboardAreaOptionDto(
    Guid Id, string Code, string Name, string Status, int BoxCount)
{
    public bool IsActive => Status == "Active";
}

public sealed record DashboardAreaScopeDto(
    DateTime AsOfUtc, string ScopeVersion, IReadOnlyList<DashboardAreaOptionDto> Areas)
{
    public int TotalAreas => Areas.Count;
    public bool SupportsFarmMonitoring => true;
    public int ActiveAreas => Areas.Count(a => a.IsActive);
    public int SuspendedAreas => Areas.Count(a => a.Status == "Suspended");
    public int ClosedAreas => Areas.Count(a => a.Status == "Closed");
    public int TotalBoxes => Areas.Sum(a => a.BoxCount);
}

public sealed record DashboardLotOptionDto(
    Guid Id, string LotCode, string? Name, IReadOnlyList<Guid> FarmingAreaIds);

public sealed record DashboardLotOptionsDto(
    DateTime AsOfUtc, Guid? FarmingAreaId, string ScopeVersion, IReadOnlyList<DashboardLotOptionDto> Items);

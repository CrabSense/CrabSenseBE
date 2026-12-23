namespace CrabSenseBE.Application.DTOs.Farm;

public sealed record CrabLotActivityDto(
    string Id, DateTime CreatedAt, Guid UserId, string? UserName,
    string Action, string? Details, Guid? AreaId = null, string? AreaName = null,
    string? Result = null, int? ActualQuantity = null, int? DeadQuantity = null);

public sealed record CrabLotActivityHistoryDto(
    IReadOnlyList<CrabLotActivityDto> Events, bool HasMore, bool Incomplete);

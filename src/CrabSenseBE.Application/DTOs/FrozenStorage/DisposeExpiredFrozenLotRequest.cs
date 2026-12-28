namespace CrabSenseBE.Application.DTOs.FrozenStorage;

public record DisposeExpiredFrozenLotRequest(int Quantity, decimal WeightKg, string? Reason);

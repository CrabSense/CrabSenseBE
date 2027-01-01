namespace CrabSenseBE.Application.Interfaces;

/// <summary>
/// Provides information about the currently authenticated user.
/// </summary>
public interface ICurrentUserService
{
    Guid UserId { get; }
    Guid? StockingAreaId => null;
    bool IsAuthenticated { get; }
}


using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Represents the authorized context for a whole-lot
/// Farm Manager inspection.
/// </summary>
internal sealed record AuthorizedCrabLotInspectionContext(
    AppUser Manager,
    Guid FarmAdministratorId,
    CrabLot Lot,
    IReadOnlyList<Guid> FarmingAreaIds);

/// <summary>
/// Enforces strict actor, ownership, and whole-lot area authorization
/// for inbound crab lot inspections.
///
/// This guard does not permit unscoped execution,
/// including legacy unscoped test execution.
///
/// Authorization must be evaluated inside the transaction
/// that persists the inspection and crab lot transition.
/// </summary>
internal sealed class CrabLotInspectionAuthorizationGuard
{
    private readonly IUnitOfWork _uow;

    private readonly FarmAreaScope _areaScope;

    public CrabLotInspectionAuthorizationGuard(
        IUnitOfWork uow,
        ICurrentUserService currentUser)
    {
        _uow = uow
            ?? throw new ArgumentNullException(nameof(uow));

        ArgumentNullException.ThrowIfNull(currentUser);

        _areaScope = new FarmAreaScope(
            uow,
            currentUser);
    }

    /// <summary>
    /// Requires an active Farm Manager with valid ownership
    /// and operational authorization.
    ///
    /// The persisted account role is authoritative.
    /// </summary>
    private async Task<AppUser> RequireActiveManagerAsync(
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var manager = await _areaScope.CurrentUserAsync(ct);

        // Never permit the unscoped execution path.
        if (manager is null)
        {
            throw AppException.Unauthorized(
                "Authentication is required.");
        }

        if (manager.Id == Guid.Empty ||
            !manager.IsActive)
        {
            throw AppException.Unauthorized(
                "The current account is invalid or inactive.");
        }

        if (manager.Role != UserRole.FarmManager)
        {
            throw AppException.Forbidden(
                "Only an active Farm Manager may perform a direct crab lot inspection.");
        }

        if (manager.OwningFarmAdministratorId is not Guid ownerId ||
            ownerId == Guid.Empty)
        {
            throw AppException.Forbidden(
                "The Farm Manager does not have valid Farm Administrator ownership.");
        }

        return manager;
    }

    /// <summary>
    /// Requires authorization over every farming area
    /// associated with the specified crab lot.
    ///
    /// Lot and area information is loaded from persistence.
    /// Client-supplied area identifiers are never used
    /// as authorization evidence.
    /// </summary>
    public async Task<AuthorizedCrabLotInspectionContext>
        RequireWholeLotManagerAsync(
            Guid crabLotId,
            CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot identifier is required.");
        }

        // Resolve the authenticated persisted Manager
        // before accessing the requested crab lot.
        var manager = await RequireActiveManagerAsync(ct);

        var ownerId =
            manager.OwningFarmAdministratorId
            ?? throw AppException.Forbidden(
                "The Farm Manager does not have valid Farm Administrator ownership.");

        // Reuse the existing operational scope resolver.
        //
        // For Farm Managers, this validates explicit ownership,
        // Manager assignments, area ownership, and the active
        // owning Farm Administrator.
        var allowedAreaIds =
            await _areaScope.AreaIdsAsync(ct);

        if (allowedAreaIds is null ||
            allowedAreaIds.Count == 0)
        {
            throw AppException.Forbidden(
                "The Farm Manager does not have valid farming area authorization.");
        }

        // Load the lot using its server-side identifier.
        var lot = await _uow.CrabLots.GetByIdAsync(
            crabLotId,
            ct);

        if (lot is null)
        {
            throw AppException.NotFound("CrabLot");
        }

        // Load the complete persisted area scope of the lot.
        var areaLinks =
            (await _uow.CrabLotAreas.FindAsync(
                link => link.CrabLotId == crabLotId,
                ct))
            .ToList();

        if (areaLinks.Count == 0)
        {
            throw AppException.Forbidden(
                "The crab lot does not have valid farming area assignments.");
        }

        // Fail closed for inconsistent relationship data.
        if (areaLinks.Any(link =>
                link.CrabLotId != crabLotId ||
                link.FarmingAreaId == Guid.Empty))
        {
            throw AppException.Forbidden(
                "The crab lot contains invalid farming area assignments.");
        }

        var lotAreaIds = areaLinks
            .Select(link => link.FarmingAreaId)
            .Distinct()
            .OrderBy(areaId => areaId)
            .ToArray();

        if (lotAreaIds.Length == 0)
        {
            throw AppException.Forbidden(
                "The crab lot does not have valid farming area assignments.");
        }

        // Partial area access does not authorize
        // an operation affecting the entire lot.
        if (lotAreaIds.Any(areaId =>
                !allowedAreaIds.Contains(areaId)))
        {
            throw AppException.Forbidden(
                "The Farm Manager must be authorized to manage every farming area associated with the crab lot.");
        }

        return new AuthorizedCrabLotInspectionContext(
            manager,
            ownerId,
            lot,
            Array.AsReadOnly(lotAreaIds));
    }
}

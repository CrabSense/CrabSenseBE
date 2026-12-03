
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;

namespace CrabSenseBE.Application.Interfaces;

/// <summary>
/// Provides inbound crab lot inspection operations.
///
/// Direct Manager inspection is implemented in WF-01 STEP 04.
/// Staff inspection assignment and review will be introduced
/// separately in STEP 05.
/// </summary>
public interface ICrabLotInspectionService
{
    /// <summary>
    /// Performs a direct Farm Manager inspection
    /// of an entire crab lot.
    ///
    /// The authenticated Manager must be active and authorized
    /// to manage all farming areas associated with the lot.
    ///
    /// A successful operation atomically creates a completed
    /// inspection assignment, an accepted inspection report,
    /// and the corresponding crab lot status transition.
    /// </summary>
    Task<ApiResponse<CrabLotInspectionDto>>
        CreateDirectInspectionAsync(
            Guid crabLotId,
            CreateDirectCrabLotInspectionRequest request,
            CancellationToken ct = default);
}


using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Entities;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Validates client-supplied stocking request data.
///
/// This validator does not access persistence, establish
/// actor authorization, resolve accepted inspection reports,
/// validate actual capacity, or modify domain entities.
/// </summary>
internal static class CrabLotStockingRequestValidator
{
    /// <summary>
    /// Validates a new stocking assignment request.
    /// </summary>
    public static void ValidateAssign(
        Guid crabLotId,
        AssignCrabLotStockingRequest request)
    {
        EnsureValidLotId(crabLotId);

        if (request is null)
        {
            throw AppException.BadRequest(
                "A stocking assignment request is required.");
        }

        EnsureValidStaffId(
            request.StaffUserId);

        EnsureValidFarmingAreaId(
            request.FarmingAreaId);

        RequireExpectedLotVersion(
            request.ExpectedLotVersion);

        ValidateNotes(
            request.Notes);
    }

    /// <summary>
    /// Validates a pre-start stocking reassignment request.
    /// </summary>
    public static void ValidateReassign(
        Guid crabLotId,
        ReassignCrabLotStockingRequest request)
    {
        EnsureValidLotId(crabLotId);

        if (request is null)
        {
            throw AppException.BadRequest(
                "A stocking reassignment request is required.");
        }

        EnsureValidStaffId(
            request.StaffUserId);

        EnsureValidFarmingAreaId(
            request.FarmingAreaId);

        RequireExpectedLotVersion(
            request.ExpectedLotVersion);

        RequireExpectedAssignmentVersion(
            request.ExpectedAssignmentVersion);

        ValidateNotes(
            request.Notes);
    }

    /// <summary>
    /// Validates a Start Stocking request.
    /// </summary>
    public static void ValidateStart(
        Guid crabLotId,
        StartCrabLotStockingRequest request)
    {
        EnsureValidLotId(crabLotId);

        if (request is null)
        {
            throw AppException.BadRequest(
                "A Start Stocking request is required.");
        }

        RequireExpectedLotVersion(
            request.ExpectedLotVersion);

        RequireExpectedAssignmentVersion(
            request.ExpectedAssignmentVersion);
    }

    /// <summary>
    /// Requires an explicitly supplied lot concurrency version.
    ///
    /// Zero is a valid concurrency version.
    /// </summary>
    internal static uint RequireExpectedLotVersion(
        uint? expectedVersion)
    {
        if (!expectedVersion.HasValue)
        {
            throw AppException.BadRequest(
                "The expected crab lot concurrency " +
                "version is required.");
        }

        return expectedVersion.Value;
    }

    /// <summary>
    /// Requires an explicitly supplied, non-negative
    /// stocking assignment concurrency version.
    /// </summary>
    internal static long RequireExpectedAssignmentVersion(
        long? expectedVersion)
    {
        if (!expectedVersion.HasValue)
        {
            throw AppException.BadRequest(
                "The expected stocking assignment " +
                "concurrency version is required.");
        }

        if (expectedVersion.Value < 0L)
        {
            throw AppException.BadRequest(
                "The expected stocking assignment " +
                "concurrency version cannot be negative.");
        }

        return expectedVersion.Value;
    }

    /// <summary>
    /// Normalizes optional notes using the same
    /// semantics as the stocking domain entity.
    /// </summary>
    internal static string? NormalizeNotes(
        string? notes)
    {
        ValidateNotes(notes);

        return string.IsNullOrWhiteSpace(notes)
            ? null
            : notes.Trim();
    }

    private static void EnsureValidLotId(
        Guid crabLotId)
    {
        if (crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot identifier is required.");
        }
    }

    private static void EnsureValidStaffId(
        Guid staffUserId)
    {
        if (staffUserId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "A valid Stocking Staff identifier is required.");
        }
    }

    private static void EnsureValidFarmingAreaId(
        Guid farmingAreaId)
    {
        if (farmingAreaId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "A valid stocking execution area is required.");
        }
    }

    private static void ValidateNotes(
        string? notes)
    {
        if (notes is
            {
                Length: > CrabLotStockingAssignment.MaxNotesLength
            })
        {
            throw AppException.BadRequest(
                $"Stocking notes must not exceed " +
                $"{CrabLotStockingAssignment.MaxNotesLength} " +
                "characters.");
        }
    }
}

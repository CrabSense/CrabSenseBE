using CrabSenseBE.Application.Common;

namespace CrabSenseBE.Application.Services;

public sealed partial class CrabLotStockingService
{
    /// <summary>
    /// Records one effective canonical registration request
    /// against the stocking assignment and its crab lot.
    ///
    /// Both application-managed concurrency versions are
    /// advanced exactly once, independently of batch size.
    ///
    /// This method does not save changes, create crabs,
    /// allocate boxes, or transition the workflow state.
    ///
    /// The caller must invoke this method after validating
    /// the complete registration request and persist all
    /// related mutations inside the same transaction.
    /// </summary>
    private void MarkRegistrationProgress(
        AuthorizedCrabLotRegistrationContext context,
        Guid staffUserId,
        DateTime now)
    {
        ArgumentNullException.ThrowIfNull(context);

        var lot = context.Stocking.Lot;

        var assignment = context.Stocking.Assignment;

        // Reuse existing version-advancement protection.
        CrabLotStockingEligibilityGuard
            .EnsureLotVersionCanAdvance(lot);

        EnsureAssignmentVersionCanAdvance(assignment);

        if (now == default ||
            now.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "A valid UTC registration timestamp is required.",
                nameof(now));
        }

        if (lot.UpdatedAt.HasValue &&
            now < lot.UpdatedAt.Value)
        {
            throw AppException.Conflict(
                "Registration cannot precede the latest " +
                "crab lot mutation.");
        }

        // Domain behavior advances the assignment version
        // without modifying its canonical lifecycle.
        assignment.RecordRegistration(
            lot,
            staffUserId,
            context.RegisteredQuantity,
            context.RequestedQuantity,
            now);

        _uow.CrabLotStockingAssignments.Update(
            assignment);

        // Reuse the STEP 06 lot mutation contract.
        MarkStockingLotMutation(
            lot,
            now);
    }
}

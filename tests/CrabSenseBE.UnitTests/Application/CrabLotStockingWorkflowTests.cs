
using System.Linq.Expressions;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.UnitTests;
using FluentAssertions;
using Moq;
using Xunit;
using static CrabSenseBE.UnitTests.AuthorizationFixtureExtensions;

namespace CrabSenseBE.UnitTests.Application;

/// <summary>
/// Critical application-level coverage for WF-01
/// independent stocking authorization.
///
/// Mocked repository execution verifies business rules,
/// task authorization and application mutation boundaries.
///
/// Real database isolation, concurrency and rollback
/// are verified separately by PostgreSQL tests.
/// </summary>
public sealed class CrabLotStockingWorkflowTests
{


[Fact]
public async Task
    AssignStocking_EnforcesCanonicalInspectionAndPhysicalCapacity()
{
    // Arrange
    var fixture = new Fixture();

    var lot = fixture.Lot;

    var originalLotVersion =
        lot.ConcurrencyVersion;

    var originalLotUpdatedAt =
        lot.UpdatedAt;

    var originalInspectionVersion =
        fixture.InspectionAssignment.ConcurrencyVersion;

    var originalReportVersion =
        fixture.AcceptedReport.ConcurrencyVersion;

    fixture.TargetQuantity.Should().Be(6);

    (lot.Quantity - lot.DeadOnArrival)
        .Should().Be(9);

    fixture.StockingAssignments.Should().BeEmpty();

    fixture.AuditLogs.Should().BeEmpty();

    fixture.SaveCount.Should().Be(0);

    // ========================================
    // CT-01.1
    // Missing accepted inspection report.
    // ========================================

    fixture.UseActor(
        fixture.ResponsibleManager);

    fixture.InspectionReports.Clear();

    var missingReportException =
        await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.AssignStockingAsync(
                lot.Id,
                fixture.CreateAssignRequest(
                    fixture.StaffA,
                    fixture.AreaA)));

    missingReportException.StatusCode
        .Should().Be(409);

    fixture.StockingAssignments.Should().BeEmpty();

    fixture.AuditLogs.Should().BeEmpty();

    fixture.SaveCount.Should().Be(0);

    lot.ConcurrencyVersion
        .Should().Be(originalLotVersion);

    // Restore the canonical accepted report
    // for the remaining assignment scenarios.
    fixture.InspectionReports.Add(
        fixture.AcceptedReport);

    // ========================================
    // CT-01.2
    // Whole-lot scope alone is insufficient.
    //
    // OtherManager manages both lot areas,
    // but is not the responsible Manager.
    // ========================================

    fixture.UseActor(
        fixture.OtherManager);

    var unrelatedManagerException =
        await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.AssignStockingAsync(
                lot.Id,
                fixture.CreateAssignRequest(
                    fixture.StaffC,
                    fixture.AreaA)));

    unrelatedManagerException.StatusCode
        .Should().Be(403);

    fixture.StockingAssignments.Should().BeEmpty();

    fixture.AuditLogs.Should().BeEmpty();

    fixture.SaveCount.Should().Be(0);

    lot.ConcurrencyVersion
        .Should().Be(originalLotVersion);

    // ========================================
    // CT-01.3
    // A responsible Manager cannot assign
    // Staff belonging to another Manager.
    // ========================================

    fixture.UseActor(
        fixture.ResponsibleManager);

    var unrelatedStaffException =
        await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.AssignStockingAsync(
                lot.Id,
                fixture.CreateAssignRequest(
                    fixture.StaffC,
                    fixture.AreaA)));

    unrelatedStaffException.StatusCode
        .Should().Be(403);

    fixture.StockingAssignments.Should().BeEmpty();

    fixture.AuditLogs.Should().BeEmpty();

    fixture.SaveCount.Should().Be(0);

    lot.ConcurrencyVersion
        .Should().Be(originalLotVersion);

    // ========================================
    // CT-01.4
    // The assigned area must have at least one available box.
    // Empty boxes in Area B do not count toward Area A.
    // ========================================

    var areaABoxes =
        fixture.GetAreaBoxes(
            fixture.AreaA.Id);

    areaABoxes.Should().HaveCount(6);

    var areaBBoxes =
        fixture.GetAreaBoxes(
            fixture.AreaB.Id);

    areaBBoxes.Should().HaveCount(8);

    foreach (var box in areaABoxes)
    {
        box.IsOccupied = true;
        box.Status = "Occupied";
    }

    var capacityException =
        await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.AssignStockingAsync(
                lot.Id,
                fixture.CreateAssignRequest(
                    fixture.StaffA,
                    fixture.AreaA)));

    capacityException.StatusCode
        .Should().Be(409);

    capacityException.Message
        .Should().Contain("sức chứa đã giữ");

    // All rejected operations must leave the
    // application's mutation state unchanged.
    fixture.StockingAssignments.Should().BeEmpty();

    fixture.AuditLogs.Should().BeEmpty();

    fixture.Crabs.Should().BeEmpty();

    fixture.Allocations.Should().BeEmpty();

    fixture.SaveCount.Should().Be(0);

    lot.ConcurrencyVersion
        .Should().Be(originalLotVersion);

    lot.UpdatedAt
        .Should().Be(originalLotUpdatedAt);

    lot.StockedAt.Should().BeNull();

    lot.ClosedAt.Should().BeNull();

    lot.Status.Should().Be(
        CrabLotStatuses.Allocating);

    // One box cannot cover the accepted target of six.
    var blockedBox = areaABoxes.First();
    blockedBox.IsOccupied = false;
    blockedBox.Status = "Empty";

    var insufficient = await Assert.ThrowsAsync<AppException>(
        () => fixture.Service.AssignStockingAsync(
            lot.Id, fixture.CreateAssignRequest(fixture.StaffA, fixture.AreaA)));
    insufficient.StatusCode.Should().Be(409);

    foreach (var box in areaABoxes)
    {
        box.IsOccupied = false;
        box.Status = "Empty";
    }

    // CT-01.5: the full target fits in the assigned area.
    var request =
        fixture.CreateAssignRequest(
            fixture.StaffA,
            fixture.AreaA,
            notes: "  Initial stocking task  ");

    var response =
        await fixture.Service.AssignStockingAsync(
            lot.Id,
            request);

    response.Success.Should().BeTrue();

    response.Data.Should().NotBeNull();

    var result = response.Data!;

    var assignment =
        fixture.StockingAssignments
            .Should()
            .ContainSingle()
            .Subject;

    // ========================================
    // CT-01.6
    // Canonical assignment identity.
    // ========================================

    assignment.Id.Should().NotBeEmpty();

    assignment.CrabLotId.Should().Be(
        lot.Id);

    assignment.InspectionReportId.Should().Be(
        fixture.AcceptedReport.Id);

    assignment.AssignedByUserId.Should().Be(
        fixture.ResponsibleManager.Id);

    assignment.AssignedStaffUserId.Should().Be(
        fixture.StaffA.Id);

    assignment.FarmingAreaId.Should().Be(
        fixture.AreaA.Id);

    // The accepted actual live quantity is
    // authoritative, not the declared quantity.
    assignment.TargetQuantity.Should().Be(6);

    assignment.TargetQuantity.Should().Be(
        fixture.AcceptedReport.ActualLiveQuantity);

    assignment.TargetQuantity.Should().NotBe(
        lot.Quantity - lot.DeadOnArrival);

    assignment.Status.Should().Be(
        CrabLotStockingAssignmentStatus.Assigned);

    assignment.Notes.Should().Be(
        "Initial stocking task");

    // ========================================
    // CT-01.7
    // Lifecycle timestamps and concurrency.
    // ========================================

    assignment.StartedAt.Should().BeNull();

    assignment.AssignedAt
        .Should().NotBe(default(DateTime));

    assignment.AssignedAt.Kind
        .Should().Be(DateTimeKind.Utc);

    assignment.CreatedAt
        .Should().Be(assignment.AssignedAt);

    assignment.ConcurrencyVersion
        .Should().Be(0L);

    lot.ConcurrencyVersion.Should().Be(
        originalLotVersion + 1u);

    lot.UpdatedAt.Should().Be(
        assignment.AssignedAt);

    lot.Status.Should().Be(
        CrabLotStatuses.Allocating);

    lot.StockedAt.Should().BeNull();

    lot.ClosedAt.Should().BeNull();

    // Declared inbound quantities and accepted
    // inspection evidence must remain unchanged.
    lot.Quantity.Should().Be(10);

    lot.DeadOnArrival.Should().Be(1);

    fixture.InspectionAssignment
        .ConcurrencyVersion
        .Should().Be(originalInspectionVersion);

    fixture.AcceptedReport
        .ConcurrencyVersion
        .Should().Be(originalReportVersion);

    fixture.AcceptedReport.Status.Should().Be(
        CrabLotInspectionReportStatus.Accepted);

    fixture.AcceptedReport.ActualQuantity
        .Should().Be(8);

    fixture.AcceptedReport.ActualDeadOnArrival
        .Should().Be(2);

    // ========================================
    // CT-01.8
    // Public operation response contract.
    // ========================================

    result.Changed.Should().BeTrue();

    result.CrabLotId.Should().Be(lot.Id);

    result.LotCode.Should().Be(lot.LotCode);

    result.LotStatus.Should().Be(
        CrabLotStatuses.Allocating);

    result.StockedAt.Should().BeNull();

    result.ClosedAt.Should().BeNull();

    result.LotConcurrencyVersion.Should().Be(
        lot.ConcurrencyVersion);

    result.Assignment.Id.Should().Be(
        assignment.Id);

    result.Assignment.CrabLotId.Should().Be(
        lot.Id);

    result.Assignment.InspectionReportId
        .Should().Be(fixture.AcceptedReport.Id);

    result.Assignment.AssignedStaffUserId
        .Should().Be(fixture.StaffA.Id);

    result.Assignment.Status
        .Should().Be("Assigned");

    result.Assignment.TargetQuantity
        .Should().Be(6);

    result.Assignment.ConcurrencyVersion
        .Should().Be(0L);

    result.Capacity.FarmingAreaId.Should().Be(
        fixture.AreaA.Id);

    result.Capacity.TargetQuantity
        .Should().Be(6);

    result.Capacity.AvailableBoxCount
        .Should().Be(6);

    result.Capacity.RemainingCapacity
        .Should().Be(0);

    result.Capacity.ShortageQuantity
        .Should().Be(0);

    result.Capacity.HasSufficientCapacity
        .Should().BeTrue();

    result.Capacity.IsReservation
        .Should().BeFalse();

    // ========================================
    // CT-01.9
    // Capacity observation must not reserve
    // or modify physical boxes.
    // ========================================

    fixture.Boxes.Should().HaveCount(14);

    fixture.Boxes.Count(box => !box.IsOccupied && box.Status == "Empty")
        .Should().Be(14);
    fixture.Boxes.Count(box => box.IsOccupied && box.Status == "Occupied")
        .Should().Be(0);

    fixture.Crabs.Should().BeEmpty();

    fixture.Allocations.Should().BeEmpty();

    fixture.UnitOfWork.Verify(
        x => x.Boxes.Update(
            It.IsAny<Box>()),
        Times.Never);

    fixture.UnitOfWork.Verify(
        x => x.Crabs.AddAsync(
            It.IsAny<Crab>(),
            It.IsAny<CancellationToken>()),
        Times.Never);

    fixture.UnitOfWork.Verify(
        x => x.CrabBoxAllocations.AddAsync(
            It.IsAny<CrabBoxAllocation>(),
            It.IsAny<CancellationToken>()),
        Times.Never);

    // Exactly one effective application save.
    fixture.SaveCount.Should().Be(1);

    // ========================================
    // CT-01.10
    // Successful assignment operation audit.
    // ========================================

    var audit =
        fixture.AuditLogs
            .Should()
            .ContainSingle()
            .Subject;

    audit.Action.Should().Be(
        "AssignCrabLotStocking");

    audit.EntityType.Should().Be(
        nameof(CrabLot));

    audit.EntityId.Should().Be(lot.Id);

    audit.UserId.Should().Be(
        fixture.ResponsibleManager.Id);

    audit.Details.Should().NotBeNullOrWhiteSpace();

    audit.Details.Should().Contain(
        $"AssignmentId={assignment.Id}");

    audit.Details.Should().Contain(
        $"InspectionReportId={fixture.AcceptedReport.Id}");

    audit.Details.Should().Contain(
        "TargetQuantity=6");

    audit.Details.Should().Contain(
        "CapacityReserved=false");

    // ========================================
    // CT-01.11
    // Duplicate assignment rejection.
    //
    // Use the latest lot version so that
    // rejection is caused by assignment
    // uniqueness, not stale concurrency.
    // ========================================

    var assignedLotVersion =
        lot.ConcurrencyVersion;

    var assignedLotUpdatedAt =
        lot.UpdatedAt;

    var duplicateRequest =
        fixture.CreateAssignRequest(
            fixture.StaffB,
            fixture.AreaB);

    var duplicateException =
        await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.AssignStockingAsync(
                lot.Id,
                duplicateRequest));

    duplicateException.StatusCode
        .Should().Be(409);

    duplicateException.Message.Should().Contain(
        "A stocking assignment already exists");

    fixture.StockingAssignments
        .Should().ContainSingle()
        .Which.Should().BeSameAs(assignment);

    assignment.AssignedStaffUserId.Should().Be(
        fixture.StaffA.Id);

    assignment.FarmingAreaId.Should().Be(
        fixture.AreaA.Id);

    assignment.ConcurrencyVersion
        .Should().Be(0L);

    lot.ConcurrencyVersion.Should().Be(
        assignedLotVersion);

    lot.UpdatedAt.Should().Be(
        assignedLotUpdatedAt);

    fixture.SaveCount.Should().Be(1);

    fixture.AuditLogs.Should().ContainSingle();

    fixture.Crabs.Should().BeEmpty();

    fixture.Allocations.Should().BeEmpty();

    fixture.Boxes.Count(box => !box.IsOccupied && box.Status == "Empty")
        .Should().Be(14);
    fixture.Boxes.Count(box => box.IsOccupied && box.Status == "Occupied")
        .Should().Be(0);

    fixture.UnitOfWork.Verify(
        x => x.SaveChangesAsync(
            It.IsAny<CancellationToken>()),
        Times.Once);
}


[Fact]
public async Task
    ReassignStocking_PreservesIdentityAndRevokesPreviousStaffAccess()
{
    // Arrange
    var fixture = new Fixture();

    var lot = fixture.Lot;

    var assignment =
        await fixture.AssignToStaffAAsync();

    var originalAssignmentId =
        assignment.Id;

    var originalInspectionReportId =
        assignment.InspectionReportId;

    var originalManagerId =
        assignment.AssignedByUserId;

    var originalTargetQuantity =
        assignment.TargetQuantity;

    var originalCreatedAt =
        assignment.CreatedAt;

    var originalAssignedAt =
        assignment.AssignedAt;

    var originalAssignmentUpdatedAt =
        assignment.UpdatedAt;

    var originalAssignmentVersion =
        assignment.ConcurrencyVersion;

    var originalLotVersion =
        lot.ConcurrencyVersion;

    var originalLotUpdatedAt =
        lot.UpdatedAt;

    var originalStaffATokenVersion =
        fixture.StaffA.TokenVersion;

    var originalStaffBTokenVersion =
        fixture.StaffB.TokenVersion;

    var originalStaffAMembership =
        fixture.StaffMemberships.Single(
            membership =>
                membership.StaffUserId ==
                fixture.StaffA.Id);

    var originalStaffBMembership =
        fixture.StaffMemberships.Single(
            membership =>
                membership.StaffUserId ==
                fixture.StaffB.Id);

    var originalStaffAAreaId =
        originalStaffAMembership.FarmingAreaId;

    var originalStaffBAreaId =
        originalStaffBMembership.FarmingAreaId;

    var originalStaffAManagerId =
        originalStaffAMembership.ManagerUserId;

    var originalStaffBManagerId =
        originalStaffBMembership.ManagerUserId;

    assignment.AssignedStaffUserId
        .Should().Be(fixture.StaffA.Id);

    assignment.FarmingAreaId
        .Should().Be(fixture.AreaA.Id);

    assignment.Status.Should().Be(
        CrabLotStockingAssignmentStatus.Assigned);

    originalAssignmentVersion
        .Should().Be(0L);

    fixture.SaveCount.Should().Be(1);

    fixture.AuditLogs.Should().ContainSingle();

    // ========================================
    // CT-02.1
    // Confirm the original assigned Staff
    // can access the stocking task.
    // ========================================

    fixture.UseActor(fixture.StaffA);

    var originalStaffDetails =
        await fixture.Service.GetStockingDetailsAsync(
            lot.Id);

    originalStaffDetails.Success
        .Should().BeTrue();

    originalStaffDetails.Data
        .Should().NotBeNull();

    originalStaffDetails.Data!
        .IsAssignedStaff.Should().BeTrue();

    originalStaffDetails.Data
        .Assignment.Id.Should().Be(
            originalAssignmentId);

    var originalStaffTasks =
        await fixture.Service.GetStockingTasksAsync();

    originalStaffTasks.Success.Should().BeTrue();

    originalStaffTasks.Data.Should().NotBeNull();

    originalStaffTasks.Data!
        .Should().ContainSingle(
            task =>
                task.AssignmentId ==
                originalAssignmentId);

    var matchingLotTasks = await fixture.Service.GetStockingTasksAsync(lotId: lot.Id);
    matchingLotTasks.Data.Should().ContainSingle(task => task.AssignmentId == originalAssignmentId);
    var otherLotTasks = await fixture.Service.GetStockingTasksAsync(lotId: Guid.NewGuid());
    otherLotTasks.Data.Should().BeEmpty();

    // Replacement Staff must not have access
    // before the reassignment takes effect.
    fixture.UseActor(fixture.StaffB);

    var beforeReassignmentDenied =
        await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.GetStockingDetailsAsync(
                lot.Id));

    beforeReassignmentDenied.StatusCode
        .Should().Be(403);

    var replacementTasksBefore =
        await fixture.Service.GetStockingTasksAsync();

    replacementTasksBefore.Success
        .Should().BeTrue();

    replacementTasksBefore.Data!
        .Should().BeEmpty();

    fixture.SaveCount.Should().Be(1);

    fixture.AuditLogs.Should().ContainSingle();

    // ========================================
    // CT-02.2
    // Whole-lot scope does not authorize
    // a different Manager to reassign.
    // ========================================

    fixture.UseActor(
        fixture.OtherManager);

    var unrelatedManagerException =
        await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.ReassignStockingAsync(
                lot.Id,
                fixture.CreateReassignRequest(
                    fixture.StaffC,
                    fixture.AreaA)));

    unrelatedManagerException.StatusCode
        .Should().Be(403);

    // ========================================
    // CT-02.3
    // The responsible Manager cannot select
    // Staff belonging to another Manager.
    // ========================================

    fixture.UseActor(
        fixture.ResponsibleManager);

    var unrelatedStaffException =
        await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.ReassignStockingAsync(
                lot.Id,
                fixture.CreateReassignRequest(
                    fixture.StaffC,
                    fixture.AreaA)));

    unrelatedStaffException.StatusCode
        .Should().Be(403);

    // ========================================
    // CT-02.4
    // Reassignment must revalidate physical
    // capacity in the replacement Staff area.
    //
    // Reassignment is blocked when every box is occupied.
    // ========================================

    var replacementAreaBoxes =
        fixture.GetAreaBoxes(
            fixture.AreaB.Id);

    replacementAreaBoxes.Should().HaveCount(8);

    var blockedBoxes =
        replacementAreaBoxes
            .ToList();

    foreach (var box in blockedBoxes)
    {
        box.IsOccupied = true;

        box.Status = "Occupied";
    }

    var capacityException =
        await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.ReassignStockingAsync(
                lot.Id,
                fixture.CreateReassignRequest(
                    fixture.StaffB,
                    fixture.AreaB)));

    capacityException.StatusCode
        .Should().Be(409);

    // Restore available physical capacity.
    foreach (var box in blockedBoxes)
    {
        box.IsOccupied = false;

        box.Status = "Empty";
    }

    // ========================================
    // CT-02.5
    // A stale lot concurrency version must
    // not authorize reassignment.
    // ========================================

    var staleLotRequest =
        new ReassignCrabLotStockingRequest
        {
            StaffUserId = fixture.StaffB.Id,

            FarmingAreaId = fixture.AreaB.Id,

            ExpectedLotVersion =
                originalLotVersion - 1u,

            ExpectedAssignmentVersion =
                originalAssignmentVersion,

            Notes = "Replacement stocking task"
        };

    var staleLotException =
        await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.ReassignStockingAsync(
                lot.Id,
                staleLotRequest));

    staleLotException.StatusCode
        .Should().Be(409);

    // Every rejected request must preserve
    // the original task and lot state.
    fixture.StockingAssignments
        .Should().ContainSingle()
        .Which.Should().BeSameAs(assignment);

    assignment.AssignedStaffUserId
        .Should().Be(fixture.StaffA.Id);

    assignment.FarmingAreaId
        .Should().Be(fixture.AreaA.Id);

    assignment.AssignedAt
        .Should().Be(originalAssignedAt);

    assignment.UpdatedAt
        .Should().Be(originalAssignmentUpdatedAt);

    assignment.ConcurrencyVersion
        .Should().Be(originalAssignmentVersion);

    lot.ConcurrencyVersion
        .Should().Be(originalLotVersion);

    lot.UpdatedAt
        .Should().Be(originalLotUpdatedAt);

    assignment.StartedAt.Should().BeNull();

    lot.StockedAt.Should().BeNull();

    fixture.SaveCount.Should().Be(1);

    fixture.AuditLogs.Should().ContainSingle();

    // ========================================
    // CT-02.6
    // Perform a valid effective reassignment
    // from Staff A / Area A to Staff B / Area B.
    // ========================================

    var reassignRequest =
        fixture.CreateReassignRequest(
            fixture.StaffB,
            fixture.AreaB,
            notes: "  Replacement stocking task  ");

    var response =
        await fixture.Service.ReassignStockingAsync(
            lot.Id,
            reassignRequest);

    response.Success.Should().BeTrue();

    response.Data.Should().NotBeNull();

    var result = response.Data!;

    result.Changed.Should().BeTrue();

    // ========================================
    // CT-02.7
    // Immutable identity and canonical
    // inspection references must be preserved.
    // ========================================

    fixture.StockingAssignments
        .Should().ContainSingle()
        .Which.Should().BeSameAs(assignment);

    assignment.Id.Should().Be(
        originalAssignmentId);

    assignment.CrabLotId.Should().Be(
        lot.Id);

    assignment.InspectionReportId.Should().Be(
        originalInspectionReportId);

    assignment.AssignedByUserId.Should().Be(
        originalManagerId);

    assignment.TargetQuantity.Should().Be(
        originalTargetQuantity);

    assignment.CreatedAt.Should().Be(
        originalCreatedAt);

    // Only permitted assignment information
    // is changed.
    assignment.AssignedStaffUserId
        .Should().Be(fixture.StaffB.Id);

    assignment.FarmingAreaId
        .Should().Be(fixture.AreaB.Id);

    assignment.Notes.Should().Be(
        "Replacement stocking task");

    assignment.Status.Should().Be(
        CrabLotStockingAssignmentStatus.Assigned);

    assignment.StartedAt.Should().BeNull();

    assignment.AssignedAt
        .Should().BeOnOrAfter(originalAssignedAt);

    assignment.AssignedAt.Kind
        .Should().Be(DateTimeKind.Utc);

    assignment.UpdatedAt
        .Should().Be(assignment.AssignedAt);

    // Exactly one effective version advancement.
    assignment.ConcurrencyVersion.Should().Be(
        originalAssignmentVersion + 1L);

    lot.ConcurrencyVersion.Should().Be(
        originalLotVersion + 1u);

    lot.UpdatedAt.Should().Be(
        assignment.AssignedAt);

    lot.Status.Should().Be(
        CrabLotStatuses.Allocating);

    lot.StockedAt.Should().BeNull();

    lot.ClosedAt.Should().BeNull();

    fixture.SaveCount.Should().Be(2);

    fixture.AuditLogs.Should().HaveCount(2);

    // ========================================
    // CT-02.8
    // Validate the public operation response.
    // ========================================

    result.CrabLotId.Should().Be(lot.Id);

    result.LotConcurrencyVersion.Should().Be(
        lot.ConcurrencyVersion);

    result.Assignment.Id.Should().Be(
        originalAssignmentId);

    result.Assignment.AssignedStaffUserId
        .Should().Be(fixture.StaffB.Id);

    result.Assignment.FarmingAreaId
        .Should().Be(fixture.AreaB.Id);

    result.Assignment.InspectionReportId
        .Should().Be(originalInspectionReportId);

    result.Assignment.TargetQuantity
        .Should().Be(originalTargetQuantity);

    result.Assignment.Status
        .Should().Be("Assigned");

    result.Assignment.ConcurrencyVersion
        .Should().Be(
            assignment.ConcurrencyVersion);

    result.Capacity.FarmingAreaId
        .Should().Be(fixture.AreaB.Id);

    result.Capacity.TargetQuantity
        .Should().Be(6);

    result.Capacity.AvailableBoxCount
        .Should().Be(8);

    result.Capacity.RemainingCapacity
        .Should().Be(2);

    result.Capacity.ShortageQuantity
        .Should().Be(0);

    result.Capacity.HasSufficientCapacity
        .Should().BeTrue();

    result.Capacity.IsReservation
        .Should().BeFalse();

    // ========================================
    // CT-02.9
    // Reject a stale assignment version,
    // even when the lot version is current.
    // ========================================

    var effectiveLotVersion =
        lot.ConcurrencyVersion;

    var effectiveAssignmentVersion =
        assignment.ConcurrencyVersion;

    var effectiveLotUpdatedAt =
        lot.UpdatedAt;

    var effectiveAssignedAt =
        assignment.AssignedAt;

    var effectiveAssignmentUpdatedAt =
        assignment.UpdatedAt;

    var staleAssignmentRequest =
        new ReassignCrabLotStockingRequest
        {
            StaffUserId = fixture.StaffA.Id,

            FarmingAreaId = fixture.AreaA.Id,

            ExpectedLotVersion =
                effectiveLotVersion,

            ExpectedAssignmentVersion =
                originalAssignmentVersion,

            Notes = "Stale reassignment"
        };

    var staleAssignmentException =
        await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.ReassignStockingAsync(
                lot.Id,
                staleAssignmentRequest));

    staleAssignmentException.StatusCode
        .Should().Be(409);

    assignment.AssignedStaffUserId
        .Should().Be(fixture.StaffB.Id);

    assignment.FarmingAreaId
        .Should().Be(fixture.AreaB.Id);

    assignment.ConcurrencyVersion
        .Should().Be(effectiveAssignmentVersion);

    lot.ConcurrencyVersion
        .Should().Be(effectiveLotVersion);

    fixture.SaveCount.Should().Be(2);

    fixture.AuditLogs.Should().HaveCount(2);

    // ========================================
    // CT-02.10
    // Previous Staff must immediately lose
    // access to the reassigned stocking task.
    // ========================================

    fixture.UseActor(fixture.StaffA);

    var previousStaffDenied =
        await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.GetStockingDetailsAsync(
                lot.Id));

    previousStaffDenied.StatusCode
        .Should().Be(403);

    var previousStaffTasks =
        await fixture.Service.GetStockingTasksAsync();

    previousStaffTasks.Success
        .Should().BeTrue();

    previousStaffTasks.Data!
        .Should().BeEmpty();

    // The previous Staff must also be unable
    // to start the reassigned task.
    var previousStaffStartDenied =
        await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.StartStockingAsync(
                lot.Id,
                fixture.CreateStartRequest()));

    previousStaffStartDenied.StatusCode
        .Should().Be(403);

    assignment.StartedAt.Should().BeNull();

    lot.StockedAt.Should().BeNull();

    // ========================================
    // CT-02.11
    // Replacement Staff receives task-specific
    // access after effective reassignment.
    // ========================================

    fixture.UseActor(fixture.StaffB);

    var replacementDetails =
        await fixture.Service.GetStockingDetailsAsync(
            lot.Id);

    replacementDetails.Success
        .Should().BeTrue();

    replacementDetails.Data
        .Should().NotBeNull();

    replacementDetails.Data!
        .IsAssignedStaff.Should().BeTrue();

    replacementDetails.Data
        .IsResponsibleManager.Should().BeFalse();

    replacementDetails.Data
        .Assignment.Id.Should().Be(
            originalAssignmentId);

    replacementDetails.Data
        .Assignment.AssignedStaffUserId
        .Should().Be(fixture.StaffB.Id);

    var replacementTasks =
        await fixture.Service.GetStockingTasksAsync();

    replacementTasks.Success.Should().BeTrue();

    replacementTasks.Data.Should().NotBeNull();

    var replacementTask =
        replacementTasks.Data!
            .Should().ContainSingle()
            .Subject;

    replacementTask.AssignmentId.Should().Be(
        originalAssignmentId);

    replacementTask.CrabLotId.Should().Be(
        lot.Id);

    replacementTask.FarmingAreaId.Should().Be(
        fixture.AreaB.Id);

    replacementTask.AssignedStaffUserId
        .Should().Be(fixture.StaffB.Id);

    replacementTask.AssignmentStatus
        .Should().Be("Assigned");

    // ========================================
    // CT-02.12
    // Identical reassignment is a no-op.
    //
    // Staff, area and normalized notes
    // are identical to persisted values.
    // ========================================

    fixture.UseActor(
        fixture.ResponsibleManager);

    var noOpRequest =
        fixture.CreateReassignRequest(
            fixture.StaffB,
            fixture.AreaB,
            notes: "  Replacement stocking task  ");

    var noOpResponse =
        await fixture.Service.ReassignStockingAsync(
            lot.Id,
            noOpRequest);

    noOpResponse.Success.Should().BeTrue();

    noOpResponse.Data.Should().NotBeNull();

    var noOpResult =
        noOpResponse.Data!;

    noOpResult.Changed.Should().BeFalse();

    noOpResult.Assignment.Id.Should().Be(
        originalAssignmentId);

    noOpResult.Assignment.ConcurrencyVersion
        .Should().Be(effectiveAssignmentVersion);

    noOpResult.LotConcurrencyVersion
        .Should().Be(effectiveLotVersion);

    noOpResult.Capacity.AvailableBoxCount
        .Should().Be(8);

    noOpResult.Capacity.IsReservation
        .Should().BeFalse();

    // A no-op must not change any timestamp.
    assignment.AssignedAt
        .Should().Be(effectiveAssignedAt);

    assignment.UpdatedAt
        .Should().Be(effectiveAssignmentUpdatedAt);

    lot.UpdatedAt
        .Should().Be(effectiveLotUpdatedAt);

    assignment.ConcurrencyVersion
        .Should().Be(effectiveAssignmentVersion);

    lot.ConcurrencyVersion
        .Should().Be(effectiveLotVersion);

    fixture.SaveCount.Should().Be(2);

    fixture.AuditLogs.Should().HaveCount(2);

    // ========================================
    // CT-02.13
    // Verify the mutation audit boundary.
    // ========================================

    var reassignmentAudit =
        fixture.AuditLogs.Single(
            log =>
                log.Action ==
                "ReassignCrabLotStocking");

    reassignmentAudit.EntityId
        .Should().Be(lot.Id);

    reassignmentAudit.EntityType
        .Should().Be(nameof(CrabLot));

    reassignmentAudit.UserId
        .Should().Be(fixture.ResponsibleManager.Id);

    reassignmentAudit.Details
        .Should().NotBeNullOrWhiteSpace();

    fixture.AuditLogs
        .Count(log =>
            log.Action ==
            "AssignCrabLotStocking")
        .Should().Be(1);

    fixture.AuditLogs
        .Count(log =>
            log.Action ==
            "ReassignCrabLotStocking")
        .Should().Be(1);

    // ========================================
    // CT-02.14
    // Stocking task reassignment must not
    // mutate employee membership or sessions.
    // ========================================

    originalStaffAMembership.FarmingAreaId
        .Should().Be(originalStaffAAreaId);

    originalStaffBMembership.FarmingAreaId
        .Should().Be(originalStaffBAreaId);

    originalStaffAMembership.ManagerUserId
        .Should().Be(originalStaffAManagerId);

    originalStaffBMembership.ManagerUserId
        .Should().Be(originalStaffBManagerId);

    fixture.StaffA.TokenVersion
        .Should().Be(originalStaffATokenVersion);

    fixture.StaffB.TokenVersion
        .Should().Be(originalStaffBTokenVersion);

    fixture.StaffMemberships
        .Should().HaveCount(3);

    fixture.UnitOfWork.Verify(
        x => x.FarmStaffAssignments.Update(
            It.IsAny<FarmStaffAssignment>()),
        Times.Never);

    fixture.UnitOfWork.Verify(
        x => x.Users.Update(
            It.IsAny<AppUser>()),
        Times.Never);

    // ========================================
    // CT-02.15
    // Final persistence and domain boundaries.
    // ========================================

    fixture.StockingAssignments
        .Should().ContainSingle();

    fixture.Boxes.Should().HaveCount(14);

    fixture.Boxes.Should().OnlyContain(
        box => !box.IsOccupied &&
               box.Status == "Empty");

    fixture.Crabs.Should().BeEmpty();

    fixture.Allocations.Should().BeEmpty();

    assignment.Status.Should().Be(
        CrabLotStockingAssignmentStatus.Assigned);

    assignment.StartedAt.Should().BeNull();

    lot.StockedAt.Should().BeNull();

    lot.ClosedAt.Should().BeNull();

    lot.Status.Should().Be(
        CrabLotStatuses.Allocating);

    fixture.UnitOfWork.Verify(
        x => x.CrabLotStockingAssignments.AddAsync(
            It.IsAny<CrabLotStockingAssignment>(),
            It.IsAny<CancellationToken>()),
        Times.Once);

    fixture.UnitOfWork.Verify(
        x => x.CrabLotStockingAssignments.Update(
            It.IsAny<CrabLotStockingAssignment>()),
        Times.Once);

    fixture.UnitOfWork.Verify(
        x => x.CrabLots.Update(
            It.IsAny<CrabLot>()),
        Times.Exactly(2));

    fixture.UnitOfWork.Verify(
        x => x.Boxes.Update(
            It.IsAny<Box>()),
        Times.Never);

    fixture.UnitOfWork.Verify(
        x => x.SaveChangesAsync(
            It.IsAny<CancellationToken>()),
        Times.Exactly(2));
}



[Fact]
public async Task
    StockingReads_EnforceCurrentTaskAuthorizationWithoutMutations()
{
    // Arrange
    var fixture = new Fixture();

    var lot = fixture.Lot;

    var assignment =
        await fixture.AssignToStaffAAsync();

    var assignmentId = assignment.Id;

    var originalLotVersion =
        lot.ConcurrencyVersion;

    var originalAssignmentVersion =
        assignment.ConcurrencyVersion;

    var originalLotUpdatedAt =
        lot.UpdatedAt;

    var originalAssignmentUpdatedAt =
        assignment.UpdatedAt;

    var originalAssignedAt =
        assignment.AssignedAt;

    fixture.SaveCount.Should().Be(1);

    fixture.AuditLogs.Should().ContainSingle();

    // ========================================
    // CT-04.1
    // Responsible Manager can read details
    // and list the assigned stocking task.
    // ========================================

    fixture.UseActor(
        fixture.ResponsibleManager);

    var managerDetails =
        await fixture.Service.GetStockingDetailsAsync(
            lot.Id);

    managerDetails.Success.Should().BeTrue();

    managerDetails.Data.Should().NotBeNull();

    var managerDetail = managerDetails.Data!;

    managerDetail.CrabLotId.Should().Be(lot.Id);

    managerDetail.LotCode.Should().Be(lot.LotCode);

    managerDetail.LotStatus.Should().Be(
        CrabLotStatuses.Allocating);

    managerDetail.IsResponsibleManager
        .Should().BeTrue();

    managerDetail.IsAssignedStaff
        .Should().BeFalse();

    managerDetail.StockedAt.Should().BeNull();

    managerDetail.ClosedAt.Should().BeNull();

    managerDetail.LotConcurrencyVersion
        .Should().Be(originalLotVersion);

    managerDetail.Assignment.Id
        .Should().Be(assignmentId);

    managerDetail.Assignment.InspectionReportId
        .Should().Be(fixture.AcceptedReport.Id);

    managerDetail.Assignment.Status
        .Should().Be("Assigned");

    managerDetail.Assignment.TargetQuantity
        .Should().Be(6);

    managerDetail.Assignment.ConcurrencyVersion
        .Should().Be(originalAssignmentVersion);

    var managerTasks =
        await fixture.Service.GetStockingTasksAsync();

    managerTasks.Success.Should().BeTrue();

    managerTasks.Data.Should().NotBeNull();

    var managerTask =
        managerTasks.Data!
            .Should().ContainSingle()
            .Subject;

    managerTask.AssignmentId
        .Should().Be(assignmentId);

    managerTask.CrabLotId
        .Should().Be(lot.Id);

    managerTask.ResponsibleManagerId
        .Should().Be(fixture.ResponsibleManager.Id);

    managerTask.AssignedStaffUserId
        .Should().Be(fixture.StaffA.Id);

    managerTask.FarmingAreaId
        .Should().Be(fixture.AreaA.Id);

    managerTask.InspectionReportId
        .Should().Be(fixture.AcceptedReport.Id);

    managerTask.TargetQuantity
        .Should().Be(6);

    managerTask.IsResponsibleManager
        .Should().BeTrue();

    managerTask.IsAssignedStaff
        .Should().BeFalse();

    // ========================================
    // CT-04.2
    // The currently assigned Staff may read
    // the same canonical stocking assignment.
    // ========================================

    fixture.UseActor(fixture.StaffA);

    var staffDetails =
        await fixture.Service.GetStockingDetailsAsync(
            lot.Id);

    staffDetails.Success.Should().BeTrue();

    staffDetails.Data.Should().NotBeNull();

    staffDetails.Data!
        .IsAssignedStaff.Should().BeTrue();

    staffDetails.Data
        .IsResponsibleManager.Should().BeFalse();

    staffDetails.Data.Assignment.Id
        .Should().Be(assignmentId);

    staffDetails.Data.Assignment.TargetQuantity
        .Should().Be(6);

    var staffTasks =
        await fixture.Service.GetStockingTasksAsync();

    staffTasks.Success.Should().BeTrue();

    staffTasks.Data.Should().NotBeNull();

    var staffTask =
        staffTasks.Data!
            .Should().ContainSingle()
            .Subject;

    staffTask.AssignmentId.Should().Be(
        assignmentId);

    staffTask.IsAssignedStaff
        .Should().BeTrue();

    staffTask.IsResponsibleManager
        .Should().BeFalse();

    // ========================================
    // CT-04.3 / CT-04.4 / CT-04.5
    // Unrelated actors must not receive
    // stocking details or task list entries.
    // ========================================

    var unrelatedActors = new[]
    {
        fixture.OtherManager,
        fixture.StaffB,
        fixture.StaffC
    };

    foreach (var actor in unrelatedActors)
    {
        fixture.UseActor(actor);

        var denied =
            await Assert.ThrowsAsync<AppException>(
                () =>
                    fixture.Service
                        .GetStockingDetailsAsync(
                            lot.Id));

        denied.StatusCode.Should().Be(
            403,
            "actor {0} is not responsible for this task",
            actor.Id);

        var tasks =
            await fixture.Service
                .GetStockingTasksAsync();

        tasks.Success.Should().BeTrue();

        tasks.Data.Should().NotBeNull();

        tasks.Data!.Should().BeEmpty(
            "unrelated actors must not see the task");
    }

    // ========================================
    // CT-04.6
    // Farm Administrator ownership alone
    // does not grant access to stocking tasks.
    // ========================================

    fixture.UseActor(
        fixture.Administrator);

    var administratorDetailDenied =
        await Assert.ThrowsAsync<AppException>(
            () => fixture.Service
                .GetStockingDetailsAsync(lot.Id));

    administratorDetailDenied.StatusCode
        .Should().Be(403);

    var administratorListDenied =
        await Assert.ThrowsAsync<AppException>(
            () => fixture.Service
                .GetStockingTasksAsync());

    administratorListDenied.StatusCode
        .Should().Be(403);

    // ========================================
    // CT-04.7
    // Assigned-state reads must not mutate
    // domain entities, timestamps or versions.
    // ========================================

    lot.ConcurrencyVersion
        .Should().Be(originalLotVersion);

    lot.UpdatedAt
        .Should().Be(originalLotUpdatedAt);

    assignment.ConcurrencyVersion
        .Should().Be(originalAssignmentVersion);

    assignment.UpdatedAt
        .Should().Be(originalAssignmentUpdatedAt);

    assignment.AssignedAt
        .Should().Be(originalAssignedAt);

    assignment.StartedAt.Should().BeNull();

    lot.StockedAt.Should().BeNull();

    fixture.SaveCount.Should().Be(1);

    fixture.AuditLogs.Should().ContainSingle();

    // ========================================
    // CT-04.8
    // Insufficient capacity must not prevent
    // authorized read operations.
    // ========================================

    var areaBoxes =
        fixture.GetAreaBoxes(
            fixture.AreaA.Id);

    areaBoxes.Should().HaveCount(6);

    foreach (var box in areaBoxes)
    {
        box.Status = "Occupied";

        box.IsOccupied = true;
    }

    // Area A now has zero available boxes.
    // The existing assignment remains readable.
    foreach (var actor in new[]
    {
        fixture.ResponsibleManager,
        fixture.StaffA
    })
    {
        fixture.UseActor(actor);

        var details =
            await fixture.Service
                .GetStockingDetailsAsync(
                    lot.Id);

        details.Success.Should().BeTrue();

        details.Data!.Assignment.Id
            .Should().Be(assignmentId);

        var tasks =
            await fixture.Service
                .GetStockingTasksAsync();

        tasks.Success.Should().BeTrue();

        tasks.Data!
            .Should().ContainSingle()
            .Which.AssignmentId
            .Should().Be(assignmentId);
    }

    fixture.SaveCount.Should().Be(1);

    fixture.AuditLogs.Should().ContainSingle();

    lot.ConcurrencyVersion
        .Should().Be(originalLotVersion);

    assignment.ConcurrencyVersion
        .Should().Be(originalAssignmentVersion);

    // The entire target must fit before stocking can start.
    foreach (var box in areaBoxes)
    {
        box.Status = "Empty";
        box.IsOccupied = false;
    }

    // ========================================
    // CT-04.9
    // Establish a real InProgress assignment
    // through the production application service.
    // ========================================

    fixture.UseActor(fixture.StaffA);

    var startResponse =
        await fixture.Service.StartStockingAsync(
            lot.Id,
            fixture.CreateStartRequest());

    startResponse.Success.Should().BeTrue();

    startResponse.Data.Should().NotBeNull();

    startResponse.Data!.Changed
        .Should().BeTrue();

    startResponse.Data.Capacity.AvailableBoxCount.Should().Be(6);
    startResponse.Data.Capacity.ShortageQuantity.Should().Be(0);

    assignment.Status.Should().Be(
        CrabLotStockingAssignmentStatus.InProgress);

    assignment.StartedAt.Should().NotBeNull();

    lot.StockedAt.Should().Be(
        assignment.StartedAt);

    lot.Status.Should().Be(
        CrabLotStatuses.Allocating);

    lot.ClosedAt.Should().BeNull();

    fixture.SaveCount.Should().Be(2);

    fixture.AuditLogs.Should().HaveCount(2);

    var startedLotVersion =
        lot.ConcurrencyVersion;

    var startedAssignmentVersion =
        assignment.ConcurrencyVersion;

    var startedLotUpdatedAt =
        lot.UpdatedAt;

    var startedAssignmentUpdatedAt =
        assignment.UpdatedAt;

    var actualStartedAt =
        assignment.StartedAt;

    var actualStockedAt =
        lot.StockedAt;

    // Capacity may change after stocking starts.
    // Read operations must still remain available.
    foreach (var box in areaBoxes)
    {
        box.Status = "Occupied";

        box.IsOccupied = true;
    }

    // ========================================
    // CT-04.10
    // Authorized reads must support InProgress
    // assignments without pre-start validation.
    // ========================================

    foreach (var actor in new[]
    {
        fixture.ResponsibleManager,
        fixture.StaffA
    })
    {
        fixture.UseActor(actor);

        var details =
            await fixture.Service
                .GetStockingDetailsAsync(
                    lot.Id);

        details.Success.Should().BeTrue();

        details.Data.Should().NotBeNull();

        var detail = details.Data!;

        detail.CrabLotId.Should().Be(lot.Id);

        detail.LotStatus.Should().Be(
            CrabLotStatuses.Allocating);

        detail.Assignment.Id.Should().Be(
            assignmentId);

        detail.Assignment.Status
            .Should().Be("InProgress");

        detail.StockedAt.Should().Be(
            actualStockedAt);

        detail.Assignment.StartedAt
            .Should().Be(actualStartedAt);

        detail.LotConcurrencyVersion
            .Should().Be(startedLotVersion);

        detail.Assignment.ConcurrencyVersion
            .Should().Be(startedAssignmentVersion);

        detail.IsResponsibleManager
            .Should().Be(
                actor.Id ==
                fixture.ResponsibleManager.Id);

        detail.IsAssignedStaff
            .Should().Be(
                actor.Id == fixture.StaffA.Id);

        var tasks =
            await fixture.Service
                .GetStockingTasksAsync();

        tasks.Success.Should().BeTrue();

        tasks.Data.Should().NotBeNull();

        var task =
            tasks.Data!
                .Should().ContainSingle()
                .Subject;

        task.AssignmentId.Should().Be(
            assignmentId);

        task.AssignmentStatus
            .Should().Be("InProgress");

        task.StockedAt.Should().Be(
            actualStockedAt);

        task.StartedAt.Should().Be(
            actualStartedAt);

        task.LotConcurrencyVersion
            .Should().Be(startedLotVersion);

        task.AssignmentConcurrencyVersion
            .Should().Be(startedAssignmentVersion);
    }

    fixture.SaveCount.Should().Be(2);

    fixture.AuditLogs.Should().HaveCount(2);

    // ========================================
    // CT-04.11
    // Simulate a committed employee membership
    // change after the stocking task has started.
    //
    // This deliberately changes Staff membership,
    // not the historical stocking assignment.
    // ========================================

    var staffMembership =
        fixture.StaffMemberships.Single(
            item =>
                item.StaffUserId ==
                fixture.StaffA.Id);

    staffMembership.Reassign(
        fixture.AreaB.Id,
        fixture.ResponsibleManager.Id,
        fixture.Administrator.Id,
        DateTime.UtcNow);

    fixture.UseActor(fixture.StaffA);

    var movedStaffDenied =
        await Assert.ThrowsAsync<AppException>(
            () => fixture.Service
                .GetStockingDetailsAsync(
                    lot.Id));

    movedStaffDenied.StatusCode
        .Should().Be(403);

    // The Staff still exists as the historical
    // task assignee but no longer satisfies
    // the task's current area authorization.
    var movedStaffTasks =
        await fixture.Service
            .GetStockingTasksAsync();

    movedStaffTasks.Success.Should().BeTrue();

    movedStaffTasks.Data.Should().NotBeNull();

    movedStaffTasks.Data!
        .Should().BeEmpty();

    assignment.AssignedStaffUserId
        .Should().Be(fixture.StaffA.Id);

    assignment.FarmingAreaId
        .Should().Be(fixture.AreaA.Id);

    assignment.Status.Should().Be(
        CrabLotStockingAssignmentStatus.InProgress);

    // Staff B does not inherit the task merely
    // because Staff A changed area membership.
    fixture.UseActor(fixture.StaffB);

    var unassignedReplacementDenied =
        await Assert.ThrowsAsync<AppException>(
            () => fixture.Service
                .GetStockingDetailsAsync(
                    lot.Id));

    unassignedReplacementDenied.StatusCode
        .Should().Be(403);

    var unassignedReplacementTasks =
        await fixture.Service
            .GetStockingTasksAsync();

    unassignedReplacementTasks.Success
        .Should().BeTrue();

    unassignedReplacementTasks.Data!
        .Should().BeEmpty();

    // ========================================
    // CT-04.12
    // The responsible Manager retains task
    // visibility for operational supervision.
    // ========================================

    fixture.UseActor(
        fixture.ResponsibleManager);

    var managerDetailsAfterMembershipChange =
        await fixture.Service
            .GetStockingDetailsAsync(
                lot.Id);

    managerDetailsAfterMembershipChange
        .Success.Should().BeTrue();

    managerDetailsAfterMembershipChange
        .Data!.IsResponsibleManager
        .Should().BeTrue();

    managerDetailsAfterMembershipChange
        .Data.Assignment.Id
        .Should().Be(assignmentId);

    managerDetailsAfterMembershipChange
        .Data.Assignment.AssignedStaffUserId
        .Should().Be(fixture.StaffA.Id);

    var managerTasksAfterMembershipChange =
        await fixture.Service
            .GetStockingTasksAsync();

    managerTasksAfterMembershipChange
        .Success.Should().BeTrue();

    managerTasksAfterMembershipChange
        .Data!
        .Should().ContainSingle()
        .Which.AssignmentId
        .Should().Be(assignmentId);

    // ========================================
    // CT-04.13
    // Final read-only state integrity.
    // ========================================

    lot.ConcurrencyVersion
        .Should().Be(startedLotVersion);

    lot.UpdatedAt
        .Should().Be(startedLotUpdatedAt);

    lot.StockedAt
        .Should().Be(actualStockedAt);

    lot.ClosedAt.Should().BeNull();

    lot.Status.Should().Be(
        CrabLotStatuses.Allocating);

    assignment.ConcurrencyVersion
        .Should().Be(startedAssignmentVersion);

    assignment.UpdatedAt
        .Should().Be(startedAssignmentUpdatedAt);

    assignment.AssignedAt
        .Should().Be(originalAssignedAt);

    assignment.StartedAt
        .Should().Be(actualStartedAt);

    assignment.Status.Should().Be(
        CrabLotStockingAssignmentStatus.InProgress);

    assignment.InspectionReportId
        .Should().Be(fixture.AcceptedReport.Id);

    assignment.TargetQuantity
        .Should().Be(6);

    fixture.StockingAssignments
        .Should().ContainSingle()
        .Which.Should().BeSameAs(assignment);

    fixture.Crabs.Should().BeEmpty();

    fixture.Allocations.Should().BeEmpty();

    // Read operations must not modify
    // occupied physical boxes.
    areaBoxes.Should().OnlyContain(
        box =>
            box.IsOccupied &&
            box.Status == "Occupied");

    // Only initial assignment and actual start
    // may produce persistence or audit mutations.
    fixture.SaveCount.Should().Be(2);

    fixture.AuditLogs.Should().HaveCount(2);

    fixture.AuditLogs.Count(
        log =>
            log.Action ==
            "AssignCrabLotStocking")
        .Should().Be(1);

    fixture.AuditLogs.Count(
        log =>
            log.Action ==
            "StartCrabLotStocking")
        .Should().Be(1);

    fixture.UnitOfWork.Verify(
        x => x.CrabLotStockingAssignments.AddAsync(
            It.IsAny<CrabLotStockingAssignment>(),
            It.IsAny<CancellationToken>()),
        Times.Once);

    fixture.UnitOfWork.Verify(
        x => x.CrabLotStockingAssignments.Update(
            It.IsAny<CrabLotStockingAssignment>()),
        Times.Once);

    fixture.UnitOfWork.Verify(
        x => x.CrabLots.Update(
            It.IsAny<CrabLot>()),
        Times.Exactly(2));

    fixture.UnitOfWork.Verify(
        x => x.FarmStaffAssignments.Update(
            It.IsAny<FarmStaffAssignment>()),
        Times.Never);

    fixture.UnitOfWork.Verify(
        x => x.Boxes.Update(
            It.IsAny<Box>()),
        Times.Never);

    fixture.UnitOfWork.Verify(
        x => x.SaveChangesAsync(
            It.IsAny<CancellationToken>()),
        Times.Exactly(2));
}




[Fact]
public async Task
    CT07_01_Registration_EnforcesAssignedStaffAndLegacyProtection()
{
    var fixture = new Fixture();

    await fixture.AssignToStaffAAsync();

    fixture.UseActor(fixture.StaffA);

    // Registration before StartStocking must be rejected.
    var beforeStart = await Assert.ThrowsAsync<AppException>(
        () => fixture.Service.RegisterCrabsAsync(
            fixture.Lot.Id,
            fixture.CreateRegistrationRequest()));

    beforeStart.StatusCode.Should().Be(409);

    var start = await fixture.Service.StartStockingAsync(
        fixture.Lot.Id,
        fixture.CreateStartRequest());

    start.Success.Should().BeTrue();

    var saveCount = fixture.SaveCount;
    var lotVersion = fixture.Lot.ConcurrencyVersion;

    var assignmentVersion = fixture.StockingAssignments
        .Single().ConcurrencyVersion;

    // Reject managers and unassigned Staff.
    foreach (var actor in new[]
    {
        fixture.Administrator,
        fixture.ResponsibleManager,
        fixture.OtherManager,
        fixture.StaffB,
        fixture.StaffC
    })
    {
        fixture.UseActor(actor);

        var denied = await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.RegisterCrabsAsync(
                fixture.Lot.Id,
                fixture.CreateRegistrationRequest()));

        denied.StatusCode.Should().Be(403);
    }

    fixture.UseActor(fixture.StaffA);

    // Reject registration through the legacy pathway.
    var legacy = await Assert.ThrowsAsync<AppException>(
        () => CrabLotRegistrationGuard.EnsureCanRegisterAsync(
            fixture.UnitOfWork.Object,
            fixture.Lot.Id,
            1,
            CancellationToken.None));

    legacy.StatusCode.Should().Be(409);

    var remaining =
        await CrabLotRegistrationGuard.RemainingCapacityAsync(
            fixture.UnitOfWork.Object,
            fixture.Lot,
            CancellationToken.None);

    remaining.Should().Be(0);

    // Reject stale client state.
    var staleRequest = fixture.CreateRegistrationRequest();

    staleRequest.ExpectedLotVersion = lotVersion - 1;

    var stale = await Assert.ThrowsAsync<AppException>(
        () => fixture.Service.RegisterCrabsAsync(
            fixture.Lot.Id,
            staleRequest));

    stale.StatusCode.Should().Be(409);

    fixture.Crabs.Should().BeEmpty();
    fixture.QrCodes.Should().BeEmpty();
    fixture.Allocations.Should().BeEmpty();

    fixture.SaveCount.Should().Be(saveCount);

    fixture.Lot.ConcurrencyVersion
        .Should().Be(lotVersion);

    fixture.StockingAssignments.Single()
        .ConcurrencyVersion.Should().Be(assignmentVersion);
}

[Fact]
public async Task Registration_RejectsMissingOrExcessImages()
{
    var fixture = new Fixture();
    await fixture.StartRegistrationAsync();
    foreach (var count in new[] { 0, 6 })
    {
        var request = fixture.CreateRegistrationRequest();
        request.Items[0].ImageUrls = Enumerable.Range(0, count)
            .Select(_ => $"/api/media/{Guid.NewGuid():D}/content").ToList();
        var error = await Assert.ThrowsAsync<AppException>(() =>
            fixture.Service.RegisterCrabsAsync(fixture.Lot.Id, request));
        error.StatusCode.Should().Be(400);
    }
    fixture.Crabs.Should().BeEmpty();
}

[Theory]
[InlineData(null, null)]
[InlineData(" ", null)]
[InlineData("Không rõ", null)]
[InlineData("Bị thương", null)]
[InlineData("Bị thương", "   ")]
public async Task Registration_RejectsInvalidInitialConditionOrMissingInjuryNotes(
    string? condition, string? notes)
{
    var fixture = new Fixture();
    await fixture.StartRegistrationAsync();
    var request = fixture.CreateRegistrationRequest();
    request.Items[0].InitialCondition = condition;
    request.Items[0].Notes = notes;

    var error = await Assert.ThrowsAsync<AppException>(() =>
        fixture.Service.RegisterCrabsAsync(fixture.Lot.Id, request));

    error.StatusCode.Should().Be(400);
    fixture.Crabs.Should().BeEmpty();
}

[Fact]
public async Task Registration_RejectsOutOfRangeMeasurements()
{
    var fixture = new Fixture();
    await fixture.StartRegistrationAsync();
    foreach (var field in new[] { "weight", "negativeWeight", "zeroWeight", "width", "length" })
    {
        var request = fixture.CreateRegistrationRequest();
        var item = request.Items[0];
        if (field == "weight") item.WeightGram = 1000.01m;
        if (field == "negativeWeight") item.WeightGram = -1m;
        if (field == "zeroWeight") item.WeightGram = 0m;
        if (field == "width") item.CarapaceWidthMm = 500.01m;
        if (field == "length") item.CarapaceLengthMm = 500.01m;
        var error = await Assert.ThrowsAsync<AppException>(() =>
            fixture.Service.RegisterCrabsAsync(fixture.Lot.Id, request));
        error.StatusCode.Should().Be(400);
    }
    fixture.Crabs.Should().BeEmpty();
}

[Fact]
public async Task
    CT07_02_Registration_PersistsIdentitiesAllocationsAndProgress()
{
    var fixture = new Fixture();

    await fixture.StartRegistrationAsync();

    var stockedAt = fixture.Lot.StockedAt;
    var lotVersion = fixture.Lot.ConcurrencyVersion;

    var assignmentVersion = fixture.StockingAssignments
        .Single().ConcurrencyVersion;

    var saveCount = fixture.SaveCount;

    var manualBox = fixture.GetAreaBoxes(
        fixture.AreaA.Id).First();

    // Register one crab manually.
    var single = await fixture.Service.RegisterCrabsAsync(
        fixture.Lot.Id,
        fixture.CreateRegistrationRequest(
            1,
            "Manual",
            manualBox.Id));

    single.Success.Should().BeTrue();

    single.Data!.RegisteredQuantity.Should().Be(1);
    single.Data.RemainingQuantity.Should().Be(5);

    single.Data.Crabs.Single().BoxId
        .Should().Be(manualBox.Id);

    var partialDetails = await fixture.Service.GetStockingDetailsAsync(fixture.Lot.Id);
    partialDetails.Data!.RegistrationCompletedAt.Should().BeNull();

    // Register the remaining five crabs automatically.
    var batch = await fixture.Service.RegisterCrabsAsync(
        fixture.Lot.Id,
        fixture.CreateRegistrationRequest(5));

    batch.Success.Should().BeTrue();

    var result = batch.Data!;

    result.TargetQuantity.Should().Be(6);
    result.RegisteredQuantity.Should().Be(6);
    result.RemainingQuantity.Should().Be(0);
    result.RegisteredInOperation.Should().Be(5);

    fixture.Crabs.Should().HaveCount(6);
    var completedDetails = await fixture.Service.GetStockingDetailsAsync(fixture.Lot.Id);
    completedDetails.Data!.RegistrationCompletedAt
        .Should().Be(fixture.Crabs.Max(crab => crab.StockedAt));
    fixture.QrCodes.Should().HaveCount(6);
    fixture.Allocations.Should().HaveCount(6);

    fixture.BoxHistories.Should().HaveCount(6);
    fixture.CrabHistories.Should().HaveCount(6);
    fixture.WeightHistories.Should().HaveCount(6);

    fixture.Crabs.Select(crab => crab.Code)
        .Should().OnlyHaveUniqueItems();

    fixture.Crabs.Select(crab => crab.QrCode)
        .Should().OnlyHaveUniqueItems();

    fixture.Crabs.Select(crab => crab.BoxId)
        .Should().OnlyHaveUniqueItems();

    foreach (var crab in fixture.Crabs)
    {
        crab.CrabLotId.Should().Be(fixture.Lot.Id);

        crab.Status.Should().Be(CrabStatus.Alive);

        crab.InitialWeightGram.Should().Be(120m);
        crab.CarapaceWidthMm.Should().Be(85m);
        crab.CarapaceLengthMm.Should().Be(65m);

        var qr = fixture.QrCodes.Single(
            item => item.CrabId == crab.Id);

        qr.Code.Should().Be($"QR-{crab.Code}");
        qr.Code.Should().Be(crab.QrCode);
        qr.BoxId.Should().Be(crab.BoxId);
        qr.IsActive.Should().BeTrue();

        crab.BoxId.Should().NotBeNull();
        crab.PlannedStockingBoxId.Should().BeNull();
        var box = fixture.Boxes.Single(item => item.Id == crab.BoxId);
        box.IsOccupied.Should().BeTrue();
        var allocation = fixture.Allocations.Single(item => item.CrabId == crab.Id);
        allocation.BoxId.Should().Be(box.Id);
        crab.InitialBoxAllocationId.Should().NotBeNull();
        allocation.Id.Should().Be(crab.InitialBoxAllocationId!.Value);

    }

    fixture.GetAreaBoxes(fixture.AreaB.Id)
        .Should().OnlyContain(box => !box.IsOccupied);

    // Registration must preserve workflow state.
    fixture.Lot.StockedAt.Should().Be(stockedAt);
    fixture.Lot.ClosedAt.Should().BeNull();

    fixture.Lot.Status.Should().Be(
        CrabLotStatuses.Allocating);

    fixture.StockingAssignments.Single().Status.Should().Be(
        CrabLotStockingAssignmentStatus.InProgress);

    // Advance versions once per successful request.
    fixture.Lot.ConcurrencyVersion
        .Should().Be(lotVersion + 2u);

    fixture.StockingAssignments.Single().ConcurrencyVersion
        .Should().Be(assignmentVersion + 2L);

    fixture.SaveCount.Should().Be(saveCount + 2);

    // Reject registration beyond the accepted actual target.
    var exceeded = await Assert.ThrowsAsync<AppException>(
        () => fixture.Service.RegisterCrabsAsync(
            fixture.Lot.Id,
            fixture.CreateRegistrationRequest()));

    exceeded.StatusCode.Should().Be(409);

    fixture.Crabs.Should().HaveCount(6);
    fixture.SaveCount.Should().Be(saveCount + 2);
}


[Fact]
public async Task
    CT07_03_Registration_RejectsInvalidBoxesWithoutMutation()
{
    var fixture = new Fixture();

    await fixture.StartRegistrationAsync();

    var areaBoxes = fixture.GetAreaBoxes(
        fixture.AreaA.Id);

    var wrongAreaBox = fixture.GetAreaBoxes(
        fixture.AreaB.Id).First();

    var saveCount = fixture.SaveCount;
    var lotVersion = fixture.Lot.ConcurrencyVersion;

    var assignmentVersion = fixture.StockingAssignments
        .Single().ConcurrencyVersion;

    async Task RejectAsync(
        RegisterCrabLotCrabsRequest request,
        int expectedStatus)
    {
        var exception = await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.RegisterCrabsAsync(
                fixture.Lot.Id,
                request));

        exception.StatusCode.Should().Be(expectedStatus);

        fixture.Crabs.Should().BeEmpty();
        fixture.QrCodes.Should().BeEmpty();
        fixture.Allocations.Should().BeEmpty();

        fixture.BoxHistories.Should().BeEmpty();
        fixture.CrabHistories.Should().BeEmpty();
        fixture.WeightHistories.Should().BeEmpty();

        fixture.SaveCount.Should().Be(saveCount);

        fixture.Lot.ConcurrencyVersion
            .Should().Be(lotVersion);

        fixture.StockingAssignments.Single()
            .ConcurrencyVersion.Should().Be(assignmentVersion);
    }

    // Missing manual box.
    await RejectAsync(
        fixture.CreateRegistrationRequest(1, "Manual"),
        400);

    // Duplicate box identifiers.
    await RejectAsync(
        fixture.CreateRegistrationRequest(
            2, "Manual",
            areaBoxes[0].Id,
            areaBoxes[0].Id),
        400);

    // One invalid box rejects the complete batch.
    await RejectAsync(
        fixture.CreateRegistrationRequest(
            2, "Manual",
            areaBoxes[0].Id,
            wrongAreaBox.Id),
        409);

    // Occupied box.
    areaBoxes[0].IsOccupied = true;

    await RejectAsync(
        fixture.CreateRegistrationRequest(
            1, "Manual", areaBoxes[0].Id),
        409);

    // Automatic allocation cannot fall back to AreaB.
    await RejectAsync(
        fixture.CreateRegistrationRequest(6),
        409);

    areaBoxes[0].IsOccupied = false;

    // Invalid initial measurements.
    var invalidMeasurement =
        fixture.CreateRegistrationRequest();

    invalidMeasurement.Items[0].WeightGram = 0;

    await RejectAsync(invalidMeasurement, 400);

    // Wrong execution row.
    var wrongRow = fixture.CreateRegistrationRequest();

    wrongRow.FarmingRowId = wrongAreaBox.FarmingRowId;

    await RejectAsync(wrongRow, 403);
}


    [Fact]
    public async Task StockingTeam_SharedTargetAndRevocation()
    {
        var notifications = new Mock<INotificationService>();
        var f = new Fixture(notifications.Object);
        f.MoveStaffBToAreaA();
        f.UseActor(f.ResponsibleManager);
        var request = f.CreateAssignRequest(f.StaffA, f.AreaA);
        request.StaffUserIds = [f.StaffA.Id, f.StaffB.Id];
        await f.Service.AssignStockingAsync(f.Lot.Id, request);
        var assignment = f.StockingAssignments.Single();
        assignment.HasActiveStaff(f.StaffA.Id).Should().BeTrue();
        assignment.HasActiveStaff(f.StaffB.Id).Should().BeTrue();
        f.UseActor(f.StaffB);
        await f.Service.StartStockingAsync(f.Lot.Id, f.CreateStartRequest());
        notifications.Verify(service => service.NotifyAsync(
            NotificationTypeCodes.CrabLotStockingStarted,
            It.IsAny<string>(),
            null,
            f.AreaA.Id,
            null,
            It.Is<IReadOnlyDictionary<string, string?>>(tokens =>
                tokens["targetType"] == "crab_lot_stocking_assignment" &&
                tokens["targetId"] == assignment.Id.ToString()),
            CancellationToken.None,
            It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(f.StaffA.Id))),
            Times.Once);
        var registration = f.CreateRegistrationRequest();
        f.SetLastImageOwner(f.StaffB.Id);
        await f.Service.RegisterCrabsAsync(f.Lot.Id, registration);
        notifications.Verify(service => service.NotifyAsync(
            NotificationTypeCodes.CrabLotStockingProgressUpdated,
            It.IsAny<string>(), null, f.AreaA.Id, null,
            It.Is<IReadOnlyDictionary<string, string?>>(tokens =>
                tokens["targetType"] == "crab_lot_stocking_assignment" &&
                tokens["targetId"] == assignment.Id.ToString()),
            CancellationToken.None,
            It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(f.StaffA.Id))),
            Times.Once);
        f.UseActor(f.ResponsibleManager);
        await f.Service.UpdateStockingTeamAsync(f.Lot.Id, new UpdateStockingTeamRequest
        {
            FarmingAreaId = f.AreaA.Id, StaffUserIds = [f.StaffA.Id],
            ExpectedLotVersion = f.Lot.ConcurrencyVersion,
            ExpectedAssignmentVersion = assignment.ConcurrencyVersion
        });
        assignment.HasActiveStaff(f.StaffB.Id).Should().BeFalse();
        f.UseActor(f.StaffB);
        var denied = await Assert.ThrowsAsync<AppException>(() =>
            f.Service.RegisterCrabsAsync(f.Lot.Id, f.CreateRegistrationRequest()));
        denied.StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task ManagerCanExecuteOnlyOwnAssignedAreaAndConfirmShortfall()
    {
        var f = new Fixture();
        f.UseActor(f.ResponsibleManager);
        f.SelectStockingArea(f.AreaA.Id);
        await f.Service.AssignStockingAsync(f.Lot.Id,
            f.CreateAssignRequest(f.ResponsibleManager, f.AreaA));

        f.SelectStockingArea(f.AreaB.Id);
        var denied = await Assert.ThrowsAsync<AppException>(() =>
            f.Service.StartStockingAsync(f.Lot.Id, f.CreateStartRequest()));
        denied.StatusCode.Should().Be(403);

        f.SelectStockingArea(f.AreaA.Id);
        var started = await f.Service.StartStockingAsync(f.Lot.Id, f.CreateStartRequest());
        started.Success.Should().BeTrue();
        var request = f.CreateRegistrationRequest();
        f.SetLastImageOwner(f.ResponsibleManager.Id);
        var registered = await f.Service.RegisterCrabsAsync(f.Lot.Id, request);
        registered.Success.Should().BeTrue();
        var assignment = f.StockingAssignments.Single();

        await f.Service.ReportStockingShortfallAsync(f.Lot.Id, assignment.TargetQuantity - 1, "Cua chet", default,
            f.Lot.ConcurrencyVersion, assignment.ConcurrencyVersion);
        var pending = await f.Service.GetStockingShortfallsAsync(f.Lot.Id, f.AreaA.Id, default);
        pending.Data.Should().BeEmpty();
        var history = await f.Service.GetStockingShortfallHistoryAsync(f.Lot.Id, f.AreaA.Id, default);
        history.Data.Should().ContainSingle().Which.TargetQuantity.Should().Be(1);

        await f.Service.CompleteStockingAreaAsync(f.Lot.Id, f.Lot.ConcurrencyVersion,
            assignment.ConcurrencyVersion);
        assignment.Status.Should().Be(CrabLotStockingAssignmentStatus.Completed);
        f.Lot.Status.Should().Be(CrabLotStatuses.Completed);
    }

    [Theory]
    [InlineData(9, false, false)]
    [InlineData(11, false, true)]
    [InlineData(11, true, false)]
    public async Task ManagerTakeoverRequiresTenMinutesAndUnstartedArea(
        int elapsedMinutes, bool started, bool allowed)
    {
        var f = new Fixture();
        await f.AssignToStaffAAsync();
        var assignment = f.StockingAssignments.Single();
        assignment.CreatedAt = DateTime.UtcNow.AddMinutes(-20);
        typeof(CrabLotStockingAssignment).GetProperty(nameof(assignment.AssignedAt))!
            .SetValue(assignment, DateTime.UtcNow.AddMinutes(-elapsedMinutes));
        if (started)
        {
            f.UseActor(f.StaffA);
            await f.Service.StartStockingAsync(f.Lot.Id, f.CreateStartRequest());
        }

        f.UseActor(f.ResponsibleManager);
        var request = new UpdateStockingTeamRequest
        {
            FarmingAreaId = f.AreaA.Id,
            StaffUserIds = [f.ResponsibleManager.Id],
            ExpectedLotVersion = f.Lot.ConcurrencyVersion,
            ExpectedAssignmentVersion = assignment.ConcurrencyVersion
        };
        if (allowed)
        {
            await f.Service.UpdateStockingTeamAsync(f.Lot.Id, request);
            assignment.HasActiveStaff(f.ResponsibleManager.Id).Should().BeTrue();
            assignment.HasActiveStaff(f.StaffA.Id).Should().BeFalse();
        }
        else
        {
            var denied = await Assert.ThrowsAsync<AppException>(() =>
                f.Service.UpdateStockingTeamAsync(f.Lot.Id, request));
            denied.StatusCode.Should().Be(409);
            assignment.HasActiveStaff(f.StaffA.Id).Should().BeTrue();
        }
    }

    private sealed class Fixture
    {

        public async Task StartRegistrationAsync()
        {
            await AssignToStaffAAsync();

            UseActor(StaffA);

            var response = await Service.StartStockingAsync(
                Lot.Id,
                CreateStartRequest());

            response.Success.Should().BeTrue();
        }

        private readonly List<MediaAsset> _registrationImages = new();

        public RegisterCrabLotCrabsRequest CreateRegistrationRequest(
            int quantity = 1,
            string mode = "Automatic",
            params Guid[] boxIds)
        {
            return new RegisterCrabLotCrabsRequest
            {
                ExpectedLotVersion = Lot.ConcurrencyVersion,

                ExpectedAssignmentVersion =
                    StockingAssignments.Single().ConcurrencyVersion,

                AllocationMode = mode,

                Items = Enumerable.Range(0, quantity)
                    .Select(index => new CrabLotRegistrationItem
                    {
                        ImageUrls = new List<string> { CreateRegistrationImage() },
                        BoxId = index < boxIds.Length
                            ? boxIds[index]
                            : null,

                        WeightGram = 120m,
                        CarapaceWidthMm = 85m,
                        CarapaceLengthMm = 65m,
                        Gender = "Male", InitialCondition = "Khỏe"
                    })
                    .ToList()
            };
        }

        private string CreateRegistrationImage()
        {
            var asset = new MediaAsset { Id = Guid.NewGuid(), Category = "image",
                RelatedEntityType = "crab-pending", UploadedBy = StaffA.Id };
            _registrationImages.Add(asset);
            return $"/api/media/{asset.Id:D}/content";
        }
        private readonly Mock<ICurrentUserService>
            _currentUser = new();

        public Mock<IUnitOfWork> UnitOfWork { get; } =
            new();

        public CrabLotStockingService Service { get; }

        public AppUser Administrator { get; }

        public AppUser ResponsibleManager { get; }

        public AppUser OtherManager { get; }

        public AppUser StaffA { get; }

        public AppUser StaffB { get; }

        public AppUser StaffC { get; }

        public FarmingArea AreaA { get; }

        public FarmingArea AreaB { get; }

        public CrabLot Lot { get; }

        public CrabLotInspectionAssignment
            InspectionAssignment { get; }

        public CrabLotInspectionReport
            AcceptedReport { get; }

        public List<CrabLotInspectionAssignment>
            InspectionAssignments { get; } = new();

        public List<CrabLotInspectionReport>
            InspectionReports { get; } = new();

        public List<CrabLotStockingAssignment>
            StockingAssignments { get; } = new();

        public List<FarmingRow> Rows { get; } = new();

        public List<Box> Boxes { get; } = new();

        public List<Crab> Crabs { get; } = new();

        public List<CrabBoxAllocation>
            Allocations { get; } = new();

        public List<OperationLog>
            AuditLogs { get; } = new();

        public List<FarmStaffAssignment>
            StaffMemberships { get; } = new();

        public List<QrCode> QrCodes { get; } = new();

        public List<BoxStatusHistory> BoxHistories { get; } = new();

        public List<CrabStatusHistory> CrabHistories { get; } = new();

        public List<CrabWeightHistory> WeightHistories { get; } = new();

        public int SaveCount { get; private set; }

        public int TargetQuantity =>
            AcceptedReport.ActualLiveQuantity;

        public Fixture(INotificationService? notifications = null)
        {
            var inspectedAt =
                DateTime.UtcNow.AddMinutes(-10);

            Administrator =
                CreateAdministrator(Guid.NewGuid());

            ResponsibleManager =
                CreateManager(
                    Guid.NewGuid(),
                    Administrator.Id);

            OtherManager =
                CreateManager(
                    Guid.NewGuid(),
                    Administrator.Id);

            StaffA = CreateStaff();

            StaffB = CreateStaff();

            StaffC = CreateStaff();

            AreaA = CreateOwnedArea(
                Guid.NewGuid(),
                Administrator);

            AreaB = CreateOwnedArea(
                Guid.NewGuid(),
                Administrator);

            AreaA.IsActive = true;
            AreaA.Status = FarmStatus.Active;

            AreaB.IsActive = true;
            AreaB.Status = FarmStatus.Active;

            var managerMemberships =
                new List<FarmManagerAssignment>
                {
                    CreateManagerAssignment(
                        ResponsibleManager.Id,
                        AreaA.Id,
                        Administrator.Id),

                    CreateManagerAssignment(
                        ResponsibleManager.Id,
                        AreaB.Id,
                        Administrator.Id),

                    CreateManagerAssignment(
                        OtherManager.Id,
                        AreaA.Id,
                        Administrator.Id),

                    CreateManagerAssignment(
                        OtherManager.Id,
                        AreaB.Id,
                        Administrator.Id)
                };

            StaffMemberships.Add(
                CreateStaffMembership(
                    StaffA,
                    ResponsibleManager,
                    AreaA));

            StaffMemberships.Add(
                CreateStaffMembership(
                    StaffB,
                    ResponsibleManager,
                    AreaB));

            StaffMemberships.Add(
                CreateStaffMembership(
                    StaffC,
                    OtherManager,
                    AreaA));

            UnitOfWork.SetupAuthorizationGraph(
                users: new[]
                {
                    Administrator,
                    ResponsibleManager,
                    OtherManager,
                    StaffA,
                    StaffB,
                    StaffC
                },
                areas: new[]
                {
                    AreaA,
                    AreaB
                },
                managers: managerMemberships,
                staff: StaffMemberships);

            Lot = new CrabLot
            {
                Id = Guid.NewGuid(),

                LotCode = "WF06-TEST-LOT",

                Quantity = 10,

                DeadOnArrival = 1,

                Status = CrabLotStatuses.Pending,

                ImportDate =
                    inspectedAt.AddHours(-1),

                CreatedAt =
                    inspectedAt.AddHours(-1),

                StockedAt = null,

                ClosedAt = null,

                ConcurrencyVersion = 0u
            };

            // Create a canonical accepted direct inspection
            // using the production domain factories.
            //
            // The lot must remain Pending until report
            // creation has completed.
            InspectionAssignment =
                CrabLotInspectionAssignment
                    .CreateCompletedSelfInspection(
                        Lot.Id,
                        ResponsibleManager.Id,
                        inspectedAt);

            AcceptedReport =
                CrabLotInspectionReport
                    .CreateAcceptedSelfInspection(
                        Lot,
                        InspectionAssignment,
                        actualQuantity: 8,
                        actualDeadOnArrival: 2,
                        result:
                            CrabLotInspectionResult.Good,
                        inspectedAt: inspectedAt);

            InspectionAssignments.Add(
                InspectionAssignment);

            InspectionReports.Add(
                AcceptedReport);

            // Establish the already-accepted inspection
            // state expected at the beginning of STEP 06.
            Lot.Status = CrabLotStatuses.Allocating;

            Lot.UpdatedAt = inspectedAt;

            Lot.ConcurrencyVersion = 1u;

            var lots =
                new List<CrabLot> { Lot };

            var lotAreas =
                new List<CrabLotArea>
                {
                    new()
                    {
                        Id = Guid.NewGuid(),
                        CrabLotId = Lot.Id,
                        FarmingAreaId = AreaA.Id
                    },

                    new()
                    {
                        Id = Guid.NewGuid(),
                        CrabLotId = Lot.Id,
                        FarmingAreaId = AreaB.Id
                    }
                };

            CreatePhysicalBoxes(
                AreaA,
                availableCount: 6);

            CreatePhysicalBoxes(
                AreaB,
                availableCount: 8);

            UnitOfWork.Setup(x => x.CrabLots)
                .Returns(
                    CreateRepository(lots).Object);

            UnitOfWork.Setup(x => x.CrabLotAreas)
                .Returns(
                    CreateRepository(lotAreas).Object);

            UnitOfWork.Setup(
                    x => x.CrabLotInspectionAssignments)
                .Returns(
                    CreateRepository(
                        InspectionAssignments).Object);

            UnitOfWork.Setup(
                    x => x.CrabLotInspectionReports)
                .Returns(
                    CreateRepository(
                        InspectionReports).Object);

            UnitOfWork.Setup(
                    x => x.CrabLotStockingAssignments)
                .Returns(
                    CreateRepository(
                        StockingAssignments).Object);

            UnitOfWork.Setup(x => x.FarmingRows)
                .Returns(
                    CreateRepository(Rows).Object);

            UnitOfWork.Setup(x => x.Boxes)
                .Returns(
                    CreateRepository(Boxes).Object);

            UnitOfWork.Setup(x => x.Crabs)
                .Returns(
                    CreateRepository(Crabs).Object);

            UnitOfWork.Setup(x => x.MediaAssets)
                .Returns(CreateRepository(_registrationImages).Object);

            UnitOfWork.Setup(
                    x => x.CrabBoxAllocations)
                .Returns(
                    CreateRepository(
                        Allocations).Object);

            UnitOfWork.Setup(x => x.OperationLogs)
                .Returns(
                    CreateRepository(
                        AuditLogs).Object);

            UnitOfWork.Setup(
                    x => x.SaveChangesAsync(
                        It.IsAny<CancellationToken>()))
                .Callback(
                    () => SaveCount++)
                .ReturnsAsync(1);

            UnitOfWork.SetupSerializableExecution<
                ApiResponse<CrabLotStockingOperationDto>>();
            UnitOfWork.SetupSerializableExecution<ApiResponse<CrabLotStockingAssignmentDto>>();
            UnitOfWork.Setup(x => x.CrabLotStockingSummaries)
                .Returns(CreateRepository(new List<CrabLotStockingSummary>()).Object);

            UnitOfWork.SetupSerializableExecution<
                ApiResponse<CrabLotStockingDetailDto>>();

            UnitOfWork.SetupSerializableExecution<
                ApiResponse<
                    IReadOnlyList<CrabLotStockingTaskDto>>>();

            _currentUser
                .SetupGet(x => x.IsAuthenticated)
                .Returns(true);

            UseActor(ResponsibleManager);

            UnitOfWork.Setup(x => x.QrCodes)
                .Returns(CreateRepository(QrCodes).Object);

            UnitOfWork.Setup(x => x.BoxStatusHistories)
                .Returns(CreateRepository(BoxHistories).Object);

            UnitOfWork.Setup(x => x.CrabStatusHistories)
                .Returns(CreateRepository(CrabHistories).Object);

            UnitOfWork.Setup(x => x.CrabWeightHistories)
                .Returns(CreateRepository(WeightHistories).Object);

            UnitOfWork.SetupSerializableExecution<
                ApiResponse<CrabLotRegistrationResultDto>>();

            UnitOfWork.SetupSerializableExecution<ApiResponse<(CrabLotStockingService.ShortfallReport,
                Guid, Guid, string, bool)>>();
            UnitOfWork.SetupSerializableExecution<ApiResponse<(bool, Guid, Guid, string)>>();
            UnitOfWork.SetupSerializableExecution<
                ApiResponse<IReadOnlyList<CrabLotStockingService.ShortfallHistoryEntry>>>();

            Service = new CrabLotStockingService(
                UnitOfWork.Object,
                _currentUser.Object,
                notifications);
        }

        private AppUser CreateStaff()
        {
            var id = Guid.NewGuid();

            return new AppUser
            {
                Id = id,

                Username = $"wf06-staff-{id:N}",

                FullName = "WF06 Test Staff",

                Role = UserRole.FarmStaff,

                IsActive = true,

                OwningFarmAdministratorId =
                    Administrator.Id
            };
        }

        public void SetLastImageOwner(Guid id) => _registrationImages.Last().UploadedBy = id;

        public void MoveStaffBToAreaA()
        {
            StaffMemberships.RemoveAll(x => x.StaffUserId == StaffB.Id);
            StaffMemberships.Add(CreateStaffMembership(StaffB, ResponsibleManager, AreaA));
        }

        private FarmStaffAssignment
            CreateStaffMembership(
                AppUser staff,
                AppUser manager,
                FarmingArea area)
        {
            return new FarmStaffAssignment
            {
                Id = Guid.NewGuid(),

                StaffUserId = staff.Id,

                ManagerUserId = manager.Id,

                FarmingAreaId = area.Id,

                AssignedByUserId =
                    Administrator.Id
            };
        }

        private void CreatePhysicalBoxes(
            FarmingArea area,
            int availableCount)
        {
            var row = new FarmingRow
            {
                Id = Guid.NewGuid(),

                FarmingAreaId = area.Id,

                Code = $"ROW-{Guid.NewGuid():N}",

                Name = "WF06 Test Row",

                Status = FarmStatus.Active,

                IsActive = true,

                Capacity = availableCount
            };

            Rows.Add(row);

            for (var i = 0;
                i < availableCount;
                i++)
            {
                Boxes.Add(new Box
                {
                    Id = Guid.NewGuid(),

                    FarmingRowId = row.Id,

                    Code =
                        $"BOX-{Guid.NewGuid():N}",

                    Status = "Empty",

                    IsOccupied = false
                });
            }
        }

        public void SelectStockingArea(Guid areaId) =>
            _currentUser.SetupGet(x => x.StockingAreaId).Returns(areaId);

        public void UseActor(AppUser actor)
        {
            ArgumentNullException.ThrowIfNull(actor);

            _currentUser
                .SetupGet(x => x.UserId)
                .Returns(actor.Id);
        }

        public IReadOnlyList<Box> GetAreaBoxes(
            Guid areaId)
        {
            var rowIds = Rows
                .Where(row =>
                    row.FarmingAreaId == areaId)
                .Select(row => row.Id)
                .ToHashSet();

            return Boxes
                .Where(box =>
                    rowIds.Contains(
                        box.FarmingRowId))
                .ToList();
        }

        public AssignCrabLotStockingRequest
            CreateAssignRequest(
                AppUser staff,
                FarmingArea area,
                string? notes = null)
        {
            return new AssignCrabLotStockingRequest
            {
                StaffUserId = staff.Id,

                FarmingAreaId = area.Id,

                ExpectedLotVersion =
                    Lot.ConcurrencyVersion,

                Notes = notes
            };
        }

        public ReassignCrabLotStockingRequest
            CreateReassignRequest(
                AppUser staff,
                FarmingArea area,
                string? notes = null)
        {
            var assignment =
                StockingAssignments.Single();

            return new ReassignCrabLotStockingRequest
            {
                StaffUserId = staff.Id,

                FarmingAreaId = area.Id,

                ExpectedLotVersion =
                    Lot.ConcurrencyVersion,

                ExpectedAssignmentVersion =
                    assignment.ConcurrencyVersion,

                Notes = notes
            };
        }

        public StartCrabLotStockingRequest
            CreateStartRequest()
        {
            var assignment =
                StockingAssignments.Single();

            return new StartCrabLotStockingRequest
            {
                ExpectedLotVersion =
                    Lot.ConcurrencyVersion,

                ExpectedAssignmentVersion =
                    assignment.ConcurrencyVersion
            };
        }

        public async Task<CrabLotStockingAssignment>
            AssignToStaffAAsync()
        {
            UseActor(ResponsibleManager);

            var response =
                await Service.AssignStockingAsync(
                    Lot.Id,
                    CreateAssignRequest(
                        StaffA,
                        AreaA));

            response.Success.Should().BeTrue();

            response.Data.Should().NotBeNull();

            return StockingAssignments.Single();
        }
    }

    /// <summary>
    /// Reuses the existing authorization repository
    /// read configuration and adds mutable collection
    /// behavior required by workflow tests.
    ///
    /// This does not simulate transactional rollback
    /// or relational persistence.
    /// </summary>
    private static Mock<IRepository<T>>
        CreateRepository<T>(List<T> items)
        where T : BaseEntity
    {
        var repository =
            AuthorizationRepository<T>(
                () => items);

        repository.Setup(
                x => x.AddAsync(
                    It.IsAny<T>(),
                    It.IsAny<CancellationToken>()))
            .Callback<T, CancellationToken>(
                (item, _) => items.Add(item))
            .Returns(Task.CompletedTask);

        repository.Setup(
            x => x.Update(It.IsAny<T>()));

        repository.Setup(
                x => x.Remove(It.IsAny<T>()))
            .Callback<T>(
                item => items.Remove(item));

        repository.Setup(
                x => x.CountAsync(
                    It.IsAny<Expression<Func<T, bool>>?>(),
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                (
                    Expression<Func<T, bool>>? predicate,
                    CancellationToken _
                ) =>
                    predicate is null
                        ? items.Count
                        : items.Count(
                            predicate.Compile()));

        return repository;
    }
}

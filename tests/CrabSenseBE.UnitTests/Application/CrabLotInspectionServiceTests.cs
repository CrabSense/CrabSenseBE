
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using FluentAssertions;
using Moq;
using static CrabSenseBE.UnitTests.AuthorizationFixtureExtensions;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.UnitTests.Application;

public sealed class CrabLotInspectionServiceTests
{
    private readonly Mock<IUnitOfWork> _uow = new();

    private readonly Mock<ICurrentUserService> _currentUser =
        new();

    private readonly Mock<IRepository<CrabLot>> _lots;

    private readonly Mock<IRepository<CrabLotInspectionAssignment>>
        _assignments;

    private readonly Mock<IRepository<CrabLotInspectionReport>>
        _reports;

    private readonly List<CrabLotInspectionAssignment>
        _createdAssignments = new();

    private readonly List<CrabLotInspectionReport>
        _createdReports = new();

    private readonly List<CrabLotArea> _lotAreas = new();

    private readonly Guid _managerId = Guid.NewGuid();

    private readonly Guid _areaA = Guid.NewGuid();

    private readonly Guid _areaB = Guid.NewGuid();

    private readonly Guid _staffAId = Guid.NewGuid();

    private readonly Guid _staffBId = Guid.NewGuid();

    private readonly Guid _otherManagerId = Guid.NewGuid();

    private readonly Guid _otherStaffId = Guid.NewGuid();

    private readonly CrabLot _lot;

    private readonly CrabLotInspectionService _service;

    public CrabLotInspectionServiceTests()
    {
        var administrator =
            CreateAdministrator(Guid.NewGuid());

        var manager =
            CreateManager(
                _managerId,
                administrator.Id);

        var areaA =
            CreateOwnedArea(
                _areaA,
                administrator);

        var areaB =
            CreateOwnedArea(
                _areaB,
                administrator);

        _uow.SetupAuthorizationGraph(
            users: new[]
            {
                administrator,
                manager
            },
            areas: new[]
            {
                areaA,
                areaB
            },
            managers: new[]
            {
                CreateManagerAssignment(
                    _managerId,
                    _areaA,
                    administrator.Id),

                CreateManagerAssignment(
                    _managerId,
                    _areaB,
                    administrator.Id)
            },
            staff: Array.Empty<FarmStaffAssignment>());

        _currentUser.SetupGet(
                user => user.IsAuthenticated)
            .Returns(true);

        _currentUser.SetupGet(
                user => user.UserId)
            .Returns(_managerId);

        _lot = new CrabLot
        {
            Id = Guid.NewGuid(),
            LotCode = "LOT-STEP04-TEST",
            Name = "Direct inspection test lot",
            Quantity = 100,
            DeadOnArrival = 5,
            Condition = "Average",
            Status = CrabLotStatuses.Pending,
            StockedAt = null,
            ClosedAt = null,
            ConcurrencyVersion = 0u,
            ImportDate = DateTime.UtcNow
        };

        _lotAreas.Add(
            new CrabLotArea
            {
                Id = Guid.NewGuid(),
                CrabLotId = _lot.Id,
                FarmingAreaId = _areaA
            });

        _lotAreas.Add(
            new CrabLotArea
            {
                Id = Guid.NewGuid(),
                CrabLotId = _lot.Id,
                FarmingAreaId = _areaB
            });

        _lots = AuthorizationRepository(
            () => new[] { _lot });

        _assignments = AuthorizationRepository(
            () => _createdAssignments);

        _reports = AuthorizationRepository(
            () => _createdReports);

        _assignments.Setup(
                repository => repository.AddAsync(
                    It.IsAny<CrabLotInspectionAssignment>(),
                    It.IsAny<CancellationToken>()))
            .Callback<
                CrabLotInspectionAssignment,
                CancellationToken>(
                (assignment, _) =>
                    _createdAssignments.Add(assignment))
            .Returns(Task.CompletedTask);

        _reports.Setup(
                repository => repository.AddAsync(
                    It.IsAny<CrabLotInspectionReport>(),
                    It.IsAny<CancellationToken>()))
            .Callback<
                CrabLotInspectionReport,
                CancellationToken>(
                (report, _) =>
                    _createdReports.Add(report))
            .Returns(Task.CompletedTask);

        _uow.Setup(
                unit => unit.CrabLots)
            .Returns(_lots.Object);

        _uow.Setup(
                unit => unit.CrabLotAreas)
            .Returns(
                AuthorizationRepository(
                    () => _lotAreas).Object);

        _uow.Setup(
                unit => unit.CrabLotInspectionAssignments)
            .Returns(_assignments.Object);

        _uow.Setup(
                unit => unit.CrabLotInspectionReports)
            .Returns(_reports.Object);

        _uow.Setup(
                unit => unit.Crabs)
            .Returns(
                AuthorizationRepository(
                    () => Array.Empty<Crab>()).Object);

        _uow.Setup(
                unit => unit.MediaAssets)
            .Returns(
                AuthorizationRepository(
                    () => Array.Empty<MediaAsset>()).Object);

        var operationLogs =
            new Mock<IRepository<OperationLog>>();

        operationLogs.Setup(
                repository => repository.AddAsync(
                    It.IsAny<OperationLog>(),
                    It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        _uow.Setup(
                unit => unit.OperationLogs)
            .Returns(operationLogs.Object);

        _uow.Setup(
                unit => unit.SaveChangesAsync(
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        _uow.SetupSerializableExecution<
            ApiResponse<CrabLotInspectionDto>>();

        _uow.SetupSerializableExecution<
            ApiResponse<CrabLotInspectionDetailDto>>();

        _uow.SetupSerializableExecution<
            ApiResponse<IReadOnlyList<CrabLotInspectionTaskDto>>>();

        _service = new CrabLotInspectionService(
            _uow.Object,
            _currentUser.Object);
    }

    // CT-04-01
    [Fact]
    public async Task DirectInspection_Good_AcceptsReportAndTransitionsLotToAllocating()
    {
        var request =
            new CreateDirectCrabLotInspectionRequest
            {
                ActualQuantity = 110,
                ActualDeadOnArrival = 8,
                Result = "Good",
                ConditionNotes = "  Crabs are healthy.  "
            };

        var response =
            await _service.CreateDirectInspectionAsync(
                _lot.Id,
                request);

        response.Success.Should().BeTrue();

        var data = response.Data!;

        data.Should().NotBeNull();

        data.CrabLotId.Should().Be(_lot.Id);

        data.ReportStatus.Should().Be("Accepted");

        data.AssignmentStatus.Should().Be("Completed");

        data.InspectionMode.Should().Be("SelfInspection");

        data.Result.Should().Be("Good");

        data.CrabLotStatus.Should()
            .Be(CrabLotStatuses.Allocating);

        data.DeclaredQuantity.Should().Be(100);

        data.DeclaredDeadOnArrival.Should().Be(5);

        data.ActualQuantity.Should().Be(110);

        data.ActualDeadOnArrival.Should().Be(8);

        data.ActualLiveQuantity.Should().Be(102);

        data.ConditionNotes.Should()
            .Be("Crabs are healthy.");

        data.RejectionReason.Should().BeNull();

        data.EvidenceUrls.Should().BeEmpty();

        _createdAssignments.Should().ContainSingle();

        _createdReports.Should().ContainSingle();

        var assignment =
            _createdAssignments.Single();

        var report =
            _createdReports.Single();

        assignment.CrabLotId.Should().Be(_lot.Id);

        assignment.FarmingAreaId.Should().BeNull();

        assignment.AssignedByUserId.Should()
            .Be(_managerId);

        assignment.InspectorUserId.Should()
            .Be(_managerId);

        assignment.InspectionMode.Should()
            .Be(CrabLotInspectionMode.SelfInspection);

        assignment.Status.Should()
            .Be(CrabLotInspectionAssignmentStatus.Completed);

        report.InspectionAssignmentId.Should()
            .Be(assignment.Id);

        report.InspectorUserId.Should()
            .Be(_managerId);

        report.ReviewedByUserId.Should()
            .Be(_managerId);

        report.Status.Should()
            .Be(CrabLotInspectionReportStatus.Accepted);

        report.Result.Should()
            .Be(CrabLotInspectionResult.Good);

        report.RevisionNumber.Should().Be(1);

        report.DeclaredQuantity.Should().Be(100);

        report.DeclaredDeadOnArrival.Should().Be(5);

        report.ActualQuantity.Should().Be(110);

        report.ActualDeadOnArrival.Should().Be(8);

        report.ActualLiveQuantity.Should().Be(102);

        report.InspectedAt.Kind.Should()
            .Be(DateTimeKind.Utc);

        report.InspectedAt.Should()
            .Be(assignment.AssignedAt);

        report.SubmittedAt.Should()
            .Be(report.InspectedAt);

        report.ReviewedAt.Should()
            .Be(report.InspectedAt);

        data.Id.Should().Be(report.Id);

        data.InspectionAssignmentId.Should()
            .Be(assignment.Id);

        data.ResponsibleManagerId.Should()
            .Be(_managerId);

        data.InspectorUserId.Should()
            .Be(_managerId);

        // Preserve declared inbound data and independent timestamps.

        _lot.Quantity.Should().Be(100);

        _lot.DeadOnArrival.Should().Be(5);

        _lot.Condition.Should().Be("Average");

        _lot.Status.Should()
            .Be(CrabLotStatuses.Allocating);

        _lot.StockedAt.Should().BeNull();

        _lot.ClosedAt.Should().BeNull();

        _lot.ConcurrencyVersion.Should().Be(1u);

        _lot.UpdatedAt.Should().Be(report.InspectedAt);

        VerifySuccessfulPersistence();
    }

    // CT-04-02
    [Fact]
    public async Task DirectInspection_Bad_AcceptsReportAndTransitionsLotToCancelled()
    {
        var request =
            new CreateDirectCrabLotInspectionRequest
            {
                ActualQuantity = 80,
                ActualDeadOnArrival = 80,
                Result = "Bad"
            };

        var response =
            await _service.CreateDirectInspectionAsync(
                _lot.Id,
                request);

        response.Success.Should().BeTrue();

        var data = response.Data!;

        data.Should().NotBeNull();

        data.Result.Should().Be("Bad");

        data.ReportStatus.Should().Be("Accepted");

        data.AssignmentStatus.Should().Be("Completed");

        data.CrabLotStatus.Should()
            .Be(CrabLotStatuses.Cancelled);

        data.DeclaredQuantity.Should().Be(100);

        data.DeclaredDeadOnArrival.Should().Be(5);

        data.ActualQuantity.Should().Be(80);

        data.ActualDeadOnArrival.Should().Be(80);

        data.ActualLiveQuantity.Should().Be(0);

        // Optional notes and rejection reasons may be omitted.

        data.ConditionNotes.Should().BeNull();

        data.RejectionReason.Should().BeNull();

        data.EvidenceUrls.Should().BeEmpty();

        _createdAssignments.Should().ContainSingle();

        _createdReports.Should().ContainSingle();

        var assignment =
            _createdAssignments.Single();

        var report =
            _createdReports.Single();

        assignment.Status.Should()
            .Be(CrabLotInspectionAssignmentStatus.Completed);

        assignment.FarmingAreaId.Should().BeNull();

        report.Status.Should()
            .Be(CrabLotInspectionReportStatus.Accepted);

        report.Result.Should()
            .Be(CrabLotInspectionResult.Bad);

        report.ReviewedByUserId.Should()
            .Be(_managerId);

        report.RevisionNumber.Should().Be(1);

        report.ConditionNotes.Should().BeEmpty();

        report.RejectionReason.Should().BeNull();

        report.ActualLiveQuantity.Should().Be(0);

        _lot.Status.Should()
            .Be(CrabLotStatuses.Cancelled);

        _lot.Quantity.Should().Be(100);

        _lot.DeadOnArrival.Should().Be(5);

        _lot.Condition.Should().Be("Average");

        _lot.StockedAt.Should().BeNull();

        _lot.ClosedAt.Should().BeNull();

        _lot.ConcurrencyVersion.Should().Be(1u);

        VerifySuccessfulPersistence();
    }

    // CT-04-03
    [Fact]
    public async Task DirectInspection_InvalidQuantities_RejectsWithoutMutation()
    {
        var invalidRequests = new[]
        {
            new CreateDirectCrabLotInspectionRequest
            {
                ActualQuantity = 0,
                ActualDeadOnArrival = 0,
                Result = "Bad"
            },

            new CreateDirectCrabLotInspectionRequest
            {
                ActualQuantity = 100,
                ActualDeadOnArrival = -1,
                Result = "Good"
            },

            new CreateDirectCrabLotInspectionRequest
            {
                ActualQuantity = 100,
                ActualDeadOnArrival = 101,
                Result = "Bad"
            },

            new CreateDirectCrabLotInspectionRequest
            {
                ActualQuantity = 100,
                ActualDeadOnArrival = 100,
                Result = "Good"
            }
        };

        foreach (var request in invalidRequests)
        {
            var exception =
                await Assert.ThrowsAsync<AppException>(
                    () => _service.CreateDirectInspectionAsync(
                        _lot.Id,
                        request));

            exception.StatusCode.Should().Be(400);
        }

        VerifyNoMutation();

        _uow.Verify(
            unit => unit.ExecuteSerializableAsync<
                ApiResponse<CrabLotInspectionDto>>(
                It.IsAny<Func<
                    CancellationToken,
                    Task<ApiResponse<CrabLotInspectionDto>>>>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }


    // CT-04-04
    [Fact]
    public async Task DirectInspection_IncompleteAreaScope_RejectsWithoutMutation()
    {
        // Both areas belong to the same Farm Administrator,
        // but the current Manager is assigned only to Area A.
        var administrator =
            CreateAdministrator(Guid.NewGuid());

        var manager =
            CreateManager(
                _managerId,
                administrator.Id);

        var areaA =
            CreateOwnedArea(
                _areaA,
                administrator);

        var areaB =
            CreateOwnedArea(
                _areaB,
                administrator);

        _uow.SetupAuthorizationGraph(
            users: new[]
            {
                administrator,
                manager
            },
            areas: new[]
            {
                areaA,
                areaB
            },
            managers: new[]
            {
                CreateManagerAssignment(
                    _managerId,
                    _areaA,
                    administrator.Id)
            },
            staff: Array.Empty<FarmStaffAssignment>());

        // The crab lot still belongs to both Area A and Area B.
        _lotAreas.Should().HaveCount(2);

        var request =
            new CreateDirectCrabLotInspectionRequest
            {
                ActualQuantity = 100,
                ActualDeadOnArrival = 5,
                Result = "Good"
            };

        var exception =
            await Assert.ThrowsAsync<AppException>(
                () => _service.CreateDirectInspectionAsync(
                    _lot.Id,
                    request));

        exception.StatusCode.Should().Be(403);

        VerifyNoMutation();

        // Authorization must execute inside the transaction,
        // even when the operation is rejected.
        _uow.Verify(
            unit => unit.ExecuteSerializableAsync<
                ApiResponse<CrabLotInspectionDto>>(
                It.IsAny<Func<
                    CancellationToken,
                    Task<ApiResponse<CrabLotInspectionDto>>>>(),
                It.IsAny<CancellationToken>()),
            Times.Once);

        // No inspection evidence or lot state may be persisted.
        _lotAreas.Should().HaveCount(2);
    }


    // CT-04-05
    [Fact]
    public async Task DirectInspection_DuplicateOrConcurrencyConflict_IsRejected()
    {
        var request =
            new CreateDirectCrabLotInspectionRequest
            {
                ActualQuantity = 100,
                ActualDeadOnArrival = 5,
                Result = "Good"
            };

        // Scenario 1:
        // Simulate a concurrency conflict at the transaction boundary.
        // The service must expose a controlled HTTP 409 application error.
        _uow.Setup(
                unit => unit.ExecuteSerializableAsync<
                    ApiResponse<CrabLotInspectionDto>>(
                    It.IsAny<Func<
                        CancellationToken,
                        Task<ApiResponse<CrabLotInspectionDto>>>>(),
                    It.IsAny<CancellationToken>()))
            .ThrowsAsync(
                new DbUpdateConcurrencyException(
                    "Simulated inspection concurrency conflict."));

        var concurrencyException =
            await Assert.ThrowsAsync<AppException>(
                () => _service.CreateDirectInspectionAsync(
                    _lot.Id,
                    request));

        concurrencyException.StatusCode.Should().Be(409);

        VerifyNoMutation();

        // Restore the normal transaction callback fixture.
        _uow.SetupSerializableExecution<
            ApiResponse<CrabLotInspectionDto>>();

        // Scenario 2:
        // Complete the first direct inspection successfully.
        var firstResponse =
            await _service.CreateDirectInspectionAsync(
                _lot.Id,
                request);

        firstResponse.Success.Should().BeTrue();

        _createdAssignments.Should().ContainSingle();

        _createdReports.Should().ContainSingle();

        var originalAssignment =
            _createdAssignments.Single();

        var originalReport =
            _createdReports.Single();

        var originalVersion =
            _lot.ConcurrencyVersion;

        var originalUpdatedAt =
            _lot.UpdatedAt;

        // A second inspection of the same lot must be rejected.
        var duplicateException =
            await Assert.ThrowsAsync<AppException>(
                () => _service.CreateDirectInspectionAsync(
                    _lot.Id,
                    request));

        duplicateException.StatusCode.Should().Be(409);

        // Scenario 3:
        // Simulate inconsistent historical lot state where the lot
        // appears Pending despite an existing accepted inspection.
        //
        // The explicit assignment uniqueness guard must still reject
        // the operation independently of the lot status guard.
        _lot.Status = CrabLotStatuses.Pending;

        try
        {
            var existingAssignmentException =
                await Assert.ThrowsAsync<AppException>(
                    () => _service.CreateDirectInspectionAsync(
                        _lot.Id,
                        request));

            existingAssignmentException.StatusCode.Should()
                .Be(409);

            _lot.Status.Should()
                .Be(CrabLotStatuses.Pending);
        }
        finally
        {
            // Restore the fixture state for final assertions.
            _lot.Status = CrabLotStatuses.Allocating;
        }

        // Both rejected requests must preserve the original
        // completed assignment and accepted inspection report.
        _createdAssignments.Should().ContainSingle();

        _createdReports.Should().ContainSingle();

        _createdAssignments.Single().Id.Should()
            .Be(originalAssignment.Id);

        _createdReports.Single().Id.Should()
            .Be(originalReport.Id);

        originalAssignment.Status.Should()
            .Be(CrabLotInspectionAssignmentStatus.Completed);

        originalReport.Status.Should()
            .Be(CrabLotInspectionReportStatus.Accepted);

        originalReport.RevisionNumber.Should().Be(1);

        originalReport.ActualQuantity.Should().Be(100);

        originalReport.ActualDeadOnArrival.Should().Be(5);

        _lot.Status.Should()
            .Be(CrabLotStatuses.Allocating);

        _lot.ConcurrencyVersion.Should()
            .Be(originalVersion);

        _lot.UpdatedAt.Should()
            .Be(originalUpdatedAt);

        _lot.StockedAt.Should().BeNull();

        _lot.ClosedAt.Should().BeNull();

        // Exactly one successful persistence operation.
        _assignments.Verify(
            repository => repository.AddAsync(
                It.IsAny<CrabLotInspectionAssignment>(),
                It.IsAny<CancellationToken>()),
            Times.Once);

        _reports.Verify(
            repository => repository.AddAsync(
                It.IsAny<CrabLotInspectionReport>(),
                It.IsAny<CancellationToken>()),
            Times.Once);

        _lots.Verify(
            repository => repository.Update(
                It.IsAny<CrabLot>()),
            Times.Once);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);

        _uow.Verify(
            unit => unit.ExecuteSerializableAsync<
                ApiResponse<CrabLotInspectionDto>>(
                It.IsAny<Func<
                    CancellationToken,
                    Task<ApiResponse<CrabLotInspectionDto>>>>(),
                It.IsAny<CancellationToken>()),
            Times.Exactly(4));
    }

    // WF05-T01
[Fact]
public async Task StaffInspection_AssignAndReassign_PreservesTaskIdentityAndRevokesFormerStaffAccess()
{
    SetupStaffInspectionAuthorization();

    // Assign Staff A to inspect the whole multi-area lot.
    var assigned =
        await AssignInspectionForTestAsync(
            _staffAId);

    assigned.Assignment.Should().NotBeNull();

    assigned.Assignment!.InspectorUserId
        .Should().Be(_staffAId);

    assigned.Assignment.ResponsibleManagerId
        .Should().Be(_managerId);

    assigned.Assignment.FarmingAreaId
        .Should().Be(_areaA);

    assigned.Assignment.Status
        .Should().Be("Assigned");

    assigned.Assignment.InspectionMode
        .Should().Be("StaffInspection");

    assigned.Assignment.ConcurrencyVersion
        .Should().Be(0L);

    assigned.LatestReport.Should().BeNull();

    assigned.Reports.Should().BeEmpty();

    var assignmentId =
        assigned.Assignment.Id;

    _createdAssignments.Should().ContainSingle();

    _createdReports.Should().BeEmpty();

    _lot.Status.Should().Be(
        CrabLotStatuses.Pending);

    _lot.ConcurrencyVersion.Should().Be(1u);

    // Staff A can access the assigned task even though
    // the lot belongs to both Area A and Area B.
    SetInspectionActor(_staffAId);

    var staffADetails =
        await _service.GetInspectionDetailsAsync(
            _lot.Id);

    staffADetails.Success.Should().BeTrue();

    staffADetails.Data!.Assignment!.Id
        .Should().Be(assignmentId);

    var staffATasks =
        await _service.GetInspectionTasksAsync();

    staffATasks.Success.Should().BeTrue();

    staffATasks.Data.Should().ContainSingle();

    staffATasks.Data!.Single()
        .InspectionAssignmentId
        .Should().Be(assignmentId);

    // Staff B has not been assigned yet.
    SetInspectionActor(_staffBId);

    var staffBBefore =
        await _service.GetInspectionTasksAsync();

    staffBBefore.Data.Should().BeEmpty();

    // Reassign the same inspection to Staff B.
    SetInspectionActor(_managerId);

    var reassigned =
        await _service.ReassignStaffInspectionAsync(
            _lot.Id,
            new ReassignCrabLotInspectionRequest
            {
                StaffUserId = _staffBId,

                Notes =
                    "Continue inspection with Staff B.",

                ExpectedAssignmentVersion = 0L
            });

    reassigned.Success.Should().BeTrue();

    reassigned.Data!.Assignment!.Id
        .Should().Be(assignmentId);

    reassigned.Data.Assignment.InspectorUserId
        .Should().Be(_staffBId);

    reassigned.Data.Assignment.FarmingAreaId
        .Should().Be(_areaB);

    reassigned.Data.Assignment.ResponsibleManagerId
        .Should().Be(_managerId);

    reassigned.Data.Assignment.ConcurrencyVersion
        .Should().Be(1L);

    _createdAssignments.Should().ContainSingle();

    _createdReports.Should().BeEmpty();

    _lot.ConcurrencyVersion.Should().Be(2u);

    // An identical reassignment is an authorized no-op.
    var unchanged =
        await _service.ReassignStaffInspectionAsync(
            _lot.Id,
            new ReassignCrabLotInspectionRequest
            {
                StaffUserId = _staffBId,

                Notes =
                    "Continue inspection with Staff B.",

                ExpectedAssignmentVersion = 1L
            });

    unchanged.Success.Should().BeTrue();

    unchanged.Data!.Assignment!
        .ConcurrencyVersion.Should().Be(1L);

    _lot.ConcurrencyVersion.Should().Be(2u);

    // Former Staff must lose task access.
    SetInspectionActor(_staffAId);

    var forbidden =
        await Assert.ThrowsAsync<AppException>(
            () => _service.GetInspectionDetailsAsync(
                _lot.Id));

    forbidden.StatusCode.Should().Be(403);

    var staffAAfter =
        await _service.GetInspectionTasksAsync();

    staffAAfter.Data.Should().BeEmpty();

    // The newly assigned Staff can read the same task.
    SetInspectionActor(_staffBId);

    var staffBAfter =
        await _service.GetInspectionDetailsAsync(
            _lot.Id);

    staffBAfter.Success.Should().BeTrue();

    staffBAfter.Data!.Assignment!.Id
        .Should().Be(assignmentId);

    var staffBTasks =
        await _service.GetInspectionTasksAsync();

    staffBTasks.Data.Should().ContainSingle();

    staffBTasks.Data!.Single()
        .InspectionAssignmentId
        .Should().Be(assignmentId);

    _lot.Status.Should().Be(
        CrabLotStatuses.Pending);

    VerifyStaffInspectionPreservedInboundData();

    // Only assignment and real reassignment persist changes.
    // Reads and identical reassignment must not save.
    _uow.Verify(
        unit => unit.SaveChangesAsync(
            It.IsAny<CancellationToken>()),
        Times.Exactly(2));

    _assignments.Verify(
        repository => repository.AddAsync(
            It.IsAny<CrabLotInspectionAssignment>(),
            It.IsAny<CancellationToken>()),
        Times.Once);

    _reports.Verify(
        repository => repository.AddAsync(
            It.IsAny<CrabLotInspectionReport>(),
            It.IsAny<CancellationToken>()),
        Times.Never);
}

// WF05-T02
[Fact]
public async Task StaffInspection_UnauthorizedActorsAndStaleVersions_AreRejectedWithoutPersistence()
{
    var graph =
        SetupStaffInspectionAuthorization();

    // Staff belonging to another Manager is ineligible,
    // even when the farming area and owner are valid.
    var invalidStaff =
        await Assert.ThrowsAsync<AppException>(
            () => _service.AssignStaffInspectionAsync(
                _lot.Id,
                new AssignCrabLotInspectionRequest
                {
                    StaffUserId = _otherStaffId
                }));

    invalidStaff.StatusCode.Should().Be(403);

    _createdAssignments.Should().BeEmpty();

    _createdReports.Should().BeEmpty();

    _lot.ConcurrencyVersion.Should().Be(0u);

    var assigned =
        await AssignInspectionForTestAsync(
            _staffAId);

    var assignmentId =
        assigned.Assignment!.Id;

    // Another Manager has full lot area access,
    // but does not own this inspection responsibility.
    SetInspectionActor(_otherManagerId);

    var unauthorizedReassignment =
        await Assert.ThrowsAsync<AppException>(
            () => _service.ReassignStaffInspectionAsync(
                _lot.Id,
                new ReassignCrabLotInspectionRequest
                {
                    StaffUserId = _otherStaffId,
                    ExpectedAssignmentVersion = 0L
                }));

    unauthorizedReassignment.StatusCode
        .Should().Be(403);

    // Staff B cannot submit Staff A's inspection report.
    SetInspectionActor(_staffBId);

    var unauthorizedSubmission =
        await Assert.ThrowsAsync<AppException>(
            () => _service.SubmitInspectionReportAsync(
                _lot.Id,
                new SubmitCrabLotInspectionReportRequest
                {
                    ActualQuantity = 98,

                    ActualDeadOnArrival = 3,

                    Result = "Good",

                    ExpectedAssignmentVersion = 0L
                }));

    unauthorizedSubmission.StatusCode
        .Should().Be(403);

    // A stale assignment version cannot authorize mutation.
    SetInspectionActor(_managerId);

    var staleReassignment =
        await Assert.ThrowsAsync<AppException>(
            () => _service.ReassignStaffInspectionAsync(
                _lot.Id,
                new ReassignCrabLotInspectionRequest
                {
                    StaffUserId = _staffBId,

                    ExpectedAssignmentVersion = 99L
                }));

    staleReassignment.StatusCode
        .Should().Be(409);

    // Change the assigned Staff's current Area membership.
    // The inspection assignment itself must remain unchanged.
    var membership =
        graph.Memberships.Single(
            item => item.StaffUserId == _staffAId);

    membership.FarmingAreaId = _areaB;

    SetInspectionActor(_staffAId);

    var revokedSubmission =
        await Assert.ThrowsAsync<AppException>(
            () => _service.SubmitInspectionReportAsync(
                _lot.Id,
                new SubmitCrabLotInspectionReportRequest
                {
                    ActualQuantity = 98,

                    ActualDeadOnArrival = 3,

                    Result = "Good",

                    ExpectedAssignmentVersion = 0L
                }));

    revokedSubmission.StatusCode
        .Should().Be(403);

    // Restore membership only as test fixture setup.
    membership.FarmingAreaId = _areaA;

    // An inactive Staff cannot continue submitting.
    graph.StaffA.IsActive = false;

    var inactiveSubmission =
        await Assert.ThrowsAsync<AppException>(
            () => _service.SubmitInspectionReportAsync(
                _lot.Id,
                new SubmitCrabLotInspectionReportRequest
                {
                    ActualQuantity = 98,

                    ActualDeadOnArrival = 3,

                    Result = "Good",

                    ExpectedAssignmentVersion = 0L
                }));

    inactiveSubmission.StatusCode
        .Should().Be(401);

    // Preserve all original inspection state.
    _createdAssignments.Should().ContainSingle();

    _createdReports.Should().BeEmpty();

    var assignment =
        _createdAssignments.Single();

    assignment.Id.Should().Be(assignmentId);

    assignment.InspectorUserId.Should()
        .Be(_staffAId);

    assignment.FarmingAreaId.Should()
        .Be(_areaA);

    assignment.ConcurrencyVersion.Should()
        .Be(0L);

    assignment.Status.Should().Be(
        CrabLotInspectionAssignmentStatus.Assigned);

    _lot.Status.Should().Be(
        CrabLotStatuses.Pending);

    _lot.ConcurrencyVersion.Should().Be(1u);

    VerifyStaffInspectionPreservedInboundData();

    // The initial valid assignment is the only
    // successfully persisted mutation.
    _uow.Verify(
        unit => unit.SaveChangesAsync(
            It.IsAny<CancellationToken>()),
        Times.Once);
}

// WF05-T03
[Fact]
public async Task StaffInspection_RequestChangesAndCorrectedRevision_PreserveImmutableReportHistory()
{
    SetupStaffInspectionAuthorization();

    var assigned =
        await AssignInspectionForTestAsync(
            _staffAId);

    var assignmentId =
        assigned.Assignment!.Id;

    // Staff A submits revision one.
    var submitted =
        await SubmitInspectionForTestAsync(
            staffId: _staffAId,

            expectedAssignmentVersion: 0L,

            actualQuantity: 98,

            actualDeadOnArrival: 3,

            conditionNotes:
                "Original inspection content.");

    submitted.LatestReport.Should().NotBeNull();

    submitted.LatestReport!.RevisionNumber
        .Should().Be(1);

    submitted.LatestReport.Status
        .Should().Be("Submitted");

    submitted.Assignment!.ConcurrencyVersion
        .Should().Be(1L);

    var firstReport =
        _createdReports.Single();

    var firstReportId =
        firstReport.Id;

    var originalEvidenceJson =
        firstReport.EvidenceUrlsJson;

    var originalSubmittedAt =
        firstReport.SubmittedAt;

    // Reassignment is not permitted while a report
    // is awaiting Manager review.
    SetInspectionActor(_managerId);

    var blockedReassignment =
        await Assert.ThrowsAsync<AppException>(
            () => _service.ReassignStaffInspectionAsync(
                _lot.Id,
                new ReassignCrabLotInspectionRequest
                {
                    StaffUserId = _staffBId,

                    ExpectedAssignmentVersion = 1L
                }));

    blockedReassignment.StatusCode
        .Should().Be(409);

    // Manager requests corrections.
    var changes =
        await ReviewInspectionForTestAsync(
            reportId: firstReportId,

            expectedReportVersion: 0L,

            action: "RequestChanges",

            reviewNotes:
                "Recount the dead-on-arrival crabs.");

    changes.LatestReport!.Status
        .Should().Be("ChangesRequested");

    changes.Assignment!.Status
        .Should().Be("Assigned");

    changes.Assignment.ConcurrencyVersion
        .Should().Be(2L);

    changes.LatestReport.ConcurrencyVersion
        .Should().Be(1L);

    _lot.Status.Should().Be(
        CrabLotStatuses.Pending);

    _createdReports.Should().ContainSingle();

    // Manager now reassigns the correction task to Staff B.
    var reassigned =
        await _service.ReassignStaffInspectionAsync(
            _lot.Id,
            new ReassignCrabLotInspectionRequest
            {
                StaffUserId = _staffBId,

                ExpectedAssignmentVersion = 2L
            });

    reassigned.Success.Should().BeTrue();

    reassigned.Data!.Assignment!.Id
        .Should().Be(assignmentId);

    reassigned.Data.Assignment.ConcurrencyVersion
        .Should().Be(3L);

    // Staff B can read the latest correction request.
    SetInspectionActor(_staffBId);

    var correctionDetails =
        await _service.GetInspectionDetailsAsync(
            _lot.Id);

    correctionDetails.Data!.LatestReport!.Id
        .Should().Be(firstReportId);

    correctionDetails.Data.LatestReport
        .ReviewNotes.Should().Be(
            "Recount the dead-on-arrival crabs.");

    correctionDetails.Data.LatestReport
        .EvidenceUrls.Should().BeEmpty();

    // Reject a stale or unrelated previous-report identifier.
    var invalidCorrection =
        await Assert.ThrowsAsync<AppException>(
            () => _service.SubmitInspectionReportAsync(
                _lot.Id,
                new SubmitCrabLotInspectionReportRequest
                {
                    ActualQuantity = 97,

                    ActualDeadOnArrival = 5,

                    Result = "Good",

                    ExpectedAssignmentVersion = 3L,

                    PreviousReportId = Guid.NewGuid()
                }));

    invalidCorrection.StatusCode
        .Should().Be(409);

    // Submit the correct next revision.
    var corrected =
        await SubmitInspectionForTestAsync(
            staffId: _staffBId,

            expectedAssignmentVersion: 3L,

            actualQuantity: 97,

            actualDeadOnArrival: 5,

            previousReportId: firstReportId,

            conditionNotes:
                "Corrected inspection content.");

    corrected.LatestReport!.RevisionNumber
        .Should().Be(2);

    corrected.LatestReport.Status
        .Should().Be("Submitted");

    corrected.LatestReport.InspectorUserId
        .Should().Be(_staffBId);

    corrected.Assignment!.ConcurrencyVersion
        .Should().Be(4L);

    _createdReports.Should().HaveCount(2);

    var secondReport =
        _createdReports.Single(
            report => report.RevisionNumber == 2);

    secondReport.Id.Should().NotBe(
        firstReportId);

    secondReport.InspectionAssignmentId
        .Should().Be(assignmentId);

    secondReport.InspectorUserId
        .Should().Be(_staffBId);

    // Revision one remains immutable.
    firstReport.Id.Should().Be(firstReportId);

    firstReport.InspectorUserId
        .Should().Be(_staffAId);

    firstReport.RevisionNumber
        .Should().Be(1);

    firstReport.ActualQuantity
        .Should().Be(98);

    firstReport.ActualDeadOnArrival
        .Should().Be(3);

    firstReport.ConditionNotes
        .Should().Be(
            "Original inspection content.");

    firstReport.EvidenceUrlsJson
        .Should().Be(originalEvidenceJson);

    firstReport.SubmittedAt
        .Should().Be(originalSubmittedAt);

    firstReport.Status.Should().Be(
        CrabLotInspectionReportStatus.ChangesRequested);

    firstReport.ReviewedByUserId
        .Should().Be(_managerId);

    firstReport.ConcurrencyVersion
        .Should().Be(1L);

    secondReport.DeclaredQuantity
        .Should().Be(100);

    secondReport.DeclaredDeadOnArrival
        .Should().Be(5);

    secondReport.ActualQuantity
        .Should().Be(97);

    secondReport.ActualDeadOnArrival
        .Should().Be(5);

    // Staff can see only the latest report.
    var staffRead =
        await _service.GetInspectionDetailsAsync(
            _lot.Id);

    staffRead.Data!.Reports.Should()
        .ContainSingle();

    staffRead.Data.Reports.Single().Id
        .Should().Be(secondReport.Id);

    // Manager can see the complete revision history.
    SetInspectionActor(_managerId);

    var managerRead =
        await _service.GetInspectionDetailsAsync(
            _lot.Id);

    managerRead.Data!.Reports.Should()
        .HaveCount(2);

    managerRead.Data.Reports[0].Id
        .Should().Be(secondReport.Id);

    managerRead.Data.Reports[1].Id
        .Should().Be(firstReport.Id);

    // Historical revision cannot be reviewed again.
    var historicalReview =
        await Assert.ThrowsAsync<AppException>(
            () => _service.ReviewInspectionReportAsync(
                _lot.Id,

                firstReportId,

                new ReviewCrabLotInspectionReportRequest
                {
                    Action = "Accept",

                    ExpectedReportVersion = 1L
                }));

    historicalReview.StatusCode
        .Should().Be(409);

    _createdAssignments.Should().ContainSingle();

    _lot.Status.Should().Be(
        CrabLotStatuses.Pending);

    _lot.ConcurrencyVersion.Should().Be(5u);

    VerifyStaffInspectionPreservedInboundData();

    // Assign, Submit R1, RequestChanges,
    // Reassign and Submit R2.
    _uow.Verify(
        unit => unit.SaveChangesAsync(
            It.IsAny<CancellationToken>()),
        Times.Exactly(5));
}

// WF05-T04
[Fact]
public async Task StaffInspection_AcceptGood_CompletesAssignmentAndTransitionsLotToAllocating()
{
    var graph =
        SetupStaffInspectionAuthorization();

    await AssignInspectionForTestAsync(
        _staffAId);

    var submitted =
        await SubmitInspectionForTestAsync(
            staffId: _staffAId,

            expectedAssignmentVersion: 0L,

            result: "Good",

            actualQuantity: 98,

            actualDeadOnArrival: 3);

    var reportId =
        submitted.LatestReport!.Id;

    // Another Manager has full area scope but is not
    // the responsible Manager for this inspection.
    SetInspectionActor(_otherManagerId);

    var unauthorizedReview =
        await Assert.ThrowsAsync<AppException>(
            () => _service.ReviewInspectionReportAsync(
                _lot.Id,

                reportId,

                new ReviewCrabLotInspectionReportRequest
                {
                    Action = "Accept",

                    ExpectedReportVersion = 0L
                }));

    unauthorizedReview.StatusCode
        .Should().Be(403);

    // Reject stale report concurrency information.
    SetInspectionActor(_managerId);

    var staleReview =
        await Assert.ThrowsAsync<AppException>(
            () => _service.ReviewInspectionReportAsync(
                _lot.Id,

                reportId,

                new ReviewCrabLotInspectionReportRequest
                {
                    Action = "Accept",

                    ExpectedReportVersion = 99L
                }));

    staleReview.StatusCode
        .Should().Be(409);

    // Staff account is deactivated after a valid submission.
    // This must not prevent the responsible Manager
    // from reviewing the already submitted report.
    graph.StaffA.IsActive = false;

    var accepted =
        await ReviewInspectionForTestAsync(
            reportId: reportId,

            expectedReportVersion: 0L,

            action: "Accept",

            reviewNotes:
                "The inspection result has been verified.");

    accepted.CrabLotStatus.Should().Be(
        CrabLotStatuses.Allocating);

    accepted.Assignment!.Status
        .Should().Be("Completed");

    accepted.Assignment.ConcurrencyVersion
        .Should().Be(2L);

    accepted.LatestReport!.Status
        .Should().Be("Accepted");

    accepted.LatestReport.Result
        .Should().Be("Good");

    accepted.LatestReport.ActualLiveQuantity
        .Should().Be(95);

    accepted.LatestReport.ConcurrencyVersion
        .Should().Be(1L);

    var assignment =
        _createdAssignments.Single();

    var report =
        _createdReports.Single();

    assignment.Status.Should().Be(
        CrabLotInspectionAssignmentStatus.Completed);

    assignment.AssignedByUserId.Should()
        .Be(_managerId);

    assignment.InspectorUserId.Should()
        .Be(_staffAId);

    report.Status.Should().Be(
        CrabLotInspectionReportStatus.Accepted);

    report.ReviewedByUserId.Should()
        .Be(_managerId);

    report.InspectorUserId.Should()
        .Be(_staffAId);

    report.ReviewedAt.Should().NotBeNull();

    report.ReviewedAt.Should().Be(
        assignment.UpdatedAt);

    report.ReviewedAt.Should().Be(
        _lot.UpdatedAt);

    report.ActualQuantity.Should().Be(98);

    report.ActualDeadOnArrival.Should().Be(3);

    _lot.Status.Should().Be(
        CrabLotStatuses.Allocating);

    _lot.ConcurrencyVersion.Should().Be(3u);

    // Accepted report and completed assignment
    // cannot be reviewed again.
    var duplicateReview =
        await Assert.ThrowsAsync<AppException>(
            () => _service.ReviewInspectionReportAsync(
                _lot.Id,

                reportId,

                new ReviewCrabLotInspectionReportRequest
                {
                    Action = "RequestChanges",

                    ExpectedReportVersion = 1L
                }));

    duplicateReview.StatusCode
        .Should().Be(409);

    // Verify that an authorized Manager can read
    // the completed inspection after the lot transition.
    var completedRead =
        await _service.GetInspectionDetailsAsync(
            _lot.Id);

    completedRead.Success.Should().BeTrue();

    completedRead.Data!.LatestReport!.Status
        .Should().Be("Accepted");

    completedRead.Data.CrabLotStatus
        .Should().Be(CrabLotStatuses.Allocating);

    VerifyStaffInspectionPreservedInboundData();

    _uow.Verify(
        unit => unit.SaveChangesAsync(
            It.IsAny<CancellationToken>()),
        Times.Exactly(3));
}

// WF05-T05
[Fact]
public async Task StaffInspection_AcceptBad_TransitionsLotToCancelledAndPropagatesPersistenceFailure()
{
    SetupStaffInspectionAuthorization();

    await AssignInspectionForTestAsync(
        _staffAId);

    var submitted =
        await SubmitInspectionForTestAsync(
            staffId: _staffAId,

            expectedAssignmentVersion: 0L,

            result: "Bad",

            actualQuantity: 80,

            actualDeadOnArrival: 80);

    var accepted =
        await ReviewInspectionForTestAsync(
            reportId: submitted.LatestReport!.Id,

            expectedReportVersion: 0L,

            action: "Accept");

    accepted.CrabLotStatus.Should().Be(
        CrabLotStatuses.Cancelled);

    accepted.Assignment!.Status
        .Should().Be("Completed");

    accepted.LatestReport!.Status
        .Should().Be("Accepted");

    accepted.LatestReport.Result
        .Should().Be("Bad");

    accepted.LatestReport.ActualLiveQuantity
        .Should().Be(0);

    accepted.LatestReport.ConcurrencyVersion
        .Should().Be(1L);

    accepted.Assignment.ConcurrencyVersion
        .Should().Be(2L);

    _createdAssignments.Should().ContainSingle();

    _createdReports.Should().ContainSingle();

    _lot.Status.Should().Be(
        CrabLotStatuses.Cancelled);

    _lot.ConcurrencyVersion.Should().Be(3u);

    VerifyStaffInspectionPreservedInboundData();

    _uow.Verify(
        unit => unit.SaveChangesAsync(
            It.IsAny<CancellationToken>()),
        Times.Exactly(3));

    // ---------------------------------------------------
    // Independent failure scenario.
    //
    // Mock repositories expose mutable object references.
    // This scenario verifies exception propagation rather
    // than claiming real PostgreSQL rollback behavior.
    // ---------------------------------------------------

    var failureFixture =
        new CrabLotInspectionServiceTests();

    failureFixture
        .SetupStaffInspectionAuthorization();

    await failureFixture
        .AssignInspectionForTestAsync(
            failureFixture._staffAId);

    var failureSubmission =
        await failureFixture
            .SubmitInspectionForTestAsync(
                staffId:
                    failureFixture._staffAId,

                expectedAssignmentVersion: 0L,

                result: "Bad",

                actualQuantity: 80,

                actualDeadOnArrival: 80);

    var saveFailure =
        new DbUpdateException(
            "Simulated review persistence failure.");

    failureFixture._uow.Setup(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()))
        .ThrowsAsync(saveFailure);

    failureFixture.SetInspectionActor(
        failureFixture._managerId);

    var propagatedFailure =
        await Assert.ThrowsAsync<DbUpdateException>(
            () => failureFixture._service
                .ReviewInspectionReportAsync(
                    failureFixture._lot.Id,

                    failureSubmission.LatestReport!.Id,

                    new ReviewCrabLotInspectionReportRequest
                    {
                        Action = "Accept",

                        ExpectedReportVersion = 0L
                    }));

    propagatedFailure.Should().BeSameAs(
        saveFailure);

    // Two successful saves for Assign and Submit,
    // followed by exactly one failed review save.
    failureFixture._uow.Verify(
        unit => unit.SaveChangesAsync(
            It.IsAny<CancellationToken>()),
        Times.Exactly(3));

    failureFixture._uow.Verify(
        unit => unit.ExecuteSerializableAsync<
            ApiResponse<CrabLotInspectionDetailDto>>(
            It.IsAny<Func<
                CancellationToken,
                Task<ApiResponse<CrabLotInspectionDetailDto>>>>(),

            It.IsAny<CancellationToken>()),
        Times.Exactly(3));
}



    private void VerifySuccessfulPersistence()
    {
        _assignments.Verify(
            repository => repository.AddAsync(
                It.IsAny<CrabLotInspectionAssignment>(),
                It.IsAny<CancellationToken>()),
            Times.Once);

        _reports.Verify(
            repository => repository.AddAsync(
                It.IsAny<CrabLotInspectionReport>(),
                It.IsAny<CancellationToken>()),
            Times.Once);

        _lots.Verify(
            repository => repository.Update(
                It.IsAny<CrabLot>()),
            Times.Once);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);

        _uow.Verify(
            unit => unit.ExecuteSerializableAsync<
                ApiResponse<CrabLotInspectionDto>>(
                It.IsAny<Func<
                    CancellationToken,
                    Task<ApiResponse<CrabLotInspectionDto>>>>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    private void VerifyNoMutation()
    {
        _createdAssignments.Should().BeEmpty();

        _createdReports.Should().BeEmpty();

        _lot.Status.Should()
            .Be(CrabLotStatuses.Pending);

        _lot.Quantity.Should().Be(100);

        _lot.DeadOnArrival.Should().Be(5);

        _lot.Condition.Should().Be("Average");

        _lot.StockedAt.Should().BeNull();

        _lot.ClosedAt.Should().BeNull();

        _lot.ConcurrencyVersion.Should().Be(0u);

        _assignments.Verify(
            repository => repository.AddAsync(
                It.IsAny<CrabLotInspectionAssignment>(),
                It.IsAny<CancellationToken>()),
            Times.Never);

        _reports.Verify(
            repository => repository.AddAsync(
                It.IsAny<CrabLotInspectionReport>(),
                It.IsAny<CancellationToken>()),
            Times.Never);

        _lots.Verify(
            repository => repository.Update(
                It.IsAny<CrabLot>()),
            Times.Never);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    private static AppUser CreateInspectionStaff(
    Guid staffId,
    Guid administratorId)
{
    return new AppUser
    {
        Id = staffId,
        Username = $"inspection-staff-{staffId:N}",
        Role = UserRole.FarmStaff,
        IsActive = true,
        OwningFarmAdministratorId = administratorId
    };
}

private static FarmStaffAssignment
    CreateInspectionStaffMembership(
        Guid staffId,
        Guid managerId,
        Guid farmingAreaId,
        Guid administratorId)
{
    return new FarmStaffAssignment
    {
        Id = Guid.NewGuid(),

        StaffUserId = staffId,

        ManagerUserId = managerId,

        FarmingAreaId = farmingAreaId,

        AssignedByUserId = administratorId
    };
}

private (
    AppUser StaffA,
    AppUser StaffB,
    List<FarmStaffAssignment> Memberships)
    SetupStaffInspectionAuthorization()
{
    var administrator =
        CreateAdministrator(Guid.NewGuid());

    var manager =
        CreateManager(
            _managerId,
            administrator.Id);

    var otherManager =
        CreateManager(
            _otherManagerId,
            administrator.Id);

    var staffA =
        CreateInspectionStaff(
            _staffAId,
            administrator.Id);

    var staffB =
        CreateInspectionStaff(
            _staffBId,
            administrator.Id);

    var otherStaff =
        CreateInspectionStaff(
            _otherStaffId,
            administrator.Id);

    var areaA =
        CreateOwnedArea(
            _areaA,
            administrator);

    var areaB =
        CreateOwnedArea(
            _areaB,
            administrator);

    var managerAssignments =
        new[]
        {
            CreateManagerAssignment(
                _managerId,
                _areaA,
                administrator.Id),

            CreateManagerAssignment(
                _managerId,
                _areaB,
                administrator.Id),

            CreateManagerAssignment(
                _otherManagerId,
                _areaA,
                administrator.Id),

            CreateManagerAssignment(
                _otherManagerId,
                _areaB,
                administrator.Id)
        };

    var staffAssignments =
        new List<FarmStaffAssignment>
        {
            CreateInspectionStaffMembership(
                _staffAId,
                _managerId,
                _areaA,
                administrator.Id),

            CreateInspectionStaffMembership(
                _staffBId,
                _managerId,
                _areaB,
                administrator.Id),

            CreateInspectionStaffMembership(
                _otherStaffId,
                _otherManagerId,
                _areaA,
                administrator.Id)
        };

    _uow.SetupAuthorizationGraph(
        users: new[]
        {
            administrator,
            manager,
            otherManager,
            staffA,
            staffB,
            otherStaff
        },

        areas: new[]
        {
            areaA,
            areaB
        },

        managers: managerAssignments,

        staff: staffAssignments);

    SetInspectionActor(_managerId);

    return (
        staffA,
        staffB,
        staffAssignments);
}

private void SetInspectionActor(Guid actorId)
{
    _currentUser.SetupGet(
            user => user.IsAuthenticated)
        .Returns(true);

    _currentUser.SetupGet(
            user => user.UserId)
        .Returns(actorId);
}

private async Task<CrabLotInspectionDetailDto>
    AssignInspectionForTestAsync(
        Guid staffId)
{
    SetInspectionActor(_managerId);

    var response =
        await _service.AssignStaffInspectionAsync(
            _lot.Id,
            new AssignCrabLotInspectionRequest
            {
                StaffUserId = staffId,
                Notes = "Inspect the entire crab lot."
            });

    response.Success.Should().BeTrue();

    response.Data.Should().NotBeNull();

    return response.Data!;
}

private async Task<CrabLotInspectionDetailDto>
    SubmitInspectionForTestAsync(
        Guid staffId,
        long expectedAssignmentVersion,
        string result = "Good",
        int actualQuantity = 98,
        int actualDeadOnArrival = 3,
        Guid? previousReportId = null,
        string? conditionNotes = null)
{
    SetInspectionActor(staffId);

    var response =
        await _service.SubmitInspectionReportAsync(
            _lot.Id,
            new SubmitCrabLotInspectionReportRequest
            {
                ActualQuantity =
                    actualQuantity,

                ActualDeadOnArrival =
                    actualDeadOnArrival,

                Result =
                    result,

                ConditionNotes =
                    conditionNotes,

                ExpectedAssignmentVersion =
                    expectedAssignmentVersion,

                PreviousReportId =
                    previousReportId,

                EvidenceUrls =
                    Array.Empty<string>()
            });

    response.Success.Should().BeTrue();

    response.Data.Should().NotBeNull();

    return response.Data!;
}

private async Task<CrabLotInspectionDetailDto>
    ReviewInspectionForTestAsync(
        Guid reportId,
        long expectedReportVersion,
        string action,
        string? reviewNotes = null)
{
    SetInspectionActor(_managerId);

    var response =
        await _service.ReviewInspectionReportAsync(
            _lot.Id,
            reportId,
            new ReviewCrabLotInspectionReportRequest
            {
                Action =
                    action,

                ReviewNotes =
                    reviewNotes,

                ExpectedReportVersion =
                    expectedReportVersion
            });

    response.Success.Should().BeTrue();

    response.Data.Should().NotBeNull();

    return response.Data!;
}

private void VerifyStaffInspectionPreservedInboundData()
{
    _lot.Quantity.Should().Be(100);

    _lot.DeadOnArrival.Should().Be(5);

    _lot.Condition.Should().Be("Average");

    _lot.StockedAt.Should().BeNull();

    _lot.ClosedAt.Should().BeNull();
}
}

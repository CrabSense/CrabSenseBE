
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

        var rows = new[]
        {
            new FarmingRow { Id = Guid.NewGuid(), FarmingAreaId = _areaA, IsActive = true, Status = FarmStatus.Active },
            new FarmingRow { Id = Guid.NewGuid(), FarmingAreaId = _areaB, IsActive = true, Status = FarmStatus.Active }
        };
        var boxes = rows.SelectMany(row => Enumerable.Range(0, 100)
            .Select(_ => new Box { Id = Guid.NewGuid(), FarmingRowId = row.Id, Status = "empty" })).ToArray();
        _uow.Setup(x => x.FarmingRows).Returns(AuthorizationRepository(() => rows).Object);
        _uow.Setup(x => x.Boxes).Returns(AuthorizationRepository(() => boxes).Object);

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

        _uow.Setup(unit => unit.CrabLotStockingAssignments)
            .Returns(AuthorizationRepository(() => Array.Empty<CrabLotStockingAssignment>()).Object);
        _uow.Setup(unit => unit.CrabBoxAllocations)
            .Returns(AuthorizationRepository(() => Array.Empty<CrabBoxAllocation>()).Object);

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
        _uow.SetupSerializableExecution<ApiResponse<RejectedCrabLotInspectionDto>>();

        _uow.SetupSerializableExecution<
            ApiResponse<IReadOnlyList<CrabLotInspectionTaskDto>>>();

        _service = new CrabLotInspectionService(
            _uow.Object,
            _currentUser.Object);
    }

    // CT-04-01
    [Fact]
    public async Task DirectInspection_Good_AcceptsReportAndTransitionsLotToPendingStocking()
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
            .Be(CrabLotStatuses.PendingStocking);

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
            .Be(CrabLotStatuses.PendingStocking);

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
                Result = "Bad",
                ConditionNotes = "Cua chết khi kiểm tra."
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

        // The rejection reason remains optional.

        data.ConditionNotes.Should().Be("Cua chết khi kiểm tra.");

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

        report.ConditionNotes.Should().Be("Cua chết khi kiểm tra.");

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

    [Theory]
    [InlineData("Bad", 0, null)]
    [InlineData("Bad", 0, "   ")]
    [InlineData("Good", 1, null)]
    [InlineData("Good", 1, "   ")]
    public async Task DirectInspection_RequiresNotesForBadOrInjured(
        string result, int injured, string? notes)
    {
        Func<Task> submit = () => _service.CreateDirectInspectionAsync(
            _lot.Id,
            new CreateDirectCrabLotInspectionRequest
            {
                ActualQuantity = 5,
                ActualDeadOnArrival = 0,
                Result = result,
                HealthyQuantity = 5 - injured,
                WeakQuantity = 0,
                InjuredQuantity = injured,
                AcceptedQuantity = 5,
                ConditionNotes = notes
            });

        var failure = await submit.Should().ThrowAsync<AppException>();
        failure.Which.StatusCode.Should().Be(400);
        failure.Which.Message.Should().Be("Vui lòng ghi rõ thương tích hoặc lý do không đạt.");
        _createdReports.Should().BeEmpty();
        _createdAssignments.Should().BeEmpty();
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
        CrabLotStatuses.Inspecting);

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
        CrabLotStatuses.Inspecting);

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
        CrabLotStatuses.Inspecting);

    _lot.ConcurrencyVersion.Should().Be(1u);

    VerifyStaffInspectionPreservedInboundData();

    // The initial valid assignment is the only
    // successfully persisted mutation.
    _uow.Verify(
        unit => unit.SaveChangesAsync(
            It.IsAny<CancellationToken>()),
        Times.Once);
}

[Fact]
public async Task ManagerTakesOverUnsubmittedLegacyInspection()
{
    SetupStaffInspectionAuthorization();
    var previous = await AssignInspectionForTestAsync(_staffAId);
    SetInspectionActor(_managerId);

    var inspected = await _service.CreateDirectInspectionAsync(_lot.Id,
        new CreateDirectCrabLotInspectionRequest
        {
            ActualQuantity = 97,
            ActualDeadOnArrival = 5,
            Result = "Good"
        });

    inspected.Data!.InspectionMode.Should().Be("SelfInspection");
    inspected.Data.CrabLotStatus.Should().Be(CrabLotStatuses.PendingStocking);
    _createdAssignments.Should().ContainSingle();
    var report = _createdReports.Should().ContainSingle().Which;
    report.InspectionAssignmentId.Should().Be(previous.Assignment!.Id);
    report.InspectorUserId.Should().Be(_managerId);
    report.RevisionNumber.Should().Be(1);
}

// WF05-T03
[Fact]
public async Task StaffInspection_RequestChanges_ClosesStaffTaskAndAllowsManagerDirectInspection()
{
    SetupStaffInspectionAuthorization();

    await AssignInspectionForTestAsync(_staffAId);

    var submitted =
        await SubmitInspectionForTestAsync(
            staffId: _staffAId,
            expectedAssignmentVersion: 0L,
            actualQuantity: 98,
            actualDeadOnArrival: 3,
            conditionNotes: "Original inspection content.");

    var staffReportId = submitted.LatestReport!.Id;
    var staffReport = _createdReports.Single();
    var originalSubmittedAt = staffReport.SubmittedAt;
    var originalEvidenceJson = staffReport.EvidenceUrlsJson;

    SetInspectionActor(_managerId);

    var review =
        await ReviewInspectionForTestAsync(
            reportId: staffReportId,
            expectedReportVersion: 0L,
            action: "RequestChanges",
            reviewNotes: "Recount the dead-on-arrival crabs.");

    review.LatestReport!.Status.Should().Be("ChangesRequested");
    review.Assignment!.Status.Should().Be("Completed");
    review.Assignment.ConcurrencyVersion.Should().Be(2L);
    review.LatestReport.ConcurrencyVersion.Should().Be(1L);
    _lot.Status.Should().Be(CrabLotStatuses.Inspecting);
    _createdReports.Should().ContainSingle();

    SetInspectionActor(_staffAId);
    var tasksAfterRejection = await _service.GetInspectionTasksAsync();
    tasksAfterRejection.Data!.Should().ContainSingle()
        .Which.LatestReportStatus.Should().Be("ChangesRequested");
    var staffRead = await _service.GetInspectionDetailsAsync(_lot.Id);
    staffRead.Data!.LatestReport!.Id.Should().Be(staffReportId);
    var rejectedRead = await _service.GetOwnRejectedInspectionAsync(null, _lot.Id);
    rejectedRead.Data!.Report.Id.Should().Be(staffReportId);
    rejectedRead.Data.Report.ReviewNotes.Should().Be("Recount the dead-on-arrival crabs.");
    SetInspectionActor(_staffBId);
    await Assert.ThrowsAsync<AppException>(() =>
        _service.GetOwnRejectedInspectionAsync(null, _lot.Id));
    SetInspectionActor(_managerId);
    // A rejected report closes the Staff task. The Manager takes over
    // directly, retaining the original report in the inspection history.
    var blockedReassignment =
        await Assert.ThrowsAsync<AppException>(
            () => _service.ReassignStaffInspectionAsync(
                _lot.Id,
                new ReassignCrabLotInspectionRequest
                {
                    StaffUserId = _staffBId,
                    ExpectedAssignmentVersion = 2L
                }));
    blockedReassignment.StatusCode.Should().Be(409);

    SetInspectionActor(_staffAId);
    var blockedCorrection =
        await Assert.ThrowsAsync<AppException>(
            () => _service.SubmitInspectionReportAsync(
                _lot.Id,
                new SubmitCrabLotInspectionReportRequest
                {
                    ActualQuantity = 97,
                    ActualDeadOnArrival = 5,
                    Result = "Good",
                    ExpectedAssignmentVersion = 2L,
                    PreviousReportId = staffReportId
                }));
    blockedCorrection.StatusCode.Should().Be(409);

    SetInspectionActor(_managerId);
    var managerInspection =
        await _service.CreateDirectInspectionAsync(
            _lot.Id,
            new CreateDirectCrabLotInspectionRequest
            {
                ActualQuantity = 97,
                ActualDeadOnArrival = 5,
                Result = "Good",
                ConditionNotes = "Manager direct verification."
            });

    managerInspection.Success.Should().BeTrue();
    managerInspection.Data!.InspectionMode.Should().Be("SelfInspection");
    managerInspection.Data.AssignmentStatus.Should().Be("Completed");
    managerInspection.Data.CrabLotStatus.Should().Be(CrabLotStatuses.PendingStocking);
    managerInspection.Data.ActualLiveQuantity.Should().Be(92);

    var managerReport = _createdReports.Single(
        report => report.Status == CrabLotInspectionReportStatus.Accepted);
    managerReport.InspectorUserId.Should().Be(_managerId);
    managerReport.InspectionAssignmentId.Should().Be(review.Assignment.Id);
    managerReport.RevisionNumber.Should().Be(2);

    // The rejected Staff report remains unchanged as audit history.
    staffReport.InspectorUserId.Should().Be(_staffAId);
    staffReport.RevisionNumber.Should().Be(1);
    staffReport.ActualQuantity.Should().Be(98);
    staffReport.ActualDeadOnArrival.Should().Be(3);
    staffReport.ConditionNotes.Should().Be("Original inspection content.");
    staffReport.EvidenceUrlsJson.Should().Be(originalEvidenceJson);
    staffReport.SubmittedAt.Should().Be(originalSubmittedAt);
    staffReport.Status.Should().Be(CrabLotInspectionReportStatus.ChangesRequested);
    staffReport.ReviewedByUserId.Should().Be(_managerId);
    staffReport.ConcurrencyVersion.Should().Be(1L);

    SetInspectionActor(_staffAId);
    var historicalRead = await _service.GetOwnRejectedInspectionAsync(_lot.LotCode, null);
    historicalRead.Data!.Report.Id.Should().Be(staffReportId);
    SetInspectionActor(_managerId);
    var managerRead = await _service.GetInspectionDetailsAsync(_lot.Id);
    managerRead.Data!.Reports.Should().HaveCount(2);
    managerRead.Data.Reports[0].Id.Should().Be(managerReport.Id);
    managerRead.Data.Reports[1].Id.Should().Be(staffReportId);

    _createdAssignments.Should().ContainSingle();
    _lot.Status.Should().Be(CrabLotStatuses.PendingStocking);
    _lot.ConcurrencyVersion.Should().Be(4u);
    VerifyStaffInspectionPreservedInboundData();

    // Assign, submit Staff report, reject it, then inspect directly as Manager.
    _uow.Verify(
        unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()),
        Times.Exactly(4));
}
// WF05-T04
[Fact]
public async Task StaffInspection_AcceptGood_CompletesAssignmentAndTransitionsLotToPendingStocking()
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
        CrabLotStatuses.PendingStocking);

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
        CrabLotStatuses.PendingStocking);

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
        .Should().Be(CrabLotStatuses.PendingStocking);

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
    [Fact]
    public async Task ManagerAreaConfirmation_AcceptsImmediately_AndLeavesBadForDisposition()
    {
        SetupStaffInspectionAuthorization();
        _lotAreas.Single(x => x.FarmingAreaId == _areaA).PlannedQuantity = 40;
        _lotAreas.Single(x => x.FarmingAreaId == _areaB).PlannedQuantity = 60;
        var tasks = new List<CrabLotAreaInspection>();
        var repo = AuthorizationRepository(() => tasks);
        repo.Setup(x => x.AddAsync(It.IsAny<CrabLotAreaInspection>(), It.IsAny<CancellationToken>()))
            .Callback<CrabLotAreaInspection, CancellationToken>((task, _) =>
            {
                task.Id = Guid.NewGuid();
                tasks.Add(task);
            }).Returns(Task.CompletedTask);
        _uow.Setup(x => x.CrabLotAreaInspections).Returns(repo.Object);
        _uow.SetupSerializableExecution<CrabLotAreaInspection>();
        SetInspectionActor(_managerId);
        var a = await _service.AssignAreaInspectionAsync(_lot.Id, _areaA, new(_managerId, null), default);
        var b = await _service.AssignAreaInspectionAsync(_lot.Id, _areaB, new(_managerId, null), default);
        await _service.ConfirmManagerAreaInspectionAsync(_lot.Id, _areaA,
            new(a.Version, 40, 0, "Good", null, 40, 0, 0), default);
        a.Status.Should().Be("Accepted");
        a.Disposition.Should().Be("Accepted");
        await _service.ConfirmManagerAreaInspectionAsync(_lot.Id, _areaB,
            new(b.Version, 60, 10, "Bad", "Quality", 30, 20, 0), default);
        b.Status.Should().Be("Accepted");
        b.Disposition.Should().BeNull();
        _lot.Status.Should().Be(CrabLotStatuses.Inspecting);
        var duplicate = () => _service.ConfirmManagerAreaInspectionAsync(_lot.Id, _areaB,
            new(b.Version, 60, 10, "Bad", "Quality", 30, 20, 0), default);
        (await duplicate.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(409);
    }

    [Fact]
    public async Task AreaInspections_RequireEachAreaApproval_AndRevokeFormerStaff()
    {
        SetupStaffInspectionAuthorization();
        _lotAreas.Single(x => x.FarmingAreaId == _areaA).PlannedQuantity = 40;
        _lotAreas.Single(x => x.FarmingAreaId == _areaB).PlannedQuantity = 60;
        var tasks = new List<CrabLotAreaInspection>();
        var repo = AuthorizationRepository(() => tasks);
        repo.Setup(x => x.AddAsync(It.IsAny<CrabLotAreaInspection>(), It.IsAny<CancellationToken>()))
            .Callback<CrabLotAreaInspection, CancellationToken>((task, _) =>
            {
                task.Id = Guid.NewGuid();
                tasks.Add(task);
            }).Returns(Task.CompletedTask);
        _uow.Setup(x => x.CrabLotAreaInspections).Returns(repo.Object);
        _uow.SetupSerializableExecution<CrabLotAreaInspection>();

        var first = await _service.AssignAreaInspectionAsync(_lot.Id, _areaA,
            new(_staffAId, null), default);
        var second = await _service.AssignAreaInspectionAsync(_lot.Id, _areaB,
            new(_staffBId, null), default);
        _uow.SetupSerializableExecution<(CrabLotAreaInspection, string)>();
        var notifications = new Mock<INotificationService>();
        var notifyingService = new CrabLotInspectionService(_uow.Object, _currentUser.Object, notifications.Object);
        SetInspectionActor(_staffAId);
        var overCapacity = () => _service.SubmitAreaInspectionAsync(first.Id,
            new(first.Version, 101, 0, "Good", null, 101, 0, 0), default);
        (await overCapacity.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(400);
        var invalidCounts = () => _service.SubmitAreaInspectionAsync(first.Id,
            new(first.Version, 40, 1, "Good", null, 38, 0, 0), default);
        (await invalidCounts.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(400);
        var missingInjuryNotes = () => _service.SubmitAreaInspectionAsync(first.Id,
            new(first.Version, 40, 1, "Good", null, 38, 0, 1), default);
        (await missingInjuryNotes.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(400);
        await notifyingService.SubmitAreaInspectionAsync(first.Id, new(first.Version, 40, 1, "Good", null, 39, 0, 0), default);
        notifications.Verify(x => x.NotifyAsync(NotificationTypeCodes.CrabLotInspectionReportSubmitted,
            It.IsAny<string>(), null, _areaA, null,
            It.Is<IReadOnlyDictionary<string, string?>?>(t => t != null &&
                t["targetId"] == _lot.Id.ToString() && t["taskId"] == first.Id.ToString()),
            It.IsAny<CancellationToken>(),
            It.Is<IReadOnlyCollection<Guid>?>(ids => ids != null && ids.Count == 1 && ids.Contains(_managerId))),
            Times.Once);
        SetInspectionActor(_managerId);
        var reassignSubmitted = () => _service.AssignAreaInspectionAsync(_lot.Id, _areaA,
            new(_managerId, first.Version), default);
        (await reassignSubmitted.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(409);
        first.Status.Should().Be("Submitted");
        await notifyingService.ReviewAreaInspectionAsync(_lot.Id, _areaA, new(first.Version, false, "Recheck counts"), default);
        first.Status.Should().Be("ChangesRequested");
        notifications.Verify(x => x.NotifyAsync(NotificationTypeCodes.CrabLotInspectionReportRejected,
            It.Is<string>(message => message.Contains("Recheck counts")), null, _areaA, null,
            It.IsAny<IReadOnlyDictionary<string, string?>?>(), It.IsAny<CancellationToken>(),
            It.Is<IReadOnlyCollection<Guid>?>(ids => ids != null && ids.Count == 1 && ids.Contains(_staffAId))),
            Times.Once);
        SetInspectionActor(_staffAId);
        var rejectedSubmission = () => notifyingService.SubmitAreaInspectionAsync(first.Id,
            new(first.Version, 40, 1, "Good", null, 39, 0, 0), default);
        (await rejectedSubmission.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(409);
        SetInspectionActor(_managerId);
        await _service.AssignAreaInspectionAsync(_lot.Id, _areaA, new(_managerId, first.Version), default);
        await _service.SubmitManagerAreaInspectionAsync(_lot.Id, _areaA,
            new(first.Version, 40, 1, "Good", null, 39, 0, 0), default);
        await notifyingService.ReviewAreaInspectionAsync(_lot.Id, _areaA, new(first.Version, true, null), default);
        notifications.Verify(x => x.NotifyAsync(NotificationTypeCodes.CrabLotInspectionReportApproved,
            It.IsAny<string>(), null, _areaA, null, It.IsAny<IReadOnlyDictionary<string, string?>?>(),
            It.IsAny<CancellationToken>(),
            It.Is<IReadOnlyCollection<Guid>?>(ids => ids != null && ids.Count == 1 && ids.Contains(_staffAId))),
            Times.Never);
        _lot.Status.Should().Be(CrabLotStatuses.Inspecting);
        await _service.AssignAreaInspectionAsync(_lot.Id, _areaB, new(_managerId, second.Version), default);
        SetInspectionActor(_staffBId);
        var formerStaff = () => _service.SubmitAreaInspectionAsync(second.Id,
            new(second.Version, 60, 0, "Good", null, 60, 0, 0), default);
        (await formerStaff.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(403);
        SetInspectionActor(_managerId);
        await _service.SubmitManagerAreaInspectionAsync(_lot.Id, _areaB,
            new(second.Version, 60, 0, "Good", null, 60, 0, 0), default);
        await _service.ReviewAreaInspectionAsync(_lot.Id, _areaB, new(second.Version, true, null), default);
        _lot.Status.Should().Be(CrabLotStatuses.PendingStocking);
        _createdReports.Should().ContainSingle().Which.ActualQuantity.Should().Be(100);
        _createdReports.Single().ActualDeadOnArrival.Should().Be(1);
    }

    [Fact]
    public async Task AreaDisposition_PartialAcceptance_OnlyAuthorizesAcceptedLiveCount()
    {
        SetupStaffInspectionAuthorization();
        _lotAreas.Single(x => x.FarmingAreaId == _areaA).PlannedQuantity = 40;
        _lotAreas.Single(x => x.FarmingAreaId == _areaB).PlannedQuantity = 60;
        var tasks = new List<CrabLotAreaInspection>();
        var repo = AuthorizationRepository(() => tasks);
        repo.Setup(x => x.AddAsync(It.IsAny<CrabLotAreaInspection>(), It.IsAny<CancellationToken>()))
            .Callback<CrabLotAreaInspection, CancellationToken>((task, _) =>
            {
                task.Id = Guid.NewGuid();
                tasks.Add(task);
            }).Returns(Task.CompletedTask);
        _uow.Setup(x => x.CrabLotAreaInspections).Returns(repo.Object);
        _uow.SetupSerializableExecution<CrabLotAreaInspection>();
        _uow.SetupSerializableExecution<(CrabLotAreaInspection, string)>();
        _uow.SetupSerializableExecution<(CrabLotAreaInspection, List<CrabLotAreaInspection>, string)>();
        SetInspectionActor(_managerId);
        var a = await _service.AssignAreaInspectionAsync(_lot.Id, _areaA, new(_managerId, null), default);
        var b = await _service.AssignAreaInspectionAsync(_lot.Id, _areaB, new(_managerId, null), default);
        await _service.SubmitManagerAreaInspectionAsync(_lot.Id, _areaA,
            new(a.Version, 40, 0, "Good", null, 40, 0, 0), default);
        await _service.ReviewAreaInspectionAsync(_lot.Id, _areaA, new(a.Version, true, null), default);
        await _service.SubmitManagerAreaInspectionAsync(_lot.Id, _areaB,
            new(b.Version, 60, 10, "Bad", "Quality", 30, 20, 0), default);
        await _service.ReviewAreaInspectionAsync(_lot.Id, _areaB, new(b.Version, true, null), default);
        _lot.Status.Should().Be(CrabLotStatuses.Inspecting);
        var invalid = () => _service.DecideAreaInspectionAsync(_lot.Id, _areaB,
            new(b.Version, "Partial", 51, "Quality"), default);
        (await invalid.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(400);
        await _service.DecideAreaInspectionAsync(_lot.Id, _areaB,
            new(b.Version, "Partial", 30, "Quality"), default);
        b.AcceptedLiveQuantity.Should().Be(30);
        _lot.Status.Should().Be(CrabLotStatuses.PendingStocking);
        _createdReports.Should().ContainSingle().Which.ActualLiveQuantity.Should().Be(70);
    }

    [Fact]
    public async Task AreaReassignment_NotifiesPreviousAndNewStaff_AndSkipsManagerRecipient()
    {
        SetupStaffInspectionAuthorization();
        _lotAreas.Single(x => x.FarmingAreaId == _areaA).PlannedQuantity = 40;
        _lotAreas.Single(x => x.FarmingAreaId == _areaB).PlannedQuantity = 60;
        var tasks = new List<CrabLotAreaInspection>();
        var repo = AuthorizationRepository(() => tasks);
        repo.Setup(x => x.AddAsync(It.IsAny<CrabLotAreaInspection>(), It.IsAny<CancellationToken>()))
            .Callback<CrabLotAreaInspection, CancellationToken>((task, _) => tasks.Add(task))
            .Returns(Task.CompletedTask);
        _uow.Setup(x => x.CrabLotAreaInspections).Returns(repo.Object);
        _uow.SetupSerializableExecution<CrabLotAreaInspection>();
        var notifications = new Mock<INotificationService>();
        notifications.Setup(x => x.NotifyAsync(It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<Guid?>(), It.IsAny<Guid?>(), It.IsAny<string?>(),
            It.IsAny<IReadOnlyDictionary<string, string?>?>(), It.IsAny<CancellationToken>(),
            It.IsAny<IReadOnlyCollection<Guid>?>())).Returns(Task.CompletedTask);
        var service = new CrabLotInspectionService(_uow.Object, _currentUser.Object, notifications.Object);
        var task = await service.AssignAreaInspectionAsync(_lot.Id, _areaA, new(_staffAId, null), default);
        await service.AssignAreaInspectionAsync(_lot.Id, _areaA, new(_managerId, task.Version), default);
        notifications.Verify(x => x.NotifyAsync(NotificationTypeCodes.AssignmentChanged, It.IsAny<string>(),
            null, _areaA, null,
            It.Is<IReadOnlyDictionary<string, string?>?>(t => t != null &&
                t["targetType"] == "crab_lot_area_inspection_revoked"),
            It.IsAny<CancellationToken>(),
            It.Is<IReadOnlyCollection<Guid>?>(ids => ids != null && ids.Count == 1 && ids.Contains(_staffAId))),
            Times.Once);
        notifications.Verify(x => x.NotifyAsync(NotificationTypeCodes.AssignmentAssigned, It.IsAny<string>(),
            null, _areaA, null, It.IsAny<IReadOnlyDictionary<string, string?>?>(),
            It.IsAny<CancellationToken>(), It.Is<IReadOnlyCollection<Guid>?>(ids =>
                ids != null && ids.Count == 1 && ids.Contains(_managerId))), Times.Never);
    }
}

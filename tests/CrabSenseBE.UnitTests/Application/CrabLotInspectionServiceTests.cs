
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
}


using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using Npgsql;
using Xunit;

namespace CrabSenseBE.UnitTests.Infrastructure;

/// <summary>
/// Enables WF-01 stocking integration tests only when
/// an explicitly configured isolated database is available.
/// </summary>
public sealed class Wf06PostgresFactAttribute : FactAttribute
{
    public Wf06PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(
            Environment.GetEnvironmentVariable(
                "CRABSENSE_WF06_TEST_DB")))
        {
            Skip =
                "Requires the isolated WF-06 PostgreSQL database.";
        }
    }
}

/// <summary>
/// Critical PostgreSQL integration coverage for
/// WF-01 independent stocking authorization.
///
/// Uses real relational persistence and production
/// application services.
///
/// Never uses an application or shared database.
/// </summary>
public sealed class Wf01StockingPostgresTests
{
    private const string ConnectionVariable =
    "CRABSENSE_WF06_TEST_DB";

private const string ExecutionProfileVariable =
    "CRABSENSE_WF06_TEST_PROFILE";

private const string ClusterDirectoryVariable =
    "CRABSENSE_WF06_TEST_CLUSTER";

private const string ExpectedHost =
    "127.0.0.1";

private const string LocalProfile =
    "Local";

private const string CiProfile =
    "CI";

private const int LocalPort =
    55432;

private const int CiPort =
    55440;

private const string LocalDatabase =
    "crabsense_wf06_integration";

private const string CiDatabase =
    "crabsense_wf06_ci";

private const string LocalUsername =
    "crabsense_test";

private const string CiUsername =
    "postgres";

private const string LocalClusterDirectory =
    @"D:\Crab\CrabSense-WF06-PG\data";



    private const string StockingMigration =
        "20261202103129_ReconcileCrabLotStockingAssignmentSchema";

    private const string AssignAuditAction =
        "AssignCrabLotStocking";

    private const string ReassignAuditAction =
        "ReassignCrabLotStocking";

    private const string StartAuditAction =
        "StartCrabLotStocking";

    private const int DeclaredQuantity =
        10;

    private const int DeclaredDeadOnArrival =
        1;

    private const int ActualQuantity =
        8;

    private const int ActualDeadOnArrival =
        2;

    private const int TargetQuantity =
        ActualQuantity - ActualDeadOnArrival;

    private static readonly DateTime OriginalTimestamp =
        new(
            2026,
            1,
            1,
            8,
            0,
            0,
            DateTimeKind.Utc);


/// <summary>
/// CT-03:
/// Verifies real PostgreSQL stocking persistence,
/// current Staff authorization, capacity revalidation,
/// timestamp integrity and closure protection.
/// </summary>
[Wf06PostgresFact]
public async Task
    StartStocking_PersistsCanonicalTimestampsAndPreventsPrematureClosure()
{
    using var timeout =
        new CancellationTokenSource(
            TimeSpan.FromSeconds(120));

    var ct = timeout.Token;

    // ========================================
    // CT-03.1
    // Seed an independent canonical scenario
    // and persist the initial assignment.
    // ========================================

    var scenario =
        await SeedScenarioAsync(ct);

    var initialAssignment =
        await AssignToStaffAAsync(
            scenario,
            ct);

    var assignmentId =
        initialAssignment.Assignment.Id;

    var initialLotVersion =
        initialAssignment.LotConcurrencyVersion;

    var initialAssignmentVersion =
        initialAssignment.Assignment
            .ConcurrencyVersion;

    Assert.Equal(
        2u,
        initialLotVersion);

    Assert.Equal(
        0L,
        initialAssignmentVersion);

    Assert.Equal(
        TargetQuantity,
        initialAssignment.Assignment
            .TargetQuantity);

    Assert.Equal(
        "Assigned",
        initialAssignment.Assignment.Status);

    Assert.Null(
        initialAssignment.StockedAt);

    Assert.Null(
        initialAssignment.Assignment.StartedAt);

    // Verify committed initial assignment
    // using a completely fresh context.
    await using (var db = CreateContext())
    {
        var lot =
            await db.Set<CrabLot>()
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.Id ==
                        scenario.LotId,
                    ct);

        var assignment =
            await db.Set<CrabLotStockingAssignment>()
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.CrabLotId ==
                        scenario.LotId,
                    ct);

        Assert.Equal(
            assignmentId,
            assignment.Id);

        Assert.Equal(
            scenario.InspectionReportId,
            assignment.InspectionReportId);

        Assert.Equal(
            scenario.StaffAId,
            assignment.AssignedStaffUserId);

        Assert.Equal(
            scenario.AreaAId,
            assignment.FarmingAreaId);

        Assert.Equal(
            CrabLotStockingAssignmentStatus.Assigned,
            assignment.Status);

        Assert.Equal(
            CrabLotStatuses.Allocating,
            lot.Status);

        Assert.Null(lot.StockedAt);

        Assert.Null(lot.ClosedAt);

        Assert.Null(assignment.StartedAt);

        Assert.Equal(
            initialLotVersion,
            lot.ConcurrencyVersion);

        Assert.Equal(
            initialAssignmentVersion,
            assignment.ConcurrencyVersion);

        Assert.Equal(
            assignment.AssignedAt,
            lot.UpdatedAt);
    }

    var startRequest =
        new StartCrabLotStockingRequest
        {
            ExpectedLotVersion =
                initialLotVersion,

            ExpectedAssignmentVersion =
                initialAssignmentVersion
        };

    // ========================================
    // CT-03.2
    // A different Staff must not start
    // the currently assigned stocking task.
    // ========================================

    var beforeUnauthorizedStart =
        await CaptureStateAsync(
            scenario,
            ct);

    await using (var db = CreateContext())
    {
        var service =
            CreateStockingService(
                db,
                scenario.StaffCId);

        var exception =
            await Assert.ThrowsAsync<AppException>(
                () =>
                    service.StartStockingAsync(
                        scenario.LotId,
                        startRequest,
                        ct));

        Assert.Equal(
            403,
            exception.StatusCode);

        Assert.Null(
            db.Database.CurrentTransaction);
    }

    Assert.Equal(
        beforeUnauthorizedStart,
        await CaptureStateAsync(
            scenario,
            ct));

    // ========================================
    // CT-03.3
    // Physical capacity may change after
    // assignment because no boxes are reserved.
    //
    // Occupy one of the six execution-area
    // boxes, leaving only five available.
    // ========================================

    var blockedBoxId =
        scenario.AreaABoxIds.First();

    await using (var db = CreateContext())
    {
        var box =
            await db.Set<Box>()
                .SingleAsync(
                    item =>
                        item.Id == blockedBoxId,
                    ct);

        box.Status = "Occupied";

        box.IsOccupied = true;

        await db.SaveChangesAsync(ct);
    }

    var beforeCapacityRejection =
        await CaptureStateAsync(
            scenario,
            ct);

    await using (var db = CreateContext())
    {
        var service =
            CreateStockingService(
                db,
                scenario.StaffAId);

        var exception =
            await Assert.ThrowsAsync<AppException>(
                () =>
                    service.StartStockingAsync(
                        scenario.LotId,
                        startRequest,
                        ct));

        Assert.Equal(
            409,
            exception.StatusCode);

        Assert.Contains(
            "Insufficient stocking capacity",
            exception.Message);

        Assert.Contains(
            "Required: 6",
            exception.Message);

        Assert.Contains(
            "Available: 5",
            exception.Message);

        Assert.Null(
            db.Database.CurrentTransaction);
    }

    // The rejected StartStocking operation
    // must not modify committed state.
    Assert.Equal(
        beforeCapacityRejection,
        await CaptureStateAsync(
            scenario,
            ct));

    // Restore physical capacity before
    // the successful StartStocking request.
    await using (var db = CreateContext())
    {
        var box =
            await db.Set<Box>()
                .SingleAsync(
                    item =>
                        item.Id == blockedBoxId,
                    ct);

        box.Status = "Empty";

        box.IsOccupied = false;

        await db.SaveChangesAsync(ct);
    }

    // ========================================
    // CT-03.4
    // The currently assigned Staff starts
    // stocking using the original valid
    // concurrency versions.
    // ========================================

    CrabLotStockingOperationDto started;

    await using (var db = CreateContext())
    {
        var service =
            CreateStockingService(
                db,
                scenario.StaffAId);

        var response =
            await service.StartStockingAsync(
                scenario.LotId,
                startRequest,
                ct);

        Assert.True(response.Success);

        Assert.NotNull(response.Data);

        started = response.Data!;

        Assert.True(started.Changed);

        Assert.Equal(
            assignmentId,
            started.Assignment.Id);

        Assert.Equal(
            "InProgress",
            started.Assignment.Status);

        Assert.Equal(
            CrabLotStatuses.Allocating,
            started.LotStatus);

        Assert.NotNull(
            started.StockedAt);

        Assert.NotNull(
            started.Assignment.StartedAt);

        Assert.Equal(
            started.StockedAt,
            started.Assignment.StartedAt);

        Assert.Equal(
            initialLotVersion + 1u,
            started.LotConcurrencyVersion);

        Assert.Equal(
            initialAssignmentVersion + 1L,
            started.Assignment.ConcurrencyVersion);

        Assert.Equal(
            TargetQuantity,
            started.Capacity.TargetQuantity);

        Assert.Equal(
            6,
            started.Capacity.AvailableBoxCount);

        Assert.True(
            started.Capacity.HasSufficientCapacity);

        Assert.False(
            started.Capacity.IsReservation);

        Assert.Null(
            started.ClosedAt);

        Assert.Null(
            db.Database.CurrentTransaction);
    }

    // ========================================
    // CT-03.5 / CT-03.6
    // Verify persisted lifecycle timestamps
    // and versions using a fresh DbContext.
    // ========================================

    DateTime persistedStartedAt;

    uint persistedLotVersion;

    long persistedAssignmentVersion;

    await using (var db = CreateContext())
    {
        var lot =
            await db.Set<CrabLot>()
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.Id ==
                        scenario.LotId,
                    ct);

        var assignment =
            await db.Set<CrabLotStockingAssignment>()
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.CrabLotId ==
                        scenario.LotId,
                    ct);

        Assert.Equal(
            assignmentId,
            assignment.Id);

        Assert.Equal(
            scenario.InspectionReportId,
            assignment.InspectionReportId);

        Assert.Equal(
            scenario.ManagerId,
            assignment.AssignedByUserId);

        Assert.Equal(
            scenario.StaffAId,
            assignment.AssignedStaffUserId);

        Assert.Equal(
            scenario.AreaAId,
            assignment.FarmingAreaId);

        Assert.Equal(
            TargetQuantity,
            assignment.TargetQuantity);

        Assert.Equal(
            CrabLotStockingAssignmentStatus.InProgress,
            assignment.Status);

        Assert.Equal(
            CrabLotStatuses.Allocating,
            lot.Status);

        Assert.NotNull(
            assignment.StartedAt);

        Assert.NotNull(
            assignment.UpdatedAt);

        Assert.NotNull(
            lot.StockedAt);

        Assert.NotNull(
            lot.UpdatedAt);

        persistedStartedAt =
            assignment.StartedAt!.Value;

        // All four persisted timestamps must
        // represent the same operation instant.
        Assert.Equal(
            persistedStartedAt,
            lot.StockedAt!.Value);

        Assert.Equal(
            persistedStartedAt,
            assignment.UpdatedAt!.Value);

        Assert.Equal(
            persistedStartedAt,
            lot.UpdatedAt!.Value);

        Assert.Equal(
            DateTimeKind.Utc,
            persistedStartedAt.Kind);

        Assert.Equal(
            DateTimeKind.Utc,
            lot.StockedAt.Value.Kind);

        Assert.Equal(
            DateTimeKind.Utc,
            assignment.UpdatedAt.Value.Kind);

        Assert.Equal(
            DateTimeKind.Utc,
            lot.UpdatedAt.Value.Kind);

        Assert.True(
            persistedStartedAt >=
            assignment.AssignedAt);

        // PostgreSQL stores timestamps at
        // microsecond precision. Allow the
        // response timestamp to lose only
        // sub-microsecond .NET tick precision.
        var responseTimestamp =
            started.StockedAt!.Value;

        var precisionDifference =
            Math.Abs(
                responseTimestamp.Ticks -
                persistedStartedAt.Ticks);

        Assert.InRange(
            precisionDifference,
            0L,
            9L);

        persistedLotVersion =
            lot.ConcurrencyVersion;

        persistedAssignmentVersion =
            assignment.ConcurrencyVersion;

        Assert.Equal(
            initialLotVersion + 1u,
            persistedLotVersion);

        Assert.Equal(
            initialAssignmentVersion + 1L,
            persistedAssignmentVersion);

        Assert.Equal(
            DeclaredQuantity,
            lot.Quantity);

        Assert.Equal(
            DeclaredDeadOnArrival,
            lot.DeadOnArrival);

        Assert.Null(lot.ClosedAt);
    }

    // Capture the committed successful
    // StartStocking state before executing
    // any prohibited operations.
    var startedState =
        await CaptureStateAsync(
            scenario,
            ct);

    // ========================================
    // CT-03.7
    // Duplicate StartStocking must fail,
    // even with current concurrency versions.
    // ========================================

    await using (var db = CreateContext())
    {
        var service =
            CreateStockingService(
                db,
                scenario.StaffAId);

        var exception =
            await Assert.ThrowsAsync<AppException>(
                () =>
                    service.StartStockingAsync(
                        scenario.LotId,
                        new StartCrabLotStockingRequest
                        {
                            ExpectedLotVersion =
                                persistedLotVersion,

                            ExpectedAssignmentVersion =
                                persistedAssignmentVersion
                        },
                        ct));

        Assert.Equal(
            409,
            exception.StatusCode);

        Assert.Null(
            db.Database.CurrentTransaction);
    }

    Assert.Equal(
        startedState,
        await CaptureStateAsync(
            scenario,
            ct));

    // ========================================
    // CT-03.8
    // Reassignment must not be allowed
    // after stocking has actually started.
    // ========================================

    await using (var db = CreateContext())
    {
        var service =
            CreateStockingService(
                db,
                scenario.ManagerId);

        var exception =
            await Assert.ThrowsAsync<AppException>(
                () =>
                    service.ReassignStockingAsync(
                        scenario.LotId,
                        new ReassignCrabLotStockingRequest
                        {
                            StaffUserId =
                                scenario.StaffBId,

                            FarmingAreaId =
                                scenario.AreaBId,

                            ExpectedLotVersion =
                                persistedLotVersion,

                            ExpectedAssignmentVersion =
                                persistedAssignmentVersion,

                            Notes =
                                "Invalid reassignment after start"
                        },
                        ct));

        Assert.Equal(
            409,
            exception.StatusCode);

        Assert.Null(
            db.Database.CurrentTransaction);
    }

    Assert.Equal(
        startedState,
        await CaptureStateAsync(
            scenario,
            ct));

    // ========================================
    // CT-03.9
    // The responsible Manager cannot close
    // a lot whose stocking task is InProgress.
    //
    // StockedAt alone must not authorize
    // closure of an unfinished workflow.
    // ========================================

    await using (var db = CreateContext())
    {
        var currentUser =
            CreateCurrentUser(
                scenario.ManagerId);

        var imageStorage =
            Mock.Of<IPublicImageStorage>();

        var farmLotService =
            new FarmLotService(
                new UnitOfWork(db),
                imageStorage,
                currentUser.Object);

        var exception =
            await Assert.ThrowsAsync<AppException>(
                () =>
                    farmLotService.CloseLotAsync(
                        scenario.LotId,
                        new CloseCrabLotRequest(
                            ClosedAt:
                                persistedStartedAt
                                    .AddMinutes(1)),
                        ct));

        Assert.Equal(
    409,
    exception.StatusCode);

Assert.Contains(
    "its stocking assignment is unfinished.",
    exception.Message);
    }

    Assert.Equal(
        startedState,
        await CaptureStateAsync(
            scenario,
            ct));

    // ========================================
    // CT-03.10
    // StartStocking must not unlock the
    // legacy crab registration mechanism.
    //
    // Dedicated crab registration belongs
    // to STEP 07, not STEP 06.
    // ========================================

    await using (var db = CreateContext())
    {
        var uow =
            new UnitOfWork(db);

        var exception =
            await Assert.ThrowsAsync<AppException>(
                () =>
                    CrabLotRegistrationGuard
                        .EnsureCanRegisterAsync(
                            uow,
                            scenario.LotId,
                            1,
                            ct));

        Assert.Equal(
            409,
            exception.StatusCode);

                Assert.Contains(
            "Canonical crab lot registration must use " +
            "the dedicated stocking registration endpoint.",
            exception.Message);
    }

    Assert.Equal(
        startedState,
        await CaptureStateAsync(
            scenario,
            ct));

    // ========================================
    // CT-03.11
    // Post-start details and task listing
    // remain available to authorized actors.
    // ========================================

    foreach (var actorId in new[]
    {
        scenario.ManagerId,
        scenario.StaffAId
    })
    {
        await using var db =
            CreateContext();

        var service =
            CreateStockingService(
                db,
                actorId);

        var details =
            await service.GetStockingDetailsAsync(
                scenario.LotId,
                ct);

        Assert.True(details.Success);

        Assert.NotNull(details.Data);

        Assert.Equal(
            assignmentId,
            details.Data!.Assignment.Id);

        Assert.Equal(
            "InProgress",
            details.Data.Assignment.Status);

        Assert.Equal(
            persistedStartedAt,
            details.Data.StockedAt);

        Assert.Equal(
            persistedStartedAt,
            details.Data.Assignment.StartedAt);

        Assert.Equal(
            persistedLotVersion,
            details.Data.LotConcurrencyVersion);

        Assert.Equal(
            persistedAssignmentVersion,
            details.Data.Assignment
                .ConcurrencyVersion);

        var tasks =
            await service.GetStockingTasksAsync(ct);

        Assert.True(tasks.Success);

        Assert.NotNull(tasks.Data);

        var task =
            Assert.Single(tasks.Data!);

        Assert.Equal(
            assignmentId,
            task.AssignmentId);

        Assert.Equal(
            "InProgress",
            task.AssignmentStatus);

        Assert.Null(
            db.Database.CurrentTransaction);
    }

    Assert.Equal(
        startedState,
        await CaptureStateAsync(
            scenario,
            ct));

    // ========================================
    // CT-03.12
    // Final database-level mutation boundaries.
    // ========================================

    await using (var db = CreateContext())
    {
        var lot =
            await db.Set<CrabLot>()
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.Id ==
                        scenario.LotId,
                    ct);

        var assignments =
            await db.Set<CrabLotStockingAssignment>()
                .AsNoTracking()
                .Where(
                    item =>
                        item.CrabLotId ==
                        scenario.LotId)
                .ToListAsync(ct);

        var assignment =
            Assert.Single(assignments);

        Assert.Equal(
            CrabLotStockingAssignmentStatus.InProgress,
            assignment.Status);

        Assert.Equal(
            CrabLotStatuses.Allocating,
            lot.Status);

        Assert.Null(lot.ClosedAt);

        Assert.Equal(
            persistedStartedAt,
            assignment.StartedAt);

        Assert.Equal(
            persistedStartedAt,
            lot.StockedAt);

        Assert.Equal(
            persistedLotVersion,
            lot.ConcurrencyVersion);

        Assert.Equal(
            persistedAssignmentVersion,
            assignment.ConcurrencyVersion);

        // Exactly two committed workflow
        // mutation audit records.
        var logs =
            await db.OperationLogs
                .AsNoTracking()
                .Where(
                    item =>
                        item.EntityId ==
                        scenario.LotId &&
                        item.EntityType ==
                        nameof(CrabLot))
                .ToListAsync(ct);

        Assert.Equal(
            2,
            logs.Count);

        var assignmentAudit =
            Assert.Single(
                logs.Where(
                    log =>
                        log.Action ==
                        AssignAuditAction));

        Assert.Equal(
            scenario.ManagerId,
            assignmentAudit.UserId);

        var startAudit =
            Assert.Single(
                logs.Where(
                    log =>
                        log.Action ==
                        StartAuditAction));

        Assert.Equal(
            scenario.StaffAId,
            startAudit.UserId);

        Assert.False(
            string.IsNullOrWhiteSpace(
                assignmentAudit.Details));

        Assert.False(
            string.IsNullOrWhiteSpace(
                startAudit.Details));

        Assert.Contains(
            assignmentId.ToString(),
            startAudit.Details!);

        Assert.DoesNotContain(
            logs,
            log =>
                log.Action ==
                ReassignAuditAction);

        // Neither assignment nor StartStocking
        // may reserve boxes or register crabs.
        var boxIds =
            scenario.AreaABoxIds
                .Concat(
                    scenario.AreaBBoxIds)
                .ToArray();

        var boxes =
            await db.Set<Box>()
                .AsNoTracking()
                .Where(
                    box =>
                        boxIds.Contains(box.Id))
                .ToListAsync(ct);

        Assert.Equal(
            14,
            boxes.Count);

        Assert.All(
            boxes,
            box =>
            {
                Assert.False(
                    box.IsOccupied);

                Assert.Equal(
                    "Empty",
                    box.Status);
            });

        Assert.False(
            await db.Set<Crab>()
                .AnyAsync(
                    crab =>
                        crab.CrabLotId ==
                        scenario.LotId,
                    ct));

        Assert.False(
            await db.Set<CrabBoxAllocation>()
                .AnyAsync(
                    allocation =>
                        boxIds.Contains(
                            allocation.BoxId),
                    ct));

        // Canonical accepted inspection evidence
        // must remain unchanged.
        var inspection =
            await db.Set<CrabLotInspectionAssignment>()
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.Id ==
                        scenario.InspectionAssignmentId,
                    ct);

        var report =
            await db.Set<CrabLotInspectionReport>()
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.Id ==
                        scenario.InspectionReportId,
                    ct);

        Assert.Equal(
            CrabLotInspectionAssignmentStatus.Completed,
            inspection.Status);

        Assert.Equal(
            CrabLotInspectionReportStatus.Accepted,
            report.Status);

        Assert.Equal(
            CrabLotInspectionResult.Good,
            report.Result);

        Assert.Equal(
            ActualQuantity,
            report.ActualQuantity);

        Assert.Equal(
            ActualDeadOnArrival,
            report.ActualDeadOnArrival);

        Assert.Equal(
            TargetQuantity,
            report.ActualLiveQuantity);

        Assert.Equal(
            0L,
            inspection.ConcurrencyVersion);

        Assert.Equal(
            0L,
            report.ConcurrencyVersion);
    }
}


/// <summary>
/// CT-05:
/// Verifies deterministic concurrent assignment,
/// database uniqueness, atomic rollback and recovery
/// using the real PostgreSQL provider.
/// </summary>
[Wf06PostgresFact]
public async Task
    AssignStocking_ConcurrentRequestsAndPersistenceFailureRemainAtomic()
{
    using var timeout =
        new CancellationTokenSource(
            TimeSpan.FromSeconds(180));

    var ct = timeout.Token;

    // ========================================
    // SCENARIO A
    // Concurrent assignment and uniqueness.
    // ========================================

    var concurrentScenario =
        await SeedScenarioAsync(ct);

    const uint initialLotVersion = 1u;

    var barrier =
        new ConcurrentSaveBarrierInterceptor();

    // ========================================
    // CT-05.1
    // Start two independent requests against
    // the same lot and expected concurrency
    // version.
    // ========================================

    var requestA =
        ExecuteConcurrentAssignmentAsync(
            concurrentScenario,
            concurrentScenario.StaffAId,
            concurrentScenario.AreaAId,
            initialLotVersion,
            barrier,
            ct);

    var requestB =
        ExecuteConcurrentAssignmentAsync(
            concurrentScenario,
            concurrentScenario.StaffBId,
            concurrentScenario.AreaBId,
            initialLotVersion,
            barrier,
            ct);

    var outcomes =
        await Task.WhenAll(
            requestA,
            requestB);

    // Both requests must actually reach
    // the relational persistence boundary.
    Assert.Equal(
        2,
        barrier.ArrivalCount);

    // ========================================
    // CT-05.2
    // Exactly one successful request and
    // exactly one expected concurrency conflict.
    // ========================================

    var winner =
        Assert.Single(
            outcomes.Where(
                outcome =>
                    outcome.Succeeded));

    var loser =
        Assert.Single(
            outcomes.Where(
                outcome =>
                    !outcome.Succeeded));

    Assert.NotNull(
        winner.Operation);

    Assert.Null(
        winner.Conflict);

    Assert.Null(
        loser.Operation);

    Assert.NotNull(
        loser.Conflict);

    Assert.Equal(
        409,
        loser.Conflict!.StatusCode);

    var successfulOperation =
        winner.Operation!;

    Assert.True(
        successfulOperation.Changed);

    Assert.Equal(
        concurrentScenario.LotId,
        successfulOperation.CrabLotId);

    Assert.Equal(
        initialLotVersion + 1u,
        successfulOperation.LotConcurrencyVersion);

    Assert.Equal(
        winner.StaffUserId,
        successfulOperation.Assignment
            .AssignedStaffUserId);

    Assert.Equal(
        winner.FarmingAreaId,
        successfulOperation.Assignment
            .FarmingAreaId);

    Assert.Equal(
        TargetQuantity,
        successfulOperation.Assignment
            .TargetQuantity);

    Assert.Equal(
        0L,
        successfulOperation.Assignment
            .ConcurrencyVersion);

    Assert.False(
        successfulOperation.Capacity
            .IsReservation);

    Guid persistedAssignmentId;

    // ========================================
    // CT-05.3 / CT-05.4 / CT-05.5
    // Verify actual committed database state.
    // ========================================

    await using (var db = CreateContext())
    {
        var lot =
            await db.Set<CrabLot>()
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.Id ==
                        concurrentScenario.LotId,
                    ct);

        var assignments =
            await db.Set<CrabLotStockingAssignment>()
                .AsNoTracking()
                .Where(
                    item =>
                        item.CrabLotId ==
                        concurrentScenario.LotId)
                .ToListAsync(ct);

        var assignment =
            Assert.Single(assignments);

        persistedAssignmentId =
            assignment.Id;

        Assert.Equal(
            successfulOperation.Assignment.Id,
            persistedAssignmentId);

        Assert.Equal(
            concurrentScenario.InspectionReportId,
            assignment.InspectionReportId);

        Assert.Equal(
            concurrentScenario.ManagerId,
            assignment.AssignedByUserId);

        Assert.Equal(
            winner.StaffUserId,
            assignment.AssignedStaffUserId);

        Assert.Equal(
            winner.FarmingAreaId,
            assignment.FarmingAreaId);

        Assert.Equal(
            TargetQuantity,
            assignment.TargetQuantity);

        Assert.Equal(
            CrabLotStockingAssignmentStatus.Assigned,
            assignment.Status);

        Assert.Equal(
            0L,
            assignment.ConcurrencyVersion);

        Assert.Equal(
            initialLotVersion + 1u,
            lot.ConcurrencyVersion);

        Assert.Equal(
            CrabLotStatuses.Allocating,
            lot.Status);

        Assert.Null(lot.StockedAt);

        Assert.Null(lot.ClosedAt);

        Assert.Null(assignment.StartedAt);

        Assert.Equal(
            assignment.AssignedAt,
            lot.UpdatedAt);

        // Only the winning transaction may
        // persist a stocking mutation audit.
        var logs =
            await db.OperationLogs
                .AsNoTracking()
                .Where(
                    log =>
                        log.EntityId ==
                        concurrentScenario.LotId &&
                        log.EntityType ==
                        nameof(CrabLot))
                .ToListAsync(ct);

        var audit =
            Assert.Single(logs);

        Assert.Equal(
            AssignAuditAction,
            audit.Action);

        Assert.Equal(
            concurrentScenario.ManagerId,
            audit.UserId);

        Assert.False(
            string.IsNullOrWhiteSpace(
                audit.Details));

        Assert.Contains(
            persistedAssignmentId.ToString(),
            audit.Details!);

        Assert.Contains(
            winner.StaffUserId.ToString(),
            audit.Details!);
    }

    // ========================================
    // CT-05.6
    // Independently verify the actual database
    // unique constraint.
    //
    // Application concurrency protection and
    // the database uniqueness constraint are
    // separate guarantees.
    // ========================================

    var beforeDuplicateInsertion =
        await CaptureStateAsync(
            concurrentScenario,
            ct);

    await using (var db = CreateContext())
    {
        var lot =
            await db.Set<CrabLot>()
                .SingleAsync(
                    item =>
                        item.Id ==
                        concurrentScenario.LotId,
                    ct);

        var inspection =
            await db.Set<CrabLotInspectionAssignment>()
                .SingleAsync(
                    item =>
                        item.Id ==
                        concurrentScenario
                            .InspectionAssignmentId,
                    ct);

        var report =
            await db.Set<CrabLotInspectionReport>()
                .SingleAsync(
                    item =>
                        item.Id ==
                        concurrentScenario
                            .InspectionReportId,
                    ct);

        // Create a structurally valid assignment
        // with a different identity for the
        // already-assigned crab lot.
        //
        // Intentionally bypass only the
        // application uniqueness check to test
        // the database constraint independently.
        var duplicate =
            CrabLotStockingAssignment
                .CreateAssigned(
                    lot,
                    inspection,
                    report,
                    loser.FarmingAreaId,
                    concurrentScenario.ManagerId,
                    loser.StaffUserId,
                    DateTime.UtcNow,
                    notes:
                        "Database uniqueness verification");

        Assert.NotEqual(
            persistedAssignmentId,
            duplicate.Id);

        db.Set<CrabLotStockingAssignment>()
            .Add(duplicate);

        var exception =
            await Assert.ThrowsAsync<
                DbUpdateException>(
                    () =>
                        db.SaveChangesAsync(ct));

        var postgresException =
            Assert.IsType<PostgresException>(
                exception.InnerException);

        Assert.Equal(
            PostgresErrorCodes.UniqueViolation,
            postgresException.SqlState);

        Assert.Equal(
            "be",
            postgresException.SchemaName);

        Assert.Equal(
            "UX_CrabLotStockingAssignments_CrabLotId",
            postgresException.ConstraintName);
    }

    Assert.Equal(
        beforeDuplicateInsertion,
        await CaptureStateAsync(
            concurrentScenario,
            ct));

    // ========================================
    // SCENARIO B
    // Persistence failure and atomic rollback.
    // ========================================

    var rollbackScenario =
        await SeedScenarioAsync(ct);

    var beforeFailure =
        await CaptureStateAsync(
            rollbackScenario,
            ct);

    var failureInterceptor =
        new FailAfterSaveInterceptor();

    // ========================================
    // CT-05.7
    // Inject failure after actual SQL writes
    // have completed, but before transaction
    // commit.
    // ========================================

    await using (
        var db =
            CreateContext(failureInterceptor))
    {
        var service =
            CreateStockingService(
                db,
                rollbackScenario.ManagerId);

        var request =
            new AssignCrabLotStockingRequest
            {
                StaffUserId =
                    rollbackScenario.StaffAId,

                FarmingAreaId =
                    rollbackScenario.AreaAId,

                ExpectedLotVersion =
                    initialLotVersion,

                Notes =
                    "Injected rollback scenario"
            };

        var exception =
            await Assert.ThrowsAsync<
                InvalidOperationException>(
                    () =>
                        service.AssignStockingAsync(
                            rollbackScenario.LotId,
                            request,
                            ct));

        // The failure must be the specific
        // injected exception, not an unrelated
        // validation or persistence error.
        Assert.Same(
            failureInterceptor.Failure,
            exception);

        Assert.Equal(
            1,
            failureInterceptor.CompletedSaveCount);

        // Assignment creation, lot update,
        // and operation audit must have reached
        // actual relational persistence.
        Assert.True(
            failureInterceptor.AffectedEntries >= 3);

        Assert.True(
            failureInterceptor
                .ObservedActiveTransaction);

        Assert.Null(
            db.Database.CurrentTransaction);

        Assert.Empty(
            db.ChangeTracker.Entries());
    }

    // ========================================
    // CT-05.8 / CT-05.9
    // Compare the actual committed state
    // before and after the failed mutation.
    // ========================================

    var afterFailure =
        await CaptureStateAsync(
            rollbackScenario,
            ct);

    Assert.Equal(
        beforeFailure,
        afterFailure);

    await using (var db = CreateContext())
    {
        var lot =
            await db.Set<CrabLot>()
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.Id ==
                        rollbackScenario.LotId,
                    ct);

        Assert.Equal(
            initialLotVersion,
            lot.ConcurrencyVersion);

        Assert.Equal(
            CrabLotStatuses.Allocating,
            lot.Status);

        Assert.Null(lot.StockedAt);

        Assert.Null(lot.ClosedAt);

        Assert.False(
            await db.Set<CrabLotStockingAssignment>()
                .AnyAsync(
                    assignment =>
                        assignment.CrabLotId ==
                        rollbackScenario.LotId,
                    ct));

        Assert.False(
            await db.OperationLogs
                .AnyAsync(
                    log =>
                        log.EntityId ==
                        rollbackScenario.LotId &&
                        log.EntityType ==
                        nameof(CrabLot),
                    ct));

        Assert.False(
            await db.Set<Crab>()
                .AnyAsync(
                    crab =>
                        crab.CrabLotId ==
                        rollbackScenario.LotId,
                    ct));
    }

    // ========================================
    // CT-05.10
    // A legitimate retry using the original
    // concurrency version must still succeed.
    // ========================================

    CrabLotStockingOperationDto recovered;

    await using (var db = CreateContext())
    {
        var service =
            CreateStockingService(
                db,
                rollbackScenario.ManagerId);

        var response =
            await service.AssignStockingAsync(
                rollbackScenario.LotId,
                new AssignCrabLotStockingRequest
                {
                    StaffUserId =
                        rollbackScenario.StaffAId,

                    FarmingAreaId =
                        rollbackScenario.AreaAId,

                    ExpectedLotVersion =
                        initialLotVersion,

                    Notes =
                        "Successful retry after rollback"
                },
                ct);

        Assert.True(response.Success);

        Assert.NotNull(response.Data);

        recovered = response.Data!;

        Assert.True(recovered.Changed);

        Assert.Equal(
            initialLotVersion + 1u,
            recovered.LotConcurrencyVersion);

        Assert.Equal(
            0L,
            recovered.Assignment
                .ConcurrencyVersion);

        Assert.Equal(
            TargetQuantity,
            recovered.Assignment.TargetQuantity);

        Assert.Equal(
            "Assigned",
            recovered.Assignment.Status);

        Assert.Null(
            db.Database.CurrentTransaction);
    }

    // ========================================
    // Final persisted recovery verification.
    // ========================================

    await using (var db = CreateContext())
    {
        var lot =
            await db.Set<CrabLot>()
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.Id ==
                        rollbackScenario.LotId,
                    ct);

        var assignments =
            await db.Set<CrabLotStockingAssignment>()
                .AsNoTracking()
                .Where(
                    item =>
                        item.CrabLotId ==
                        rollbackScenario.LotId)
                .ToListAsync(ct);

        var assignment =
            Assert.Single(assignments);

        Assert.Equal(
            recovered.Assignment.Id,
            assignment.Id);

        Assert.Equal(
            rollbackScenario.StaffAId,
            assignment.AssignedStaffUserId);

        Assert.Equal(
            rollbackScenario.AreaAId,
            assignment.FarmingAreaId);

        Assert.Equal(
            rollbackScenario.InspectionReportId,
            assignment.InspectionReportId);

        Assert.Equal(
            TargetQuantity,
            assignment.TargetQuantity);

        Assert.Equal(
            CrabLotStockingAssignmentStatus.Assigned,
            assignment.Status);

        Assert.Equal(
            0L,
            assignment.ConcurrencyVersion);

        Assert.Equal(
            initialLotVersion + 1u,
            lot.ConcurrencyVersion);

        Assert.Equal(
            assignment.AssignedAt,
            lot.UpdatedAt);

        Assert.Null(lot.StockedAt);

        Assert.Null(lot.ClosedAt);

        Assert.Null(assignment.StartedAt);

        var logs =
            await db.OperationLogs
                .AsNoTracking()
                .Where(
                    log =>
                        log.EntityId ==
                        rollbackScenario.LotId &&
                        log.EntityType ==
                        nameof(CrabLot))
                .ToListAsync(ct);

        var audit =
            Assert.Single(logs);

        Assert.Equal(
            AssignAuditAction,
            audit.Action);

        Assert.Equal(
            rollbackScenario.ManagerId,
            audit.UserId);

        Assert.Contains(
            assignment.Id.ToString(),
            audit.Details!);
    }

    // ========================================
    // Verify both independent scenarios
    // preserve registration and box boundaries.
    // ========================================

    foreach (var scenario in new[]
    {
        concurrentScenario,
        rollbackScenario
    })
    {
        await using var db =
            CreateContext();

        var boxIds =
            scenario.AreaABoxIds
                .Concat(
                    scenario.AreaBBoxIds)
                .ToArray();

        var boxes =
            await db.Set<Box>()
                .AsNoTracking()
                .Where(
                    box =>
                        boxIds.Contains(box.Id))
                .ToListAsync(ct);

        Assert.Equal(
            14,
            boxes.Count);

        Assert.All(
            boxes,
            box =>
            {
                Assert.Equal(
                    "Empty",
                    box.Status);

                Assert.False(
                    box.IsOccupied);
            });

        Assert.False(
            await db.Set<Crab>()
                .AnyAsync(
                    crab =>
                        crab.CrabLotId ==
                        scenario.LotId,
                    ct));

        Assert.False(
            await db.Set<CrabBoxAllocation>()
                .AnyAsync(
                    allocation =>
                        boxIds.Contains(
                            allocation.BoxId),
                    ct));
    }
}



/// <summary>
/// Captures the result of one independent
/// concurrent stocking assignment request.
/// </summary>
private sealed record ConcurrentAssignmentOutcome(
    Guid StaffUserId,
    Guid FarmingAreaId,
    CrabLotStockingOperationDto? Operation,
    AppException? Conflict)
{
    public bool Succeeded =>
        Operation is not null &&
        Conflict is null;
}


    private sealed record Scenario(
        Guid AdministratorId,
        Guid ManagerId,
        Guid OtherManagerId,
        Guid StaffAId,
        Guid StaffBId,
        Guid StaffCId,
        Guid AreaAId,
        Guid AreaBId,
        Guid RowAId,
        Guid RowBId,
        Guid LotId,
        Guid InspectionAssignmentId,
        Guid InspectionReportId,
        Guid[] AreaABoxIds,
        Guid[] AreaBBoxIds);

    private static DatabaseExecutionProfile
    GetExecutionProfile()
{
    var configuredProfile =
        Environment.GetEnvironmentVariable(
            ExecutionProfileVariable);

    if (string.IsNullOrWhiteSpace(
            configuredProfile))
    {
        configuredProfile = LocalProfile;
    }

    if (string.Equals(
            configuredProfile,
            LocalProfile,
            StringComparison.Ordinal))
    {
        return new DatabaseExecutionProfile(
            LocalProfile,
            LocalPort,
            LocalDatabase,
            LocalUsername,
            LocalClusterDirectory);
    }

    if (!string.Equals(
            configuredProfile,
            CiProfile,
            StringComparison.Ordinal))
    {
        throw new InvalidOperationException(
            "Unsupported WF-06 database execution profile.");
    }

    var clusterDirectory =
        Environment.GetEnvironmentVariable(
            ClusterDirectoryVariable);

    if (string.IsNullOrWhiteSpace(
            clusterDirectory))
    {
        throw new InvalidOperationException(
            "The CI profile requires an explicit " +
            "isolated PostgreSQL cluster directory.");
    }

    var fullClusterPath =
        Path.GetFullPath(clusterDirectory);

    var directoryName =
        Path.GetFileName(
            Path.TrimEndingDirectorySeparator(
                fullClusterPath));

    if (!directoryName.StartsWith(
            "crabsense-migration-",
            StringComparison.Ordinal))
    {
        throw new InvalidOperationException(
            "The CI profile must use a disposable " +
            "CrabSense migration test cluster.");
    }

    if (!Directory.Exists(fullClusterPath)
        || !File.Exists(
            Path.Combine(
                fullClusterPath,
                "PG_VERSION")))
    {
        throw new InvalidOperationException(
            "The isolated PostgreSQL cluster " +
            "directory is invalid.");
    }

    return new DatabaseExecutionProfile(
        CiProfile,
        CiPort,
        CiDatabase,
        CiUsername,
        fullClusterPath);
}

    // ============================================
    // Database connection safety
    // ============================================

    private static string GetConnectionString()
{
    var profile =
        GetExecutionProfile();

    var connectionString =
        Environment.GetEnvironmentVariable(
            ConnectionVariable);

    Assert.False(
        string.IsNullOrWhiteSpace(
            connectionString),
        "The isolated WF-06 connection is required.");

    var builder =
        new NpgsqlConnectionStringBuilder(
            connectionString!);

    Assert.Equal(
        ExpectedHost,
        builder.Host);

    Assert.Equal(
        profile.Port,
        builder.Port);

    Assert.Equal(
        profile.Database,
        builder.Database);

    Assert.Equal(
        profile.Username,
        builder.Username);

    builder.Pooling = false;

    builder.Timeout = 5;

    builder.CommandTimeout = 30;

    builder.ApplicationName =
        "CrabSense.WF06.IntegrationTests";

    return builder.ConnectionString;
}

    private static AppDbContext CreateContext(
        params IInterceptor[] interceptors)
    {
        var options =
            new DbContextOptionsBuilder<AppDbContext>();

        options.UseNpgsql(
            GetConnectionString(),
            npgsql =>
            {
                npgsql.MigrationsAssembly(
                    typeof(AppDbContext)
                        .Assembly.FullName);

                npgsql.MigrationsHistoryTable(
                    "__EFMigrationsHistory",
                    "be");

                npgsql.CommandTimeout(30);
            });

        if (interceptors.Length > 0)
        {
            options.AddInterceptors(
                interceptors);
        }

        return new AppDbContext(
            options.Options);
    }

    private static async Task VerifyDatabaseAsync(
    CancellationToken ct = default)
{
    var profile =
        GetExecutionProfile();

    await using var connection =
        new NpgsqlConnection(
            GetConnectionString());

        await connection.OpenAsync(ct);

        await using var identityCommand =
            new NpgsqlCommand(
                """
                SELECT current_database() || '|' ||
                       current_user || '|' ||
                       host(inet_server_addr()) || '|' ||
                       inet_server_port()::text;
                """,
                connection);

        var actualIdentity =
            await identityCommand
                .ExecuteScalarAsync(ct);

        var expectedIdentity =
            $"{profile.Database}|" +
            $"{profile.Username}|" +
            $"{ExpectedHost}|" +
            $"{profile.Port}";

        Assert.Equal(
            expectedIdentity,
            actualIdentity as string);

        // Verify the actual PostgreSQL server directory
// before creating or modifying any test data.
await using var clusterCommand =
    new NpgsqlCommand(
        "SHOW data_directory;",
        connection);

var actualClusterDirectory =
    await clusterCommand
        .ExecuteScalarAsync(ct)
        as string;

Assert.False(
    string.IsNullOrWhiteSpace(
        actualClusterDirectory),
    "The PostgreSQL cluster directory is missing.");

var expectedClusterPath =
    Path.TrimEndingDirectorySeparator(
        Path.GetFullPath(
            profile.ClusterDirectory));

var actualClusterPath =
    Path.TrimEndingDirectorySeparator(
        Path.GetFullPath(
            actualClusterDirectory!));

var pathComparison =
    OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

Assert.True(
    string.Equals(
        expectedClusterPath,
        actualClusterPath,
        pathComparison),
    "The PostgreSQL server does not belong " +
    "to the expected isolated test cluster.");

        await using var db =
            CreateContext();

        var pendingMigrations =
            (await db.Database
                .GetPendingMigrationsAsync(ct))
            .ToArray();

        Assert.Empty(
            pendingMigrations);

        var appliedMigrations =
            (await db.Database
                .GetAppliedMigrationsAsync(ct))
            .ToArray();

        var knownMigrations =
            db.Database
                .GetMigrations()
                .ToArray();

       // Require the database to match the complete migration
// inventory compiled into the current application.
//
// Future migrations must not invalidate these tests
// merely because the migration count has increased.
Assert.NotEmpty(
    knownMigrations);

Assert.NotEmpty(
    appliedMigrations);

Assert.Contains(
    StockingMigration,
    knownMigrations);

Assert.Equal(
    knownMigrations,
    appliedMigrations);

Assert.Contains(
    StockingMigration,
    appliedMigrations);

        // Verify the expected workflow table
        // exists before any scenario is seeded.
        await using var tableCommand =
            new NpgsqlCommand(
                """
                SELECT to_regclass(
                    'be."CrabLotStockingAssignments"'
                ) IS NOT NULL;
                """,
                connection);

        var tableExists =
            await tableCommand
                .ExecuteScalarAsync(ct);

        Assert.True(
            tableExists is true,
            "The reconciled stocking table is missing.");
    }

    // ============================================
    // Synthetic authorization entities
    // ============================================

    private static AppUser CreateUser(
        UserRole role,
        Guid? ownerId = null)
    {
        var suffix =
            Guid.NewGuid().ToString("N")[..12];

        return new AppUser
        {
            Id = Guid.NewGuid(),

            Username =
                $"wf06_{suffix}",

            Email =
                $"wf06_{suffix}@example.test",

            FullName =
                "WF06 Integration User",

            PasswordHash =
                "synthetic-integration-password-hash",

            Role = role,

            IsActive = true,

            OwningFarmAdministratorId =
                ownerId,

            CreatedAt =
                OriginalTimestamp,

            UpdatedAt =
                OriginalTimestamp
        };
    }

    private static FarmingArea CreateArea(
        AppUser administrator)
    {
        var area = new FarmingArea
        {
            Id = Guid.NewGuid(),

            Code =
                $"WF06-{Guid.NewGuid():N}"[..17],

            Name =
                "WF06 Integration Area",

            Address =
                "Isolated PostgreSQL",

            IsActive = true,

            Status = FarmStatus.Active,

            CreatedAt =
                OriginalTimestamp
        };

        area.Administrators.Add(
            administrator);

        return area;
    }

    private static FarmManagerAssignment
        CreateManagerMembership(
            AppUser manager,
            FarmingArea area,
            AppUser administrator)
    {
        return new FarmManagerAssignment
        {
            Id = Guid.NewGuid(),

            ManagerUserId =
                manager.Id,

            FarmingAreaId =
                area.Id,

            AssignedByUserId =
                administrator.Id,

            CreatedAt =
                OriginalTimestamp
        };
    }

    private static FarmStaffAssignment
        CreateStaffMembership(
            AppUser staff,
            AppUser manager,
            FarmingArea area,
            AppUser administrator)
    {
        return new FarmStaffAssignment
        {
            Id = Guid.NewGuid(),

            StaffUserId =
                staff.Id,

            ManagerUserId =
                manager.Id,

            FarmingAreaId =
                area.Id,

            AssignedByUserId =
                administrator.Id,

            CreatedAt =
                OriginalTimestamp,

            UpdatedAt =
                OriginalTimestamp
        };
    }

    // ============================================
    // Physical farming capacity
    // ============================================

    private static FarmingRow CreateRow(
        FarmingArea area,
        int capacity)
    {
        return new FarmingRow
        {
            Id = Guid.NewGuid(),

            FarmingAreaId =
                area.Id,

            Code =
                $"WF06-R-{Guid.NewGuid():N}"[..19],

            Name =
                "WF06 Integration Row",

            Capacity =
                capacity,

            IsActive = true,

            Status =
                FarmStatus.Active,

            CreatedAt =
                OriginalTimestamp
        };
    }

    private static Box[] CreateBoxes(
        FarmingRow row,
        int count)
    {
        return Enumerable
            .Range(0, count)
            .Select(_ => new Box
            {
                Id = Guid.NewGuid(),

                FarmingRowId =
                    row.Id,

                Code =
                    $"WF06-B-{Guid.NewGuid():N}"[..19],

                Status = "Empty",

                IsOccupied = false,

                CreatedAt =
                    OriginalTimestamp
            })
            .ToArray();
    }

    // ============================================
    // Canonical workflow scenario
    // ============================================

    private static async Task<Scenario>
        SeedScenarioAsync(
            CancellationToken ct = default)
    {
        // Database identity and migration history
        // must be validated before any write.
        await VerifyDatabaseAsync(ct);

        await using var db =
            CreateContext();

        var administrator =
            CreateUser(
                UserRole.FarmAdministrator);

        var manager =
            CreateUser(
                UserRole.FarmManager,
                administrator.Id);

        var otherManager =
            CreateUser(
                UserRole.FarmManager,
                administrator.Id);

        var staffA =
            CreateUser(
                UserRole.FarmStaff,
                administrator.Id);

        var staffB =
            CreateUser(
                UserRole.FarmStaff,
                administrator.Id);

        var staffC =
            CreateUser(
                UserRole.FarmStaff,
                administrator.Id);

        var areaA =
            CreateArea(administrator);

        var areaB =
            CreateArea(administrator);

        var managerMemberships =
            new[]
            {
                CreateManagerMembership(
                    manager,
                    areaA,
                    administrator),

                CreateManagerMembership(
                    manager,
                    areaB,
                    administrator),

                CreateManagerMembership(
                    otherManager,
                    areaA,
                    administrator),

                CreateManagerMembership(
                    otherManager,
                    areaB,
                    administrator)
            };

        var staffMemberships =
            new[]
            {
                CreateStaffMembership(
                    staffA,
                    manager,
                    areaA,
                    administrator),

                CreateStaffMembership(
                    staffB,
                    manager,
                    areaB,
                    administrator),

                CreateStaffMembership(
                    staffC,
                    otherManager,
                    areaA,
                    administrator)
            };

        var rowA =
            CreateRow(
                areaA,
                capacity: 6);

        var rowB =
            CreateRow(
                areaB,
                capacity: 8);

        var areaABoxes =
            CreateBoxes(
                rowA,
                count: 6);

        var areaBBoxes =
            CreateBoxes(
                rowB,
                count: 8);

        var inspectedAt =
            OriginalTimestamp.AddHours(1);

        var lot = new CrabLot
        {
            Id = Guid.NewGuid(),

            LotCode =
                $"WF06-{Guid.NewGuid():N}"[..17],

            Quantity =
                DeclaredQuantity,

            DeadOnArrival =
                DeclaredDeadOnArrival,

            Status =
                CrabLotStatuses.Pending,

            ImportDate =
                OriginalTimestamp,

            CreatedAt =
                OriginalTimestamp,

            StockedAt = null,

            ClosedAt = null,

            ConcurrencyVersion = 0u
        };

        // Build canonical accepted inspection using
        // the production domain factories.
        var inspectionAssignment =
            CrabLotInspectionAssignment
                .CreateCompletedSelfInspection(
                    lot.Id,
                    manager.Id,
                    inspectedAt);

        var acceptedReport =
            CrabLotInspectionReport
                .CreateAcceptedSelfInspection(
                    lot,
                    inspectionAssignment,
                    actualQuantity:
                        ActualQuantity,
                    actualDeadOnArrival:
                        ActualDeadOnArrival,
                    result:
                        CrabLotInspectionResult.Good,
                    inspectedAt:
                        inspectedAt);

        // Seed the accepted inspection boundary
        // immediately preceding STEP 06.
        lot.Status =
            CrabLotStatuses.Allocating;

        lot.ConcurrencyVersion = 1u;

        lot.UpdatedAt =
            inspectedAt;

        var lotAreas =
            new[]
            {
                new CrabLotArea
                {
                    Id = Guid.NewGuid(),

                    CrabLotId =
                        lot.Id,

                    FarmingAreaId =
                        areaA.Id,

                    CreatedAt =
                        OriginalTimestamp
                },

                new CrabLotArea
                {
                    Id = Guid.NewGuid(),

                    CrabLotId =
                        lot.Id,

                    FarmingAreaId =
                        areaB.Id,

                    CreatedAt =
                        OriginalTimestamp
                }
            };

        // Persist the complete scenario using the
        // production EF Core model and real FKs.
        db.AppUsers.AddRange(
            administrator,
            manager,
            otherManager,
            staffA,
            staffB,
            staffC);

        db.FarmingAreas.AddRange(
            areaA,
            areaB);

        db.FarmManagerAssignments.AddRange(
            managerMemberships);

        db.FarmStaffAssignments.AddRange(
            staffMemberships);

        db.Set<FarmingRow>().AddRange(
            rowA,
            rowB);

        db.Set<Box>().AddRange(
            areaABoxes);

        db.Set<Box>().AddRange(
            areaBBoxes);

        db.Set<CrabLot>().Add(
            lot);

        db.Set<CrabLotArea>().AddRange(
            lotAreas);

        db.Set<CrabLotInspectionAssignment>().Add(
            inspectionAssignment);

        db.Set<CrabLotInspectionReport>().Add(
            acceptedReport);

        await db.SaveChangesAsync(ct);

        return new Scenario(
            AdministratorId:
                administrator.Id,

            ManagerId:
                manager.Id,

            OtherManagerId:
                otherManager.Id,

            StaffAId:
                staffA.Id,

            StaffBId:
                staffB.Id,

            StaffCId:
                staffC.Id,

            AreaAId:
                areaA.Id,

            AreaBId:
                areaB.Id,

            RowAId:
                rowA.Id,

            RowBId:
                rowB.Id,

            LotId:
                lot.Id,

            InspectionAssignmentId:
                inspectionAssignment.Id,

            InspectionReportId:
                acceptedReport.Id,

            AreaABoxIds:
                areaABoxes
                    .Select(box => box.Id)
                    .ToArray(),

            AreaBBoxIds:
                areaBBoxes
                    .Select(box => box.Id)
                    .ToArray());
    }

    // ============================================
    // Production application service factories
    // ============================================

    private static Mock<ICurrentUserService>
        CreateCurrentUser(Guid actorId)
    {
        var currentUser =
            new Mock<ICurrentUserService>();

        currentUser
            .SetupGet(user => user.UserId)
            .Returns(actorId);

        currentUser
            .SetupGet(user => user.IsAuthenticated)
            .Returns(true);

        return currentUser;
    }

    private static CrabLotStockingService
        CreateStockingService(
            AppDbContext db,
            Guid actorId)
    {
        var currentUser =
            CreateCurrentUser(actorId);

        return new CrabLotStockingService(
            new UnitOfWork(db),
            currentUser.Object);
    }

    private static async Task<
        CrabLotStockingOperationDto>
        AssignToStaffAAsync(
            Scenario scenario,
            CancellationToken ct = default)
    {
        await using var db =
            CreateContext();

        var lotVersion =
            await db.Set<CrabLot>()
                .AsNoTracking()
                .Where(
                    lot =>
                        lot.Id == scenario.LotId)
                .Select(
                    lot =>
                        lot.ConcurrencyVersion)
                .SingleAsync(ct);

        var service =
            CreateStockingService(
                db,
                scenario.ManagerId);

        var response =
            await service.AssignStockingAsync(
                scenario.LotId,
                new AssignCrabLotStockingRequest
                {
                    StaffUserId =
                        scenario.StaffAId,

                    FarmingAreaId =
                        scenario.AreaAId,

                    ExpectedLotVersion =
                        lotVersion
                },
                ct);

        Assert.True(response.Success);

        Assert.NotNull(response.Data);

        Assert.True(response.Data!.Changed);

        Assert.Equal(
            TargetQuantity,
            response.Data.Assignment.TargetQuantity);

        Assert.Null(
            db.Database.CurrentTransaction);

        return response.Data;
    }


private static async Task<
    ConcurrentAssignmentOutcome>
    ExecuteConcurrentAssignmentAsync(
        Scenario scenario,
        Guid staffUserId,
        Guid farmingAreaId,
        uint expectedLotVersion,
        ConcurrentSaveBarrierInterceptor barrier,
        CancellationToken ct = default)
{
    // Each concurrent request owns an independent
    // DbContext and PostgreSQL transaction.
    await using var db =
        CreateContext(barrier);

    var service =
        CreateStockingService(
            db,
            scenario.ManagerId);

    try
    {
        var response =
            await service.AssignStockingAsync(
                scenario.LotId,
                new AssignCrabLotStockingRequest
                {
                    StaffUserId = staffUserId,

                    FarmingAreaId = farmingAreaId,

                    ExpectedLotVersion =
                        expectedLotVersion,

                    Notes =
                        "Concurrent stocking assignment"
                },
                ct);

        Assert.True(response.Success);

        Assert.NotNull(response.Data);

        Assert.True(
            response.Data!.Changed);

        Assert.Null(
            db.Database.CurrentTransaction);

        return new ConcurrentAssignmentOutcome(
            StaffUserId:
                staffUserId,

            FarmingAreaId:
                farmingAreaId,

            Operation:
                response.Data,

            Conflict:
                null);
    }
    catch (AppException exception)
        when (exception.StatusCode == 409)
    {
        // Only an expected application conflict
        // may be treated as a losing request.
        //
        // Unexpected exceptions must propagate
        // and fail the integration test.
        Assert.Null(
            db.Database.CurrentTransaction);

        return new ConcurrentAssignmentOutcome(
            StaffUserId:
                staffUserId,

            FarmingAreaId:
                farmingAreaId,

            Operation:
                null,

            Conflict:
                exception);
    }
}


    // ============================================
    // Persisted state snapshot
    // ============================================

    private static async Task<string>
        CaptureStateAsync(
            Scenario scenario,
            CancellationToken ct = default)
    {
        // Always reload from a fresh context.
        // Tracked entities are not evidence of
        // successfully committed database state.
        await using var db =
            CreateContext();

        var lot =
            await db.Set<CrabLot>()
                .AsNoTracking()
                .Where(
                    item =>
                        item.Id == scenario.LotId)
                .Select(item => new
                {
                    item.Id,

                    item.LotCode,

                    item.Quantity,

                    item.DeadOnArrival,

                    item.Status,

                    item.StockedAt,

                    item.ClosedAt,

                    item.ConcurrencyVersion,

                    item.CreatedAt,

                    item.UpdatedAt
                })
                .SingleAsync(ct);

        var assignments =
            await db.Set<CrabLotStockingAssignment>()
                .AsNoTracking()
                .Where(
                    item =>
                        item.CrabLotId ==
                        scenario.LotId)
                .OrderBy(item => item.Id)
                .Select(item => new
                {
                    item.Id,

                    item.CrabLotId,

                    item.InspectionReportId,

                    item.AssignedByUserId,

                    item.AssignedStaffUserId,

                    item.FarmingAreaId,

                    item.TargetQuantity,

                    item.Status,

                    item.AssignedAt,

                    item.StartedAt,

                    item.Notes,

                    item.ConcurrencyVersion,

                    item.CreatedAt,

                    item.UpdatedAt
                })
                .ToArrayAsync(ct);

        var logs =
            await db.OperationLogs
                .AsNoTracking()
                .Where(
                    item =>
                        item.EntityId ==
                        scenario.LotId &&
                        item.EntityType ==
                        nameof(CrabLot))
                .OrderBy(item => item.Id)
                .Select(item => new
                {
                    item.Id,

                    item.UserId,

                    item.Action,

                    item.EntityType,

                    item.EntityId,

                    item.Details,

                    item.CreatedAt
                })
                .ToArrayAsync(ct);

        var boxIds =
            scenario.AreaABoxIds
                .Concat(
                    scenario.AreaBBoxIds)
                .ToArray();

        var boxes =
            await db.Set<Box>()
                .AsNoTracking()
                .Where(
                    item =>
                        boxIds.Contains(item.Id))
                .OrderBy(item => item.Id)
                .Select(item => new
                {
                    item.Id,

                    item.FarmingRowId,

                    item.Status,

                    item.IsOccupied,

                    item.UpdatedAt
                })
                .ToArrayAsync(ct);

        var registeredCrabs =
            await db.Set<Crab>()
                .AsNoTracking()
                .CountAsync(
                    item =>
                        item.CrabLotId ==
                        scenario.LotId,
                    ct);

        var allocations =
            await db.Set<CrabBoxAllocation>()
                .AsNoTracking()
                .CountAsync(
                    item =>
                        boxIds.Contains(item.BoxId),
                    ct);

        return JsonSerializer.Serialize(
            new
            {
                Lot = lot,

                Assignments = assignments,

                Logs = logs,

                Boxes = boxes,

                RegisteredCrabs =
                    registeredCrabs,

                Allocations =
                    allocations
            });
    }


/// <summary>
/// Synchronizes two independent stocking requests
/// immediately before relational persistence.
///
/// Both requests must complete application validation
/// and reach SaveChanges before either may proceed.
///
/// This prevents a sequential execution from being
/// incorrectly accepted as concurrency coverage.
/// </summary>
private sealed class ConcurrentSaveBarrierInterceptor
    : SaveChangesInterceptor
{
    private readonly TaskCompletionSource<bool>
        _bothRequestsReady = new(
            TaskCreationOptions
                .RunContinuationsAsynchronously);

    private int _arrivalCount;

    public int ArrivalCount =>
        Volatile.Read(ref _arrivalCount);

    public override async ValueTask<
        InterceptionResult<int>>
        SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
    {
        if (eventData.Context is null)
        {
            throw new InvalidOperationException(
                "The concurrent save requires a DbContext.");
        }

        if (eventData.Context.Database.CurrentTransaction
            is null)
        {
            throw new InvalidOperationException(
                "The concurrent save requires an active transaction.");
        }

        var arrival =
            Interlocked.Increment(
                ref _arrivalCount);

        if (arrival > 2)
        {
            throw new InvalidOperationException(
                "Unexpected additional concurrent save.");
        }

        if (arrival == 2)
        {
            _bothRequestsReady.TrySetResult(true);
        }

        // Never allow a synchronization failure
        // to hang the integration test indefinitely.
        await _bothRequestsReady.Task.WaitAsync(
            TimeSpan.FromSeconds(20),
            cancellationToken);

        return result;
    }
}


    // ============================================
    // Relational persistence failure injection
    // ============================================

    private sealed class FailAfterSaveInterceptor
        : SaveChangesInterceptor
    {
        public InvalidOperationException Failure
        {
            get;
        } = new(
            "Injected failure after WF-06 PostgreSQL persistence.");

        public int CompletedSaveCount
        {
            get;
            private set;
        }

        public int AffectedEntries
        {
            get;
            private set;
        }

        public bool ObservedActiveTransaction
        {
            get;
            private set;
        }

        public override ValueTask<int>
            SavedChangesAsync(
                SaveChangesCompletedEventData eventData,
                int result,
                CancellationToken cancellationToken = default)
        {
            CompletedSaveCount++;

            AffectedEntries = result;

            ObservedActiveTransaction =
                eventData.Context?
                    .Database.CurrentTransaction
                    is not null;

            throw Failure;
        }
    }

    private sealed record DatabaseExecutionProfile(
    string Name,
    int Port,
    string Database,
    string Username,
    string ClusterDirectory);
}

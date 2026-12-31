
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
public sealed class Wf07PostgresFactAttribute : FactAttribute
{
    public Wf07PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(
            Environment.GetEnvironmentVariable(
                "CRABSENSE_WF07_TEST_DB")))
        {
            Skip =
                "Requires the isolated WF-07 PostgreSQL database.";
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
public sealed class Wf01RegistrationPostgresTests
{
    private const string ConnectionVariable =
    "CRABSENSE_WF07_TEST_DB";

private const string ExecutionProfileVariable =
    "CRABSENSE_WF07_TEST_PROFILE";

private const string ClusterDirectoryVariable =
    "CRABSENSE_WF07_TEST_CLUSTER";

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
    "crabsense_wf07_compatible";

private const string CiDatabase =
    "crabsense_wf07_ci";

private const string LocalUsername =
    "crabsense_test";

private const string CiUsername =
    "postgres";

private const string LocalClusterDirectory =
    @"D:\Crab\CrabSense-WF06-PG\data";



    private const string StockingMigration =
        "20261202192710_ReconcileCrabRegistrationIntegrity";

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


private static async Task VerifyStockingBoxHoldsAsync(Scenario scenario, CancellationToken ct)
{
    var registration = await CreateRegistrationRequestAsync(
        scenario, [scenario.AreaABoxIds[0]], ct);
    var request = new HoldStockingBoxesRequest(
        registration.ExpectedLotVersion!.Value, registration.ExpectedAssignmentVersion!.Value, 1);

    async Task<StockingBoxHoldDto?> TryHoldAsync(Guid staffId)
    {
        await using var db = CreateContext();
        try
        {
            return (await CreateStockingService(db, staffId)
                .HoldBoxesAsync(scenario.LotId, request, ct)).Data;
        }
        catch (AppException ex) when (ex.StatusCode == 409)
        {
            return null;
        }
    }

    async Task<FarmAvailabilityDto> ReadAvailabilityAsync(Guid staffId, Guid boxId)
    {
        await using var db = CreateContext();
        var box = await db.Set<Box>().SingleAsync(row => row.Id == boxId, ct);
        var service = new FarmingService(new UnitOfWork(db), Mock.Of<IBoxQrService>(),
            Mock.Of<IPublicImageStorage>(), CreateCurrentUser(staffId).Object);
        return (await service.GetAvailabilityAsync(null, box.FarmingRowId, ct)).Data!;
    }

    var singleHoldStartedAt = DateTime.UtcNow;
    var simultaneous = await Task.WhenAll(
        TryHoldAsync(scenario.StaffAId), TryHoldAsync(scenario.StaffBId));
    Assert.Contains(simultaneous, result => result != null);
    var holdA = simultaneous[0] ?? await TryHoldAsync(scenario.StaffAId);
    var holdB = simultaneous[1] ?? await TryHoldAsync(scenario.StaffBId);
    Assert.NotNull(holdA);
    Assert.NotNull(holdB);
    var singleHoldFinishedAt = DateTime.UtcNow;
    Assert.InRange(holdA.ExpiresAt,
        singleHoldStartedAt.AddMinutes(2), singleHoldFinishedAt.AddMinutes(2));
    var boxA = Assert.Single(holdA.Boxes);
    var boxB = Assert.Single(holdB.Boxes);
    Assert.NotEqual(boxA.Id, boxB.Id);
    var whileHeld = await ReadAvailabilityAsync(scenario.StaffBId, boxA.Id);
    Assert.Contains(whileHeld.ProcessingBoxes, box => box.Id == boxA.Id);
    Assert.DoesNotContain(whileHeld.EmptyBoxes, box => box.Id == boxA.Id);

    await using (var db = CreateContext())
    {
        await CreateStockingService(db, scenario.StaffBId).ReleaseBoxHoldAsync(holdA.Id, ct);
        var box = await db.Set<Box>().AsNoTracking().SingleAsync(x => x.Id == boxA.Id, ct);
        Assert.Equal(holdA.Id, box.StockingHoldId);
        Assert.False(box.IsOccupied);
    }

    await using (var db = CreateContext())
    {
        await CreateStockingService(db, scenario.StaffAId).ReleaseBoxHoldAsync(holdA.Id, ct);
        await db.Set<Box>().Where(box => box.Id == boxB.Id).ExecuteUpdateAsync(
            setters => setters.SetProperty(box => box.StockingHoldExpiresAt, DateTime.UtcNow.AddMinutes(-1)), ct);
    }

    var afterRelease = await ReadAvailabilityAsync(scenario.StaffBId, boxA.Id);
    Assert.Contains(afterRelease.EmptyBoxes, box => box.Id == boxA.Id);
    Assert.Contains(afterRelease.EmptyBoxes, box => box.Id == boxB.Id);
    Assert.DoesNotContain(afterRelease.ProcessingBoxes, box => box.Id == boxA.Id || box.Id == boxB.Id);

    var expiredRequest = await CreateRegistrationRequestAsync(
        scenario, [boxB.Id], ct, scenario.StaffBId);
    expiredRequest.AllocationMode = "automatic";
    expiredRequest.StockingHoldId = holdB.Id;
    expiredRequest.Items[0].BoxId = null;
    await using (var db = CreateContext())
    {
        var ex = await Assert.ThrowsAsync<AppException>(() => CreateStockingService(db, scenario.StaffBId)
            .RegisterCrabsAsync(scenario.LotId, expiredRequest, ct));
        Assert.Equal(409, ex.StatusCode);
    }

    var reusable = request with { Quantity = scenario.AreaABoxIds.Length };
    await using (var db = CreateContext())
    {
        var service = CreateStockingService(db, scenario.StaffAId);
        var batchHoldStartedAt = DateTime.UtcNow;
        var allBoxes = (await service.HoldBoxesAsync(scenario.LotId, reusable, ct)).Data!;
        Assert.InRange(allBoxes.ExpiresAt,
            batchHoldStartedAt.AddMinutes(12), DateTime.UtcNow.AddMinutes(12));
        Assert.Contains(allBoxes.Boxes, box => box.Id == boxA.Id);
        Assert.Contains(allBoxes.Boxes, box => box.Id == boxB.Id);
        await service.ReleaseBoxHoldAsync(allBoxes.Id, ct);
    }

    var manual = request with { BoxIds = [boxA.Id], ActiveSession = true };
    async Task<StockingBoxHoldDto?> TryManualAsync(Guid staffId, HoldStockingBoxesRequest selection)
    {
        await using var db = CreateContext();
        try
        {
            return (await CreateStockingService(db, staffId)
                .HoldBoxesAsync(scenario.LotId, selection, ct)).Data;
        }
        catch (AppException ex) when (ex.StatusCode == 409)
        {
            return null;
        }
    }

    var manualRace = await Task.WhenAll(
        TryManualAsync(scenario.StaffAId, manual), TryManualAsync(scenario.StaffBId, manual));
    var winner = Assert.Single(manualRace.OfType<StockingBoxHoldDto>());
    var winnerId = manualRace[0] != null ? scenario.StaffAId : scenario.StaffBId;
    var otherId = winnerId == scenario.StaffAId ? scenario.StaffBId : scenario.StaffAId;
    await using (var db = CreateContext())
    {
        await db.Set<Box>().Where(box => box.Id == boxA.Id).ExecuteUpdateAsync(
            setters => setters.SetProperty(box => box.StockingHoldExpiresAt, DateTime.UtcNow.AddSeconds(10)), ct);
    }

    var renewed = await TryManualAsync(winnerId, manual with { ReplaceHoldId = winner.Id });
    Assert.NotNull(renewed);
    Assert.Equal(winner.Id, renewed.Id);
    Assert.True(renewed.ExpiresAt > DateTime.UtcNow.AddSeconds(60));
    Assert.Null(await TryManualAsync(otherId, manual));

    var other = await TryManualAsync(otherId, manual with { BoxIds = [boxB.Id] });
    Assert.NotNull(other);
    Assert.Null(await TryManualAsync(winnerId, manual with
    {
        BoxIds = [boxB.Id], ReplaceHoldId = winner.Id
    }));

    await using (var db = CreateContext())
    {
        var persisted = await db.Set<Box>().AsNoTracking().SingleAsync(box => box.Id == boxA.Id, ct);
        Assert.Equal(winner.Id, persisted.StockingHoldId);
        await CreateStockingService(db, otherId).ReleaseBoxHoldAsync(other.Id, ct);
    }

    var replaced = await TryManualAsync(winnerId, manual with
    {
        BoxIds = [boxB.Id], ReplaceHoldId = winner.Id
    });
    Assert.NotNull(replaced);
    Assert.Equal(boxB.Id, Assert.Single(replaced.Boxes).Id);
    var afterReplacement = await ReadAvailabilityAsync(otherId, boxA.Id);
    Assert.Contains(afterReplacement.EmptyBoxes, box => box.Id == boxA.Id);
    Assert.Contains(afterReplacement.ProcessingBoxes, box => box.Id == boxB.Id);
    var releasedBox = await TryManualAsync(otherId, manual);
    Assert.NotNull(releasedBox);
    await using (var db = CreateContext())
    {
        await db.Set<Box>().Where(box => box.Id == boxA.Id).ExecuteUpdateAsync(
            setters => setters.SetProperty(box => box.StockingHoldExpiresAt, DateTime.UtcNow.AddSeconds(-1)), ct);
    }
    Assert.Contains((await ReadAvailabilityAsync(winnerId, boxA.Id)).EmptyBoxes,
        box => box.Id == boxA.Id);

    // A held manual selection remains bound to the employee and the exact box.
    var manualRegistration = await CreateRegistrationRequestAsync(
        scenario, [boxA.Id], ct, winnerId);
    manualRegistration.StockingHoldId = replaced.Id;
    await using (var db = CreateContext())
    {
        var mismatch = await Assert.ThrowsAsync<AppException>(() =>
            CreateStockingService(db, winnerId).RegisterCrabsAsync(scenario.LotId, manualRegistration, ct));
        Assert.Equal(409, mismatch.StatusCode);
        await CreateStockingService(db, winnerId).ReleaseBoxHoldAsync(replaced.Id, ct);
        await CreateStockingService(db, otherId).ReleaseBoxHoldAsync(releasedBox.Id, ct);
    }
}

[Wf07PostgresFact]
public async Task
    CT07_04_Registration_ConcurrentRequestsRespectTargetAndBox()
{
    using var timeout = new CancellationTokenSource(
        TimeSpan.FromSeconds(90));

    var ct = timeout.Token;

    var scenario = await SeedScenarioAsync(ct, sameAreaTeam: true);

    await PrepareActiveRegistrationAsync(
        scenario,
        ct, sameAreaTeam: true);

    await VerifyStockingBoxHoldsAsync(scenario, ct);

    Guid lastBoxId;
    // Register five of the six accepted live crabs.
    var initialRequest =
        await CreateRegistrationRequestAsync(
            scenario,
            scenario.AreaABoxIds.Take(5).ToArray(),
            ct);

    await using (var db = CreateContext())
    {
        var service = CreateStockingService(
            db,
            scenario.StaffAId);

        var reserved = (await service.HoldBoxesAsync(scenario.LotId, new(
            initialRequest.ExpectedLotVersion!.Value,
            initialRequest.ExpectedAssignmentVersion!.Value,
            initialRequest.Items.Count), ct)).Data!;
        lastBoxId = scenario.AreaABoxIds.Except(reserved.Boxes.Select(box => box.Id)).Single();
        initialRequest.AllocationMode = "automatic";
        initialRequest.StockingHoldId = reserved.Id;
        foreach (var item in initialRequest.Items) item.BoxId = null;
        var initial = await service.RegisterCrabsAsync(
            scenario.LotId,
            initialRequest,
            ct);
        Assert.Equal(reserved.Boxes.Select(box => box.Id),
            initial.Data!.Crabs.Select(crab => crab.BoxId));

        Assert.True(initial.Success);
        Assert.NotNull(initial.Data);
        Assert.Equal(5, initial.Data!.RegisteredQuantity);
        Assert.Equal(1, initial.Data.RemainingQuantity);
    }

    // Both requests capture identical persisted versions.
    var requestA = await CreateRegistrationRequestAsync(
        scenario,
        new[] { lastBoxId },
        ct);

    var requestB = await CreateRegistrationRequestAsync(
        scenario,
        new[] { lastBoxId },
        ct, scenario.StaffBId);

    Assert.Equal(
        requestA.ExpectedLotVersion,
        requestB.ExpectedLotVersion);

    Assert.Equal(
        requestA.ExpectedAssignmentVersion,
        requestB.ExpectedAssignmentVersion);

    var barrier =
        new ConcurrentSaveBarrierInterceptor();

    var results = await Task.WhenAll(
        ExecuteConcurrentRegistrationAsync(
            scenario, requestA, barrier, scenario.StaffAId, ct),

        ExecuteConcurrentRegistrationAsync(
            scenario, requestB, barrier, scenario.StaffBId, ct));

    // Both operations must have reached relational persistence.
    Assert.Equal(2, barrier.ArrivalCount);

    Assert.Equal(1, results.Count(result => result));
    Assert.Equal(1, results.Count(result => !result));

    // Verify committed state using a fresh context.
    await using var verify = CreateContext();

    var crabs = await verify.Set<Crab>()
        .AsNoTracking()
        .Where(item => item.CrabLotId == scenario.LotId)
        .ToListAsync(ct);

    Assert.Equal(6, crabs.Count);

    Assert.Equal(
        6,
        crabs.Select(item => item.Code)
            .Distinct().Count());

    Assert.Equal(
        6,
        crabs.Select(item => item.QrCode)
            .Distinct().Count());

    Assert.All(crabs, item => Assert.NotNull(item.BoxId));
    Assert.Single(crabs.Where(item => item.BoxId == lastBoxId));
    Assert.Equal(6, crabs.Select(item => item.BoxId).Distinct().Count());

    var crabIds = crabs.Select(item => item.Id)
        .ToArray();

    var allocations =
        await verify.Set<CrabBoxAllocation>()
            .AsNoTracking()
            .Where(item => crabIds.Contains(item.CrabId))
            .ToListAsync(ct);

    Assert.Equal(6, allocations.Count);
    Assert.Single(allocations.Where(item => item.BoxId == lastBoxId && item.EndTime == null));

    var qrCodes = await verify.Set<QrCode>()
        .AsNoTracking()
        .Where(item =>
            item.CrabId.HasValue &&
            crabIds.Contains(item.CrabId.Value))
        .ToListAsync(ct);

    Assert.Equal(6, qrCodes.Count);

    Assert.Equal(
        6,
        qrCodes.Select(item => item.Code)
            .Distinct().Count());

    foreach (var crab in crabs)
    {
        var qr = Assert.Single(
            qrCodes.Where(item => item.CrabId == crab.Id));

        Assert.Equal(crab.QrCode, qr.Code);
        Assert.Equal(crab.BoxId, qr.BoxId);
        Assert.True(qr.IsActive);
    }

    var occupiedBoxes = await verify.Set<Box>()
        .AsNoTracking()
        .CountAsync(
            item =>
                scenario.AreaABoxIds.Contains(item.Id) &&
                item.IsOccupied,
            ct);

    Assert.Equal(6, occupiedBoxes);

    var lot = await verify.Set<CrabLot>()
        .AsNoTracking()
        .SingleAsync(
            item => item.Id == scenario.LotId,
            ct);

    var assignment =
        await verify.Set<CrabLotStockingAssignment>()
            .AsNoTracking()
            .SingleAsync(
                item => item.CrabLotId == scenario.LotId,
                ct);

    Assert.Equal(
        requestA.ExpectedLotVersion!.Value + 1u,
        lot.ConcurrencyVersion);

    Assert.Equal(
        requestA.ExpectedAssignmentVersion!.Value + 1L,
        assignment.ConcurrencyVersion);

    Assert.Equal(
        CrabLotStatuses.Allocating,
        lot.Status);

    Assert.Equal(
        CrabLotStockingAssignmentStatus.InProgress,
        assignment.Status);

    Assert.Null(lot.ClosedAt);

    Assert.Equal(lot.StockedAt, assignment.StartedAt);

    await using var completeDb = CreateContext();
    var teammate = CreateStockingService(completeDb, scenario.StaffBId);
    await teammate.CompleteStockingAreaAsync(lot.Id, lot.ConcurrencyVersion,
        assignment.ConcurrencyVersion, ct);

    await using var duplicateDb = CreateContext();
    var lead = CreateStockingService(duplicateDb, scenario.StaffAId);
    await Assert.ThrowsAsync<AppException>(() =>
        lead.CompleteStockingAreaAsync(lot.Id, lot.ConcurrencyVersion,
            assignment.ConcurrencyVersion, ct));

    Assert.Equal(CrabLotStatuses.Completed, await verify.Set<CrabLot>()
        .AsNoTracking().Where(item => item.Id == lot.Id).Select(item => item.Status).SingleAsync(ct));
    Assert.Equal(CrabLotStockingAssignmentStatus.Completed,
        await verify.Set<CrabLotStockingAssignment>().AsNoTracking()
            .Where(item => item.Id == assignment.Id).Select(item => item.Status).SingleAsync(ct));
    Assert.False(await verify.Set<CrabLotStockingSummary>().AnyAsync(item => item.CrabLotId == lot.Id, ct));
}

[Wf07PostgresFact]
public async Task
    CT07_05_Registration_PostgresFailureRollsBackEntireBatch()
{
    using var timeout = new CancellationTokenSource(
        TimeSpan.FromSeconds(90));

    var ct = timeout.Token;

    var scenario = await SeedScenarioAsync(ct);

    await PrepareActiveRegistrationAsync(
        scenario,
        ct);

    var request = await CreateRegistrationRequestAsync(
        scenario,
        scenario.AreaABoxIds.Take(3).ToArray(),
        ct);

    var before = await CaptureRegistrationStateAsync(
        scenario,
        ct);

    var interceptor = new FailAfterSaveInterceptor();

    await using (var db = CreateContext(interceptor))
    {
        var service = CreateStockingService(
            db,
            scenario.StaffAId);

        var failure =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.RegisterCrabsAsync(
                    scenario.LotId,
                    request,
                    ct));

        Assert.Same(interceptor.Failure, failure);

        // Prove that real relational persistence occurred.
        Assert.Equal(
            1,
            interceptor.CompletedSaveCount);

        Assert.True(
            interceptor.AffectedEntries > 0);

        Assert.True(
            interceptor.ObservedActiveTransaction);

        Assert.Null(
            db.Database.CurrentTransaction);

        Assert.Empty(db.ChangeTracker.Entries());
    }

    // Reload persisted state through independent contexts.
    var after = await CaptureRegistrationStateAsync(
        scenario,
        ct);

    Assert.Equal(before, after);

    // The failed operation must not consume identifiers,
    // boxes or workflow concurrency versions.
    await using var retryDb = CreateContext();

    var retryService = CreateStockingService(
        retryDb,
        scenario.StaffAId);

    var retry = await retryService.RegisterCrabsAsync(
        scenario.LotId,
        request,
        ct);

    Assert.True(retry.Success);
    Assert.NotNull(retry.Data);

    Assert.Equal(3, retry.Data!.RegisteredQuantity);
    Assert.Equal(3, retry.Data.RemainingQuantity);

    Assert.Equal(
        request.ExpectedLotVersion!.Value + 1u,
        retry.Data.LotConcurrencyVersion);

    Assert.Equal(
        request.ExpectedAssignmentVersion!.Value + 1L,
        retry.Data.AssignmentConcurrencyVersion);

    Assert.Null(
        retryDb.Database.CurrentTransaction);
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
            "Unsupported WF-07 database execution profile.");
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
        "The isolated WF-07 connection is required.");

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
        "CrabSense.WF07.IntegrationTests";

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


    private static async Task<RegisterCrabLotCrabsRequest>
    PrepareActiveRegistrationAsync(
        Scenario scenario,
        CancellationToken ct = default, bool sameAreaTeam = false)
{
    await AssignToStaffAAsync(scenario, ct, sameAreaTeam);

    await using var db = CreateContext();

    var lot = await db.Set<CrabLot>()
        .AsNoTracking()
        .SingleAsync(
            item => item.Id == scenario.LotId,
            ct);

    var assignment =
        await db.Set<CrabLotStockingAssignment>()
            .AsNoTracking()
            .SingleAsync(
                item => item.CrabLotId == scenario.LotId,
                ct);

    var service = CreateStockingService(
        db,
        scenario.StaffAId);

    var started = await service.StartStockingAsync(
        scenario.LotId,
        new StartCrabLotStockingRequest
        {
            ExpectedLotVersion =
                lot.ConcurrencyVersion,

            ExpectedAssignmentVersion =
                assignment.ConcurrencyVersion
        },
        ct);

    Assert.True(started.Success);

    return await CreateRegistrationRequestAsync(
        scenario,
        new[] { scenario.AreaABoxIds[0] },
        ct);
}

private static async Task<RegisterCrabLotCrabsRequest>
    CreateRegistrationRequestAsync(
        Scenario scenario,
        IReadOnlyList<Guid> boxIds,
        CancellationToken ct = default, Guid? actorId = null)
{
    await using var db = CreateContext();
    var images = boxIds.Select(_ => new MediaAsset { Id = Guid.NewGuid(),
        Category = "image", RelatedEntityType = "crab-pending", UploadedBy = actorId ?? scenario.StaffAId }).ToArray();
    db.Set<MediaAsset>().AddRange(images);
    await db.SaveChangesAsync(ct);

    var lotVersion = await db.Set<CrabLot>()
        .AsNoTracking()
        .Where(item => item.Id == scenario.LotId)
        .Select(item => item.ConcurrencyVersion)
        .SingleAsync(ct);

    var assignmentVersion =
        await db.Set<CrabLotStockingAssignment>()
            .AsNoTracking()
            .Where(item =>
                item.CrabLotId == scenario.LotId)
            .Select(item => item.ConcurrencyVersion)
            .SingleAsync(ct);

    return new RegisterCrabLotCrabsRequest
    {
        ExpectedLotVersion = lotVersion,

        ExpectedAssignmentVersion =
            assignmentVersion,

        AllocationMode = "Manual",

        Items = boxIds.Select((boxId, index) =>
            new CrabLotRegistrationItem
            {
                ImageUrls = new List<string> { $"/api/media/{images[index].Id:D}/content" },
                BoxId = boxId,
                WeightGram = 120m,
                CarapaceWidthMm = 85m,
                CarapaceLengthMm = 65m,
                Gender = "Male", InitialCondition = "Khỏe"
            })
            .ToList()
    };
}

private static async Task<bool>
    ExecuteConcurrentRegistrationAsync(
        Scenario scenario,
        RegisterCrabLotCrabsRequest request,
        ConcurrentSaveBarrierInterceptor barrier,
        Guid actorId,
        CancellationToken ct = default)
{
    await using var db = CreateContext(barrier);

    var service = CreateStockingService(
        db,
        actorId);

    try
    {
        var response = await service.RegisterCrabsAsync(
            scenario.LotId,
            request,
            ct);

        Assert.True(response.Success);
        Assert.NotNull(response.Data);

        Assert.Null(
            db.Database.CurrentTransaction);

        return true;
    }
    catch (AppException exception)
        when (exception.StatusCode == 409)
    {
        Assert.Null(
            db.Database.CurrentTransaction);

        return false;
    }
}

private static async Task<string>
    CaptureRegistrationStateAsync(
        Scenario scenario,
        CancellationToken ct = default)
{
    var workflowState =
        await CaptureStateAsync(scenario, ct);

    await using var db = CreateContext();

    var boxIds = scenario.AreaABoxIds
        .Concat(scenario.AreaBBoxIds)
        .ToArray();

    var boxState = await db.Set<Box>()
        .AsNoTracking()
        .Where(item => boxIds.Contains(item.Id))
        .OrderBy(item => item.Id)
        .Select(item => new
        {
            item.Id,
            item.Status,
            item.IsOccupied,
            item.ConcurrencyVersion,
            item.UpdatedAt
        })
        .ToListAsync(ct);

    // Global counts also detect accidentally persisted
    // QR or history records after rollback.
    // Run this test only against the dedicated database.
    return JsonSerializer.Serialize(new
    {
        WorkflowState = workflowState,

        Boxes = boxState,

        CrabCount = await db.Set<Crab>()
            .CountAsync(ct),

        QrCount = await db.Set<QrCode>()
            .CountAsync(ct),

        AllocationCount = await db.Set<CrabBoxAllocation>()
            .CountAsync(ct),

        CrabStatusHistoryCount =
            await db.Set<CrabStatusHistory>()
                .CountAsync(ct),

        CrabWeightHistoryCount =
            await db.Set<CrabWeightHistory>()
                .CountAsync(ct),

        BoxStatusHistoryCount =
            await db.Set<BoxStatusHistory>()
                .CountAsync(ct),

        AuditCount = await db.Set<OperationLog>()
            .CountAsync(ct)
    });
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
            CancellationToken ct = default, bool sameAreaTeam = false)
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
                    sameAreaTeam ? areaA : areaB,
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
            CancellationToken ct = default, bool sameAreaTeam = false)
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

                    StaffUserIds = sameAreaTeam ? [scenario.StaffAId, scenario.StaffBId] : null,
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

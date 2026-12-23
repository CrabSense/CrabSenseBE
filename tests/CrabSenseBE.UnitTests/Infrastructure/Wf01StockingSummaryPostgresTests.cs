
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Net.Http.Json;
using CrabSenseBE.UnitTests.Api;
using Microsoft.Extensions.DependencyInjection;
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
public sealed class Wf08PostgresFactAttribute : FactAttribute
{
    public Wf08PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(
            Environment.GetEnvironmentVariable(
                "CRABSENSE_WF08_TEST_DB")))
        {
            Skip =
                "Requires the isolated WF-08 PostgreSQL database.";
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
public sealed class Wf01StockingSummaryPostgresTests
{
    private const string ConnectionVariable =
    "CRABSENSE_WF08_TEST_DB";

private const string ExecutionProfileVariable =
    "CRABSENSE_WF08_TEST_PROFILE";

private const string ClusterDirectoryVariable =
    "CRABSENSE_WF08_TEST_CLUSTER";

private const string ExpectedHost =
    "127.0.0.1";

private const string LocalProfile =
    "Local";

private const string CiProfile =
    "CI";

private const string Wf09LocalProfile =
    "WF09Local";

private const string Wf09LocalDatabase =
    "crabsense_wf09_integration";

private const int LocalPort =
    55432;

private const int CiPort =
    55440;

private const string LocalDatabase =
    "crabsense_wf08_integration";

private const string CiDatabase =
    "crabsense_wf08_ci";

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


    /// <summary>
/// CT08-01:
/// Verifies canonical summary generation, persisted
/// aggregates, JSONB round-trip and dynamic retrieval.
/// </summary>
[Wf08PostgresFact]
public async Task CT08_01_Generation_PersistsCanonicalSnapshotAndValidRetrieval()
{
    using var timeout =
        new CancellationTokenSource(TimeSpan.FromSeconds(120));

    var ct = timeout.Token;

    var scenario = await SeedScenarioAsync(ct);

    await PrepareActiveRegistrationAsync(scenario, ct);

    var before = await ReadReviewAsync(scenario, ct);

    Assert.False(before.HasSummary);

    // Summary generation must reject incomplete registration.
    var premature =
        await Assert.ThrowsAsync<AppException>(
            () => GenerateAsync(
                scenario,
                Request(before),
                ct));

    Assert.Equal(409, premature.StatusCode);

    await RegisterAllAsync(scenario, ct);

    before = await ReadReviewAsync(scenario, ct);

    Assert.Equal("Missing", before.Validity.Status);
    Assert.Equal(6, before.RegisteredQuantity);

    var generated = await GenerateAsync(
        scenario,
        Request(before),
        ct);

    Assert.Equal(6, generated.TargetQuantity);
    Assert.Equal(6, generated.RegisteredCount);
    Assert.Equal(0, generated.RemainingQuantity);
    Assert.Equal(6, generated.BoxCount);
    Assert.Equal(720m, generated.TotalInitialWeightGram);

    Assert.Equal(
        scenario.StaffAId,
        generated.GeneratedByUserId);

    Assert.Equal(
        scenario.InspectionReportId,
        generated.InspectionReportId);

    Assert.Equal("Draft", generated.Status);
    Assert.Equal(1, generated.Revision);
    Assert.Equal(0L, generated.SummaryConcurrencyVersion);
    Assert.Null(generated.SubmittedAt);

    // Retrieve through an independent DbContext.
    var after = await ReadReviewAsync(scenario, ct);

    Assert.Equal("Valid", after.Validity.Status);
    Assert.Equal(generated.Id, after.Summary!.Id);

    Assert.Equal(
        generated.SourceFingerprint,
        after.Summary.SourceFingerprint);

    Assert.Equal(
        before.LotConcurrencyVersion,
        after.LotConcurrencyVersion);

    Assert.Equal(
        before.AssignmentConcurrencyVersion,
        after.AssignmentConcurrencyVersion);

    Assert.Equal(before.StockedAt, after.StockedAt);

    Assert.Equal("Allocating", after.LotStatus);
    Assert.Equal("InProgress", after.AssignmentStatus);
    Assert.Null(after.ClosedAt);

    await using var db = CreateContext();

    var stored = await db.Set<CrabLotStockingSummary>()
        .AsNoTracking()
        .SingleAsync(
            x => x.CrabLotId == scenario.LotId,
            ct);

    Assert.Equal(generated.Id, stored.Id);
    Assert.Null(stored.InvalidatedAt);

    var lot = await db.Set<CrabLot>()
        .SingleAsync(
            x => x.Id == scenario.LotId,
            ct);

    var assignment = await db.Set<CrabLotStockingAssignment>()
        .SingleAsync(
            x => x.CrabLotId == scenario.LotId,
            ct);

    var resolver =
        new CrabLotStockingSummarySourceResolver(
            new UnitOfWork(db));

    var source = await resolver.ResolveAsync(
        lot,
        assignment,
        ct);

    // Declared live quantity must not override
    // the canonical accepted inspection target.
    Assert.Equal(9, lot.Quantity - lot.DeadOnArrival);
    Assert.Equal(6, source.TargetQuantity);

    Assert.Equal(
        stored.SourceFingerprint,
        CrabLotStockingSummaryFingerprint
            .ComputeFingerprint(source));

    using var json = JsonDocument.Parse(stored.SnapshotJson);

    var measurements =
        json.RootElement.GetProperty("measurements");

    Assert.Equal(
        120m,
        measurements
            .GetProperty("averageInitialWeightGram")
            .GetDecimal());

    Assert.Equal(
        85m,
        measurements
            .GetProperty("averageInitialCarapaceWidthMm")
            .GetDecimal());

    Assert.Equal(
        65m,
        measurements
            .GetProperty("averageInitialCarapaceLengthMm")
            .GetDecimal());

    var gender = Assert.Single(
        json.RootElement
            .GetProperty("genderDistribution")
            .EnumerateArray());

    Assert.Equal(
        "Male",
        gender.GetProperty("value").GetString());

    Assert.Equal(
        6,
        gender.GetProperty("count").GetInt32());

    Assert.Equal(
        6,
        source.Crabs
            .Select(x => x.InitialAllocationId)
            .Distinct()
            .Count());

    Assert.Equal(
        6,
        source.Crabs
            .Select(x => x.InitialMeasurementId)
            .Distinct()
            .Count());

    Assert.Equal(
        scenario.AreaABoxIds.OrderBy(x => x),
        source.Crabs
            .Select(x => x.InitialBoxId)
            .OrderBy(x => x));
}

/// <summary>
/// CT08-02:
/// Verifies HTTP role authorization, persisted
/// ownership, assignment scope and request binding.
/// </summary>
[Wf08PostgresFact]
public async Task CT08_02_Authorization_EnforcesRoleOwnershipAndAssignmentScope()
{
    using var timeout =
        new CancellationTokenSource(TimeSpan.FromSeconds(120));

    var ct = timeout.Token;

    var scenario = await PrepareCompleteAsync(ct);

    var foreign = await SeedScenarioAsync(ct);

    var generated = await GenerateAsync(
        scenario,
        Request(await ReadReviewAsync(scenario, ct)),
        ct);

    var before =
        await CaptureSummaryStateAsync(scenario, ct);

    var correction =
        await CorrectionRequestAsync(scenario, 130m, ct);

    var path =
        $"/api/crab-lots/{scenario.LotId}/stocking/summary";

    var correctionPath =
        $"/api/crab-lots/{scenario.LotId}/stocking/crabs/" +
        $"{correction.CrabId}/registration";

    await using var api = PermissionApiFactory.Create(
        services =>
        {
            services.AddScoped<AppDbContext>(
                _ => CreateContext());

            services.AddScoped<IUnitOfWork, UnitOfWork>();

            services.AddScoped<
                ICrabLotStockingService,
                CrabLotStockingService>();

            // Unrelated controller constructor dependency.
            // The stocking service under test remains real.
            services.AddSingleton(
                Mock.Of<IFarmLotService>());
        });

    var actors = new (
        string? Role,
        Guid? Id,
        int Read,
        int Write)[]
    {
        (null, null, 401, 401),

        ("SystemAdministrator",
            Guid.NewGuid(), 403, 403),

        ("FarmStaff",
            scenario.StaffAId, 200, 200),

        ("FarmStaff",
            scenario.StaffBId, 403, 403),

        ("FarmStaff",
            scenario.StaffCId, 403, 403),

        ("FarmManager",
            scenario.ManagerId, 200, 403),

        ("FarmManager",
            scenario.OtherManagerId, 403, 403),

        ("FarmAdministrator",
            scenario.AdministratorId, 200, 403),

        ("FarmAdministrator",
            foreign.AdministratorId, 403, 403)
    };

    foreach (var actor in actors)
    {
        using var read = await api.SendAsync(
            actor.Role,
            actor.Id,
            HttpMethod.Get,
            path);

        Assert.Equal(
            actor.Read,
            (int)read.StatusCode);

        if (actor.Read == 200)
        {
            using var doc = JsonDocument.Parse(
                await read.Content.ReadAsStringAsync(ct));

            Assert.Equal(
                generated.Id,
                doc.RootElement
                    .GetProperty("data")
                    .GetProperty("summary")
                    .GetProperty("id")
                    .GetGuid());
        }

        // Successful Staff mutations are verified separately
        // after all unauthorized requests have been checked.
        if (actor.Id == scenario.StaffAId)
        {
            continue;
        }

        using var post = await api.SendAsync(
            actor.Role,
            actor.Id,
            HttpMethod.Post,
            path,
            JsonContent.Create(
                Request(
                    await ReadReviewAsync(scenario, ct))));

        Assert.Equal(
            actor.Write,
            (int)post.StatusCode);

        using var patch = await api.SendAsync(
            actor.Role,
            actor.Id,
            HttpMethod.Patch,
            correctionPath,
            JsonContent.Create(correction.Request));

        Assert.Equal(
            actor.Write,
            (int)patch.StatusCode);
    }

    // Nullable replacement fields must be explicitly
    // included in the correction JSON document.
    var malformed = JsonSerializer.SerializeToNode(
        correction.Request,
        new JsonSerializerOptions(
            JsonSerializerDefaults.Web))!
        .AsObject();

    malformed.Remove("notes");

    using var rejected = await api.SendAsync(
        "FarmStaff",
        scenario.StaffAId,
        HttpMethod.Patch,
        correctionPath,
        JsonContent.Create(malformed));

    Assert.Equal(400, (int)rejected.StatusCode);

    // Unauthorized and malformed requests must not
    // modify committed business state.
    Assert.Equal(
        before,
        await CaptureSummaryStateAsync(scenario, ct));

    // Explicit nullable values must bind successfully.
    var noop =
        await CorrectionRequestAsync(scenario, 120m, ct);

    using var accepted = await api.SendAsync(
        "FarmStaff",
        scenario.StaffAId,
        HttpMethod.Patch,
        correctionPath,
        JsonContent.Create(noop.Request));

    Assert.Equal(200, (int)accepted.StatusCode);

    Assert.Equal(
        before,
        await CaptureSummaryStateAsync(scenario, ct));

    // Authorized Staff can explicitly regenerate.
    using var regenerate = await api.SendAsync(
        "FarmStaff",
        scenario.StaffAId,
        HttpMethod.Post,
        path,
        JsonContent.Create(
            Request(
                await ReadReviewAsync(scenario, ct))));

    Assert.Equal(200, (int)regenerate.StatusCode);

    var final = await ReadReviewAsync(scenario, ct);

    Assert.Equal("Valid", final.Validity.Status);
}


/// <summary>
/// CT08-03:
/// Verifies effective correction, audit persistence,
/// explicit invalidation, no-op behavior and regeneration.
/// </summary>
[Wf08PostgresFact]
public async Task CT08_03_Correction_PreservesRegistrationAndInvalidatesDraft()
{
    using var timeout =
        new CancellationTokenSource(TimeSpan.FromSeconds(120));

    var ct = timeout.Token;

    var scenario = await PrepareCompleteAsync(ct);

    var original = await GenerateAsync(
        scenario,
        Request(await ReadReviewAsync(scenario, ct)),
        ct);

    var (id, request) =
        await CorrectionRequestAsync(
            scenario,
            130m,
            ct);

    Crab before;

    await using (var db = CreateContext())
    {
        before = await db.Set<Crab>()
            .AsNoTracking()
            .SingleAsync(x => x.Id == id, ct);
    }

    var corrected = await CorrectAsync(
        scenario,
        id,
        request,
        ct);

    Assert.True(corrected.Changed);
    Assert.NotNull(corrected.CorrectionId);
    Assert.True(corrected.SummaryInvalidated);

    Assert.Equal(
        original.Id,
        corrected.SummaryId);

    Assert.Equal(
        original.SummaryConcurrencyVersion + 1L,
        corrected.SummaryConcurrencyVersion);

    Assert.Equal(
        original.LotConcurrencyVersion + 1u,
        corrected.LotConcurrencyVersion);

    Assert.Equal(
        original.AssignmentConcurrencyVersion,
        corrected.AssignmentConcurrencyVersion);

    Assert.Equal("Allocating", corrected.LotStatus);
    Assert.Equal("InProgress", corrected.AssignmentStatus);
    Assert.Equal(6, corrected.RegisteredQuantity);

    Assert.Equal(
        original.StockedAt,
        corrected.StockedAt);

    Assert.Null(corrected.ClosedAt);

    // Verify actual persisted correction state.
    await using (var db = CreateContext())
    {
        var crab = await db.Set<Crab>()
            .AsNoTracking()
            .SingleAsync(x => x.Id == id, ct);

        Assert.Equal(before.Code, crab.Code);
        Assert.Equal(before.QrCode, crab.QrCode);
        Assert.Equal(before.CrabLotId, crab.CrabLotId);
        Assert.Equal(before.BoxId, crab.BoxId);
        Assert.Equal(before.StockedAt, crab.StockedAt);

        Assert.Equal(
            before.InitialBoxAllocationId,
            crab.InitialBoxAllocationId);

        Assert.Equal(
            before.InitialWeightHistoryId,
            crab.InitialWeightHistoryId);

        // Canonical correction must not overwrite
        // the current operational measurement.
        Assert.Equal(
            before.WeightGram,
            crab.WeightGram);

        Assert.Equal(130m, crab.InitialWeightGram);

        Assert.True(
            crab.ConcurrencyVersion >
                before.ConcurrencyVersion);

        var history = await db.Set<CrabWeightHistory>()
            .SingleAsync(
                x => x.Id == crab.InitialWeightHistoryId,
                ct);

        Assert.Equal(130m, history.WeightGram);

        var audit = await db.Set<CrabEventCorrection>()
            .SingleAsync(
                x => x.CrabId == id,
                ct);

        Assert.Equal(
            corrected.CorrectionId,
            audit.Id);

        Assert.Equal(
            scenario.StaffAId,
            audit.CorrectedByUserId);

        Assert.Equal(
            request.Reason,
            audit.Reason);

        Assert.NotEqual(
            audit.PreviousDataJson,
            audit.NewDataJson);
    }

    var stale = await ReadReviewAsync(scenario, ct);

    Assert.Equal("Stale", stale.Validity.Status);

    Assert.Equal(
        original.SourceFingerprint,
        stale.Summary!.SourceFingerprint);

    Assert.Equal(
        720m,
        stale.Summary.TotalInitialWeightGram);

    // No-op correction must not advance versions
    // or create additional audit records.
    var state =
        await CaptureSummaryStateAsync(scenario, ct);

    var noop =
        await CorrectionRequestAsync(
            scenario,
            130m,
            ct);

    Assert.Equal(id, noop.CrabId);

    var unchanged = await CorrectAsync(
        scenario,
        id,
        noop.Request,
        ct);

    Assert.False(unchanged.Changed);

    Assert.Equal(
        state,
        await CaptureSummaryStateAsync(scenario, ct));

    // Explicit regeneration updates the working draft
    // without creating a new business revision.
    var regenerated = await GenerateAsync(
        scenario,
        Request(stale),
        ct);

    Assert.Equal(original.Id, regenerated.Id);
    Assert.Equal(original.Revision, regenerated.Revision);

    Assert.Equal(
        730m,
        regenerated.TotalInitialWeightGram);

    Assert.Null(regenerated.InvalidatedAt);

    Assert.NotEqual(
        original.SourceFingerprint,
        regenerated.SourceFingerprint);

    var final = await ReadReviewAsync(scenario, ct);

    Assert.Equal("Valid", final.Validity.Status);
}

/// <summary>
/// CT08-04:
/// Verifies dynamic fingerprint mismatch, explicit
/// invalidation and persisted snapshot integrity.
/// </summary>
[Wf08PostgresFact]
public async Task CT08_04_Validity_DetectsStalenessAndSnapshotIntegrityFailures()
{
    using var timeout =
        new CancellationTokenSource(TimeSpan.FromSeconds(120));

    var ct = timeout.Token;

    var scenario = await PrepareCompleteAsync(ct);

    var original = await GenerateAsync(
        scenario,
        Request(await ReadReviewAsync(scenario, ct)),
        ct);

    Assert.Equal(
        "Valid",
        (await ReadReviewAsync(scenario, ct))
            .Validity.Status);

    var (id, _) = await CorrectionRequestAsync(
        scenario,
        130m,
        ct);

    string? originalNotes;

    // Deliberately bypass service invalidation
    // to exercise dynamic fingerprint detection.
    await using (var db = CreateContext())
    {
        var crab = await db.Set<Crab>()
            .SingleAsync(x => x.Id == id, ct);

        originalNotes = crab.InitialRegistrationNotes;

        crab.InitialRegistrationNotes =
            "Out-of-band canonical change";

        await db.SaveChangesAsync(ct);
    }

    var stale = await ReadReviewAsync(scenario, ct);

    Assert.Equal("Stale", stale.Validity.Status);

    Assert.Contains(
        stale.Validity.Findings,
        x => x.Code == "SourceFingerprintMismatch");

    Assert.Null(stale.Summary!.InvalidatedAt);

    // Restoring the canonical source without explicit
    // invalidation must restore fingerprint equality.
    await using (var db = CreateContext())
    {
        var crab = await db.Set<Crab>()
            .SingleAsync(x => x.Id == id, ct);

        crab.InitialRegistrationNotes = originalNotes;

        await db.SaveChangesAsync(ct);
    }

    Assert.Equal(
        "Valid",
        (await ReadReviewAsync(scenario, ct))
            .Validity.Status);

    // A controlled correction followed by reversal
    // must remain stale because invalidation is explicit.
    var change = await CorrectionRequestAsync(
        scenario,
        130m,
        ct);

    await CorrectAsync(
        scenario,
        id,
        change.Request,
        ct);

    var revert = await CorrectionRequestAsync(
        scenario,
        120m,
        ct);

    await CorrectAsync(
        scenario,
        id,
        revert.Request,
        ct);

    stale = await ReadReviewAsync(scenario, ct);

    Assert.Equal("Stale", stale.Validity.Status);

    Assert.Contains(
        stale.Validity.Findings,
        x => x.Code == "ExplicitlyInvalidated");

    var regenerated = await GenerateAsync(
        scenario,
        Request(stale),
        ct);

    Assert.Equal(
        original.SourceFingerprint,
        regenerated.SourceFingerprint);

    // PostgreSQL JSONB accepts a valid JSON document
    // containing an invalid schema-version value type.
    await using (var db = CreateContext())
    {
        var summary =
            await db.Set<CrabLotStockingSummary>()
                .SingleAsync(
                    x => x.Id == original.Id,
                    ct);

        var node = JsonNode
            .Parse(summary.SnapshotJson)!
            .AsObject();

        node["schemaVersion"] = "invalid";

        summary.SnapshotJson = node.ToJsonString();

        await db.SaveChangesAsync(ct);
    }

    var invalid = await ReadReviewAsync(scenario, ct);

    Assert.Equal("Invalid", invalid.Validity.Status);

    Assert.Contains(
        invalid.Validity.Findings,
        x => x.Code == "InvalidSnapshot");

    Assert.True(invalid.HasSummary);
    Assert.Null(invalid.Summary);

    // Restore the JSON document but deliberately
    // corrupt the persisted aggregate.
    await using (var db = CreateContext())
    {
        var summary =
            await db.Set<CrabLotStockingSummary>()
                .SingleAsync(
                    x => x.Id == original.Id,
                    ct);

        summary.SnapshotJson =
            regenerated.Snapshot.GetRawText();

        summary.TotalInitialWeightGram += 1m;

        await db.SaveChangesAsync(ct);
    }

    invalid = await ReadReviewAsync(scenario, ct);

    Assert.Equal("Invalid", invalid.Validity.Status);

    Assert.Contains(
        invalid.Validity.Findings,
        x => x.Code == "AggregateMismatch");

    Assert.Null(invalid.Summary);
}

/// <summary>
/// CT08-05:
/// Verifies deterministic concurrent summary generation
/// and atomic correction rollback after real SQL writes.
/// </summary>
[Wf08PostgresFact]
public async Task CT08_05_ConcurrencyAndPersistenceFailure_RemainAtomic()
{
    using var timeout =
        new CancellationTokenSource(TimeSpan.FromSeconds(180));

    var ct = timeout.Token;

    var scenario = await PrepareCompleteAsync(ct);

    var request =
        Request(await ReadReviewAsync(scenario, ct));

    var barrier =
        new ConcurrentSaveBarrierInterceptor();

    // Each request owns an independent DbContext
    // and a separate PostgreSQL transaction.
    async Task<bool> RunAsync()
    {
        try
        {
            await GenerateAsync(
                scenario,
                request,
                ct,
                barrier);

            return true;
        }
        catch (AppException ex)
            when (ex.StatusCode == 409)
        {
            return false;
        }
    }

    var outcomes = await Task.WhenAll(
        RunAsync(),
        RunAsync());

    // Both requests must reach the persistence boundary.
    Assert.Equal(2, barrier.ArrivalCount);

    Assert.Single(outcomes.Where(x => x));

    Assert.Single(outcomes.Where(x => !x));

    var review = await ReadReviewAsync(scenario, ct);

    Assert.Equal("Valid", review.Validity.Status);

    await using (var db = CreateContext())
    {
        Assert.Equal(
            1,
            await db.Set<CrabLotStockingSummary>()
                .CountAsync(
                    x => x.CrabLotId == scenario.LotId,
                    ct));

        Assert.Equal(
            1,
            await db.OperationLogs.CountAsync(
                x =>
                    x.EntityId == scenario.LotId &&
                    x.Action == "GENERATE_STOCKING_SUMMARY",
                ct));
    }

    // Capture all relevant committed state before
    // injecting a persistence failure.
    var before =
        await CaptureSummaryStateAsync(scenario, ct);

    var correction =
        await CorrectionRequestAsync(
            scenario,
            130m,
            ct);

    var failure =
        new FailAfterSaveInterceptor();

    await using (var db = CreateContext(failure))
    {
        var service = CreateStockingService(
            db,
            scenario.StaffAId);

        var ex =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.CorrectCrabRegistrationAsync(
                    scenario.LotId,
                    correction.CrabId,
                    correction.Request,
                    ct));

        // Only the injected exception is acceptable.
        Assert.Same(failure.Failure, ex);

        Assert.Equal(
            1,
            failure.CompletedSaveCount);

        Assert.True(
            failure.AffectedEntries > 0);

        Assert.True(
            failure.ObservedActiveTransaction);

        Assert.Null(
            db.Database.CurrentTransaction);

        Assert.Empty(
            db.ChangeTracker.Entries());
    }

    // All relational writes must have been rolled back.
    Assert.Equal(
        before,
        await CaptureSummaryStateAsync(scenario, ct));

    // A legitimate retry using the original versions
    // must remain possible.
    var retry = await CorrectAsync(
        scenario,
        correction.CrabId,
        correction.Request,
        ct);

    Assert.True(retry.Changed);

    var final = await ReadReviewAsync(scenario, ct);

    Assert.Equal("Stale", final.Validity.Status);
}

    /// <summary>
    /// CT09-01: Verifies canonical submission, authorization,
    /// optimistic concurrency and committed lifecycle state.
    /// </summary>
    [Wf08PostgresFact]
    public async Task CT09_01_Submission_PersistsAtomicCanonicalTransition()
    {
        using var timeout =
            new CancellationTokenSource(TimeSpan.FromSeconds(120));

        var ct = timeout.Token;
        var scenario = await PrepareCompleteAsync(ct);

        var draft = await GenerateAsync(
            scenario,
            Request(await ReadReviewAsync(scenario, ct)),
            ct);

        var review = await ReadReviewAsync(scenario, ct);

        Assert.Equal("Valid", review.Validity.Status);
        Assert.Equal("Draft", draft.Status);

        var request = new SubmitCrabLotStockingSummaryRequest
        {
            ExpectedLotVersion = review.LotConcurrencyVersion,
            ExpectedAssignmentVersion =
                review.AssignmentConcurrencyVersion,
            ExpectedSummaryVersion =
                draft.SummaryConcurrencyVersion
        };

        CrabLotStockingSummary original;

        await using (var db = CreateContext())
        {
            original = await db.Set<CrabLotStockingSummary>()
                .AsNoTracking()
                .SingleAsync(x => x.Id == draft.Id, ct);
        }

        var before = await CaptureSummaryStateAsync(scenario, ct);

        // Unauthorized actors must not mutate committed state.
        foreach (var actorId in new[]
        {
            scenario.StaffBId,
            scenario.StaffCId,
            scenario.ManagerId,
            scenario.OtherManagerId,
            scenario.AdministratorId
        })
        {
            await using var db = CreateContext();

            var service = CreateStockingService(db, actorId);

            var denied = await Assert.ThrowsAsync<AppException>(
                () => service.SubmitStockingSummaryAsync(
                    scenario.LotId, draft.Id, request, ct));

            Assert.Equal(403, denied.StatusCode);
        }

        // Required versions must be explicitly supplied.
        await using (var db = CreateContext())
        {
            var service = CreateStockingService(
                db, scenario.StaffAId);

            var invalid = await Assert.ThrowsAsync<AppException>(
                () => service.SubmitStockingSummaryAsync(
                    scenario.LotId,
                    draft.Id,
                    new SubmitCrabLotStockingSummaryRequest
                    {
                        ExpectedLotVersion =
                            request.ExpectedLotVersion,
                        ExpectedAssignmentVersion =
                            request.ExpectedAssignmentVersion
                    },
                    ct));

            Assert.Equal(400, invalid.StatusCode);
        }

        // Each concurrency token is an independent requirement.
        var staleRequests =
            new[]
            {
                new SubmitCrabLotStockingSummaryRequest
                {
                    ExpectedLotVersion =
                        review.LotConcurrencyVersion + 1u,
                    ExpectedAssignmentVersion =
                        request.ExpectedAssignmentVersion,
                    ExpectedSummaryVersion =
                        request.ExpectedSummaryVersion
                },
                new SubmitCrabLotStockingSummaryRequest
                {
                    ExpectedLotVersion =
                        request.ExpectedLotVersion,
                    ExpectedAssignmentVersion =
                        review.AssignmentConcurrencyVersion + 1L,
                    ExpectedSummaryVersion =
                        request.ExpectedSummaryVersion
                },
                new SubmitCrabLotStockingSummaryRequest
                {
                    ExpectedLotVersion =
                        request.ExpectedLotVersion,
                    ExpectedAssignmentVersion =
                        request.ExpectedAssignmentVersion,
                    ExpectedSummaryVersion =
                        draft.SummaryConcurrencyVersion + 1L
                }
            };

        foreach (var stale in staleRequests)
        {
            await using var db = CreateContext();

            var service = CreateStockingService(
                db, scenario.StaffAId);

            var conflict = await Assert.ThrowsAsync<AppException>(
                () => service.SubmitStockingSummaryAsync(
                    scenario.LotId, draft.Id, stale, ct));

            Assert.Equal(409, conflict.StatusCode);
        }

        Assert.Equal(
            before,
            await CaptureSummaryStateAsync(scenario, ct));

        CrabLotStockingSummaryWorkflowResultDto submitted;

        // Execute the authorized canonical transition.
        await using (var db = CreateContext())
        {
            var service = CreateStockingService(
                db, scenario.StaffAId);

            var response = await service.SubmitStockingSummaryAsync(
                scenario.LotId, draft.Id, request, ct);

            Assert.True(response.Success);

            submitted =
                Assert.IsType<CrabLotStockingSummaryWorkflowResultDto>(
                    response.Data);

            Assert.Null(db.Database.CurrentTransaction);
        }

        Assert.Equal(scenario.LotId, submitted.CrabLotId);
        Assert.Equal(draft.Id, submitted.SummaryId);
        Assert.Equal(draft.StockingAssignmentId,
            submitted.StockingAssignmentId);

        Assert.Equal(draft.Revision, submitted.Revision);
        Assert.Equal("Submitted", submitted.SummaryStatus);
        Assert.Equal("PendingApproval", submitted.LotStatus);
        Assert.Equal("SummarySubmitted", submitted.AssignmentStatus);

        Assert.Equal(
            review.LotConcurrencyVersion + 1u,
            submitted.LotConcurrencyVersion);

        Assert.Equal(
            review.AssignmentConcurrencyVersion + 1L,
            submitted.AssignmentConcurrencyVersion);

        Assert.Equal(
            draft.SummaryConcurrencyVersion + 1L,
            submitted.SummaryConcurrencyVersion);

        Assert.Equal(scenario.StaffAId, submitted.SubmittedByUserId);
        Assert.NotNull(submitted.SubmittedAt);
        Assert.Equal(DateTimeKind.Utc, submitted.SubmittedAt!.Value.Kind);
        Assert.Null(submitted.ReviewedAt);
        Assert.Null(submitted.ReviewedByUserId);
        Assert.Null(submitted.ReviewNotes);
        Assert.Equal(review.StockedAt, submitted.StockedAt);
        Assert.Null(submitted.ClosedAt);

        // Verify committed rows using an independent context.
        await using (var db = CreateContext())
        {
            var lot = await db.Set<CrabLot>()
                .AsNoTracking()
                .SingleAsync(x => x.Id == scenario.LotId, ct);

            var assignment = await db.Set<CrabLotStockingAssignment>()
                .AsNoTracking()
                .SingleAsync(x => x.Id == draft.StockingAssignmentId, ct);

            var stored = await db.Set<CrabLotStockingSummary>()
                .AsNoTracking()
                .SingleAsync(x => x.Id == draft.Id, ct);

            Assert.Equal(CrabLotStatuses.PendingApproval, lot.Status);
            Assert.Equal("SummarySubmitted", assignment.Status.ToString());
            Assert.Equal("Submitted", stored.Status);

            Assert.Equal(submitted.LotConcurrencyVersion,
                lot.ConcurrencyVersion);

            Assert.Equal(submitted.AssignmentConcurrencyVersion,
                assignment.ConcurrencyVersion);

            Assert.Equal(submitted.SummaryConcurrencyVersion,
                stored.ConcurrencyVersion);

            Assert.Equal(scenario.StaffAId, stored.SubmittedByUserId);
            Assert.NotNull(stored.SubmittedAt);
            Assert.Null(stored.ReviewedAt);
            Assert.Null(stored.ReviewedByUserId);
            Assert.Null(stored.ReviewNotes);

            // Compare persisted timestamps to avoid database
            // timestamp precision differences.
            Assert.Equal(stored.SubmittedAt, stored.UpdatedAt);
            Assert.Equal(stored.SubmittedAt, assignment.UpdatedAt);
            Assert.Equal(stored.SubmittedAt, lot.UpdatedAt);

            Assert.Equal(review.StockedAt, lot.StockedAt);
            Assert.Equal(lot.StockedAt, assignment.StartedAt);
            Assert.Null(lot.ClosedAt);

            Assert.Equal(original.SnapshotJson, stored.SnapshotJson);
            Assert.Equal(original.SourceFingerprint,
                stored.SourceFingerprint);

            Assert.Equal(original.GeneratedAt, stored.GeneratedAt);
            Assert.Equal(original.GeneratedByUserId,
                stored.GeneratedByUserId);

            Assert.Equal(original.CreatedAt, stored.CreatedAt);
            Assert.Equal(original.RegisteredCount, stored.RegisteredCount);
            Assert.Equal(original.BoxCount, stored.BoxCount);
            Assert.Equal(original.TotalInitialWeightGram,
                stored.TotalInitialWeightGram);

            Assert.Equal(original.Notes, stored.Notes);
            Assert.Equal(original.InvalidatedAt, stored.InvalidatedAt);

            Assert.Equal(
                1,
                await db.Set<CrabLotStockingSummary>()
                    .CountAsync(x => x.CrabLotId == scenario.LotId, ct));

            var audit = await db.OperationLogs.AsNoTracking()
                .SingleAsync(
                    x => x.EntityId == scenario.LotId &&
                         x.Action == "SUBMIT_STOCKING_SUMMARY",
                    ct);

            Assert.Equal(scenario.StaffAId, audit.UserId);
        }

        var pending = await ReadReviewAsync(scenario, ct);

        Assert.Equal("PendingApproval", pending.LotStatus);
        Assert.Equal("SummarySubmitted", pending.AssignmentStatus);
        Assert.Equal("Valid", pending.Validity.Status);
        Assert.Equal("Submitted", pending.Summary!.Status);

        var committed =
            await CaptureSummaryStateAsync(scenario, ct);

        // A duplicate request must fail even with current versions.
        await using (var db = CreateContext())
        {
            var service = CreateStockingService(
                db, scenario.StaffAId);

            var duplicate = await Assert.ThrowsAsync<AppException>(
                () => service.SubmitStockingSummaryAsync(
                    scenario.LotId,
                    draft.Id,
                    new SubmitCrabLotStockingSummaryRequest
                    {
                        ExpectedLotVersion =
                            submitted.LotConcurrencyVersion,
                        ExpectedAssignmentVersion =
                            submitted.AssignmentConcurrencyVersion,
                        ExpectedSummaryVersion =
                            submitted.SummaryConcurrencyVersion
                    },
                    ct));

            Assert.Equal(409, duplicate.StatusCode);
        }

        Assert.Equal(
            committed,
            await CaptureSummaryStateAsync(scenario, ct));
    }

    /// <summary>
    /// CT09-02: Verifies review role authorization and the
    /// independence of Manager review from Staff activation.
    /// </summary>
    [Wf08PostgresFact]
    public async Task CT09_02_Review_EnforcesResponsibleManagerAuthorization()
    {
        using var timeout =
            new CancellationTokenSource(TimeSpan.FromSeconds(120));

        var ct = timeout.Token;

        var scenario = await PrepareCompleteAsync(ct);
        var foreign = await SeedScenarioAsync(ct);

        var draft = await GenerateAsync(
            scenario,
            Request(await ReadReviewAsync(scenario, ct)),
            ct);

        CrabLotStockingSummaryWorkflowResultDto submitted;

        await using (var db = CreateContext())
        {
            var service = CreateStockingService(
                db, scenario.StaffAId);

            var response = await service.SubmitStockingSummaryAsync(
                scenario.LotId,
                draft.Id,
                new SubmitCrabLotStockingSummaryRequest
                {
                    ExpectedLotVersion = draft.LotConcurrencyVersion,
                    ExpectedAssignmentVersion =
                        draft.AssignmentConcurrencyVersion,
                    ExpectedSummaryVersion =
                        draft.SummaryConcurrencyVersion
                },
                ct);

            Assert.True(response.Success);

            submitted =
                Assert.IsType<CrabLotStockingSummaryWorkflowResultDto>(
                    response.Data);
        }

        var approval = new ApproveCrabLotStockingSummaryRequest
        {
            ExpectedLotVersion = submitted.LotConcurrencyVersion,
            ExpectedAssignmentVersion =
                submitted.AssignmentConcurrencyVersion,
            ExpectedSummaryVersion =
                submitted.SummaryConcurrencyVersion,
            ReviewNotes = "Authorized Manager review"
        };

        var rejection = new RejectCrabLotStockingSummaryRequest
        {
            ExpectedLotVersion = submitted.LotConcurrencyVersion,
            ExpectedAssignmentVersion =
                submitted.AssignmentConcurrencyVersion,
            ExpectedSummaryVersion =
                submitted.SummaryConcurrencyVersion,
            RejectionReason = "Authorization test"
        };

        var before = await CaptureSummaryStateAsync(scenario, ct);

        var path =
            $"/api/crab-lots/{scenario.LotId}/stocking/summary/{draft.Id}";

        await using var api = PermissionApiFactory.Create(
            services =>
            {
                services.AddScoped<AppDbContext>(
                    _ => CreateContext());

                services.AddScoped<IUnitOfWork, UnitOfWork>();

                services.AddScoped<
                    ICrabLotStockingService,
                    CrabLotStockingService>();

                // Closure is not exercised in this test.
                services.AddSingleton(Mock.Of<IFarmLotService>());
            });

        var deniedActors = new (
            string? Role,
            Guid? Id,
            int Expected)[]
        {
            (null, null, 401),
            ("SystemAdministrator", Guid.NewGuid(), 403),
            ("FarmAdministrator", scenario.AdministratorId, 403),
            ("FarmAdministrator", foreign.AdministratorId, 403),
            ("FarmStaff", scenario.StaffAId, 403),
            ("FarmStaff", scenario.StaffBId, 403),
            ("FarmManager", scenario.OtherManagerId, 403),
            ("FarmManager", foreign.ManagerId, 403)
        };

        foreach (var actor in deniedActors)
        {
            using var approveResponse = await api.SendAsync(
                actor.Role,
                actor.Id,
                HttpMethod.Post,
                $"{path}/approve",
                JsonContent.Create(approval));

            Assert.Equal(
                actor.Expected,
                (int)approveResponse.StatusCode);

            using var rejectResponse = await api.SendAsync(
                actor.Role,
                actor.Id,
                HttpMethod.Post,
                $"{path}/reject",
                JsonContent.Create(rejection));

            Assert.Equal(
                actor.Expected,
                (int)rejectResponse.StatusCode);
        }

        Assert.Equal(
            before,
            await CaptureSummaryStateAsync(scenario, ct));

        // Persisted Manager deactivation must revoke review access.
        await using (var db = CreateContext())
        {
            var manager = await db.AppUsers.SingleAsync(
                x => x.Id == scenario.ManagerId, ct);

            manager.IsActive = false;

            await db.SaveChangesAsync(ct);
        }

        await using (var db = CreateContext())
        {
            var service = CreateStockingService(
                db, scenario.ManagerId);

            var deniedApproval = await Assert.ThrowsAsync<AppException>(
                () => service.ApproveStockingSummaryAsync(
                    scenario.LotId, draft.Id, approval, ct));

            Assert.Equal(401, deniedApproval.StatusCode);

            var deniedRejection = await Assert.ThrowsAsync<AppException>(
                () => service.RejectStockingSummaryAsync(
                    scenario.LotId, draft.Id, rejection, ct));

            Assert.Equal(401, deniedRejection.StatusCode);
        }

        Assert.Equal(
            before,
            await CaptureSummaryStateAsync(scenario, ct));

        // Restore the responsible Manager and deactivate
        // the historical submitting Staff.
        await using (var db = CreateContext())
        {
            var manager = await db.AppUsers.SingleAsync(
                x => x.Id == scenario.ManagerId, ct);

            var staff = await db.AppUsers.SingleAsync(
                x => x.Id == scenario.StaffAId, ct);

            manager.IsActive = true;
            staff.IsActive = false;

            await db.SaveChangesAsync(ct);
        }

        // The inactive Staff must no longer have read access.
        await using (var db = CreateContext())
        {
            var service = CreateStockingService(
                db, scenario.StaffAId);

            var denied = await Assert.ThrowsAsync<AppException>(
                () => service.GetStockingSummaryAsync(
                    scenario.LotId, ct));

            Assert.Equal(401, denied.StatusCode);
        }

        Assert.Equal(
            before,
            await CaptureSummaryStateAsync(scenario, ct));

        // Review remains available to the active responsible Manager.
        using var accepted = await api.SendAsync(
            "FarmManager",
            scenario.ManagerId,
            HttpMethod.Post,
            $"{path}/approve",
            JsonContent.Create(approval));

        Assert.Equal(200, (int)accepted.StatusCode);

        using var document = JsonDocument.Parse(
            await accepted.Content.ReadAsStringAsync(ct));

        var data = document.RootElement.GetProperty("data");

        Assert.Equal("Approved",
            data.GetProperty("summaryStatus").GetString());

        Assert.Equal("Completed",
            data.GetProperty("lotStatus").GetString());

        Assert.Equal("Completed",
            data.GetProperty("assignmentStatus").GetString());

        Assert.Equal(scenario.ManagerId,
            data.GetProperty("reviewedByUserId").GetGuid());

        // Verify persisted actor identities and review audit.
        await using (var db = CreateContext())
        {
            var staff = await db.AppUsers.AsNoTracking()
                .SingleAsync(x => x.Id == scenario.StaffAId, ct);

            Assert.False(staff.IsActive);

            var summary = await db.Set<CrabLotStockingSummary>()
                .AsNoTracking()
                .SingleAsync(x => x.Id == draft.Id, ct);

            Assert.Equal("Approved", summary.Status);
            Assert.Equal(scenario.StaffAId, summary.SubmittedByUserId);
            Assert.Equal(scenario.ManagerId, summary.ReviewedByUserId);
            Assert.Equal(approval.ReviewNotes, summary.ReviewNotes);
            Assert.NotNull(summary.ReviewedAt);

            Assert.Equal(
                submitted.SummaryConcurrencyVersion + 1L,
                summary.ConcurrencyVersion);

            var audit = await db.OperationLogs.AsNoTracking()
                .SingleAsync(
                    x => x.EntityId == scenario.LotId &&
                         x.Action == "APPROVE_STOCKING_SUMMARY",
                    ct);

            Assert.Equal(scenario.ManagerId, audit.UserId);

            Assert.False(
                await db.OperationLogs.AnyAsync(
                    x => x.EntityId == scenario.LotId &&
                         x.Action == "REJECT_STOCKING_SUMMARY",
                    ct));
        }
    }

    /// <summary>
    /// CT09-03: Verifies rejection of an invalid submitted
    /// summary, immutable revision history, registration
    /// correction and canonical resubmission.
    /// </summary>
    [Wf08PostgresFact]
    public async Task CT09_03_Rejection_PreservesHistoryAndAllowsResubmission()
    {
        using var timeout =
            new CancellationTokenSource(TimeSpan.FromSeconds(180));

        var ct = timeout.Token;
        var scenario = await PrepareCompleteAsync(ct);

        var draft = await GenerateAsync(
            scenario,
            Request(await ReadReviewAsync(scenario, ct)),
            ct);

        Assert.Equal(1, draft.Revision);
        Assert.Equal("Draft", draft.Status);

        CrabLotStockingSummaryWorkflowResultDto submitted;

        await using (var db = CreateContext())
        {
            var service = CreateStockingService(
                db, scenario.StaffAId);

            var response = await service.SubmitStockingSummaryAsync(
                scenario.LotId,
                draft.Id,
                new SubmitCrabLotStockingSummaryRequest
                {
                    ExpectedLotVersion =
                        draft.LotConcurrencyVersion,
                    ExpectedAssignmentVersion =
                        draft.AssignmentConcurrencyVersion,
                    ExpectedSummaryVersion =
                        draft.SummaryConcurrencyVersion
                },
                ct);

            Assert.True(response.Success);

            submitted =
                Assert.IsType<CrabLotStockingSummaryWorkflowResultDto>(
                    response.Data);
        }

        Assert.Equal("Submitted", submitted.SummaryStatus);

        // Submitted summaries cannot be regenerated or
        // corrected while Manager review is pending.
        var pendingReview = await ReadReviewAsync(scenario, ct);

        Assert.Equal("Valid", pendingReview.Validity.Status);

        var pendingCorrection =
            await CorrectionRequestAsync(scenario, 130m, ct);

        var pendingState =
            await CaptureSummaryStateAsync(scenario, ct);

        var regenerateConflict =
            await Assert.ThrowsAsync<AppException>(
                () => GenerateAsync(
                    scenario,
                    Request(pendingReview),
                    ct));

        Assert.Equal(409, regenerateConflict.StatusCode);

        var correctionConflict =
            await Assert.ThrowsAsync<AppException>(
                () => CorrectAsync(
                    scenario,
                    pendingCorrection.CrabId,
                    pendingCorrection.Request,
                    ct));

        Assert.Equal(409, correctionConflict.StatusCode);

        Assert.Equal(
            pendingState,
            await CaptureSummaryStateAsync(scenario, ct));

        // Deliberately simulate historical payload corruption.
        // This is isolated test setup, not an authorized
        // production workflow mutation.
        await using (var db = CreateContext())
        {
            var summary = await db.Set<CrabLotStockingSummary>()
                .SingleAsync(x => x.Id == draft.Id, ct);

            var snapshot = JsonNode.Parse(summary.SnapshotJson)!
                .AsObject();

            snapshot["schemaVersion"] = "invalid";

            summary.SnapshotJson = snapshot.ToJsonString();

            await db.SaveChangesAsync(ct);
        }

        CrabLotStockingSummary invalidSubmitted;

        await using (var db = CreateContext())
        {
            invalidSubmitted =
                await db.Set<CrabLotStockingSummary>()
                    .AsNoTracking()
                    .SingleAsync(x => x.Id == draft.Id, ct);
        }

        var invalidReview = await ReadReviewAsync(scenario, ct);

        Assert.Equal("Invalid", invalidReview.Validity.Status);
        Assert.True(invalidReview.HasSummary);
        Assert.Null(invalidReview.Summary);

        Assert.False(
            invalidReview.Validity.RequiresRegeneration);

        Assert.Equal(
            draft.Id,
            invalidReview.CurrentSummaryMetadata!.SummaryId);

        Assert.Equal(
            "Submitted",
            invalidReview.CurrentSummaryMetadata.Status);

        var approveRequest =
            new ApproveCrabLotStockingSummaryRequest
            {
                ExpectedLotVersion =
                    invalidReview.LotConcurrencyVersion,
                ExpectedAssignmentVersion =
                    invalidReview.AssignmentConcurrencyVersion,
                ExpectedSummaryVersion =
                    invalidSubmitted.ConcurrencyVersion
            };

        var rejectRequest =
            new RejectCrabLotStockingSummaryRequest
            {
                ExpectedLotVersion =
                    approveRequest.ExpectedLotVersion,
                ExpectedAssignmentVersion =
                    approveRequest.ExpectedAssignmentVersion,
                ExpectedSummaryVersion =
                    approveRequest.ExpectedSummaryVersion,
                RejectionReason =
                    "  Invalid submitted snapshot; review registration.  "
            };

        var beforeReject =
            await CaptureSummaryStateAsync(scenario, ct);

        // Approval must fail despite valid authorization
        // and current optimistic concurrency versions.
        await using (var db = CreateContext())
        {
            var service = CreateStockingService(
                db, scenario.ManagerId);

            var conflict = await Assert.ThrowsAsync<AppException>(
                () => service.ApproveStockingSummaryAsync(
                    scenario.LotId,
                    draft.Id,
                    approveRequest,
                    ct));

            Assert.Equal(409, conflict.StatusCode);
        }

        // Rejection requires a nonblank reason.
        await using (var db = CreateContext())
        {
            var service = CreateStockingService(
                db, scenario.ManagerId);

            var invalidReason =
                await Assert.ThrowsAsync<AppException>(
                    () => service.RejectStockingSummaryAsync(
                        scenario.LotId,
                        draft.Id,
                        new RejectCrabLotStockingSummaryRequest
                        {
                            ExpectedLotVersion =
                                rejectRequest.ExpectedLotVersion,
                            ExpectedAssignmentVersion =
                                rejectRequest.ExpectedAssignmentVersion,
                            ExpectedSummaryVersion =
                                rejectRequest.ExpectedSummaryVersion,
                            RejectionReason = "   "
                        },
                        ct));

            Assert.Equal(400, invalidReason.StatusCode);
        }

        Assert.Equal(
            beforeReject,
            await CaptureSummaryStateAsync(scenario, ct));

        // Rejection must not require the corrupted snapshot
        // to pass approval integrity validation.
        CrabLotStockingSummaryWorkflowResultDto rejected;

        await using (var db = CreateContext())
        {
            var service = CreateStockingService(
                db, scenario.ManagerId);

            var response = await service.RejectStockingSummaryAsync(
                scenario.LotId,
                draft.Id,
                rejectRequest,
                ct);

            Assert.True(response.Success);

            rejected =
                Assert.IsType<CrabLotStockingSummaryWorkflowResultDto>(
                    response.Data);

            Assert.Null(db.Database.CurrentTransaction);
        }

        Assert.Equal(draft.Id, rejected.SummaryId);
        Assert.Equal(1, rejected.Revision);
        Assert.Equal("Rejected", rejected.SummaryStatus);
        Assert.Equal("Allocating", rejected.LotStatus);
        Assert.Equal("InProgress", rejected.AssignmentStatus);

        Assert.Equal(
            invalidReview.LotConcurrencyVersion + 1u,
            rejected.LotConcurrencyVersion);

        Assert.Equal(
            invalidReview.AssignmentConcurrencyVersion + 1L,
            rejected.AssignmentConcurrencyVersion);

        Assert.Equal(
            invalidSubmitted.ConcurrencyVersion + 1L,
            rejected.SummaryConcurrencyVersion);

        Assert.Equal(scenario.StaffAId, rejected.SubmittedByUserId);
        Assert.Equal(scenario.ManagerId, rejected.ReviewedByUserId);
        Assert.NotNull(rejected.ReviewedAt);

        Assert.Equal(
            rejectRequest.RejectionReason!.Trim(),
            rejected.ReviewNotes);

        Assert.Equal(draft.StockedAt, rejected.StockedAt);
        Assert.Null(rejected.ClosedAt);

        // Capture the historical row without navigation
        // properties or tracked entity state.
        async Task<CrabLotStockingSummary> ReadHistoricalAsync()
        {
            await using var db = CreateContext();

            return await db.Set<CrabLotStockingSummary>()
                .AsNoTracking()
                .SingleAsync(x => x.Id == draft.Id, ct);
        }

        var historical = await ReadHistoricalAsync();

        Assert.Equal("Rejected", historical.Status);
        Assert.Equal(invalidSubmitted.Id, historical.Id);

        Assert.Equal(
            invalidSubmitted.SnapshotJson,
            historical.SnapshotJson);

        Assert.Equal(
            invalidSubmitted.SourceFingerprint,
            historical.SourceFingerprint);

        Assert.Equal(
            invalidSubmitted.SubmittedAt,
            historical.SubmittedAt);

        Assert.Equal(
            invalidSubmitted.SubmittedByUserId,
            historical.SubmittedByUserId);

        Assert.Equal(
            invalidSubmitted.GeneratedAt,
            historical.GeneratedAt);

        Assert.Equal(
            invalidSubmitted.GeneratedByUserId,
            historical.GeneratedByUserId);

        Assert.Equal(
            invalidSubmitted.CreatedAt,
            historical.CreatedAt);

        Assert.Equal(
            invalidSubmitted.RegisteredCount,
            historical.RegisteredCount);

        Assert.Equal(
            invalidSubmitted.BoxCount,
            historical.BoxCount);

        Assert.Equal(
            invalidSubmitted.TotalInitialWeightGram,
            historical.TotalInitialWeightGram);

        Assert.Equal(
            invalidSubmitted.Notes,
            historical.Notes);

        Assert.Equal(
            invalidSubmitted.InvalidatedAt,
            historical.InvalidatedAt);

        Assert.Equal(
            invalidSubmitted.CrabLotId,
            historical.CrabLotId);

        Assert.Equal(
            invalidSubmitted.StockingAssignmentId,
            historical.StockingAssignmentId);

        Assert.Equal(
            invalidSubmitted.FarmingAreaId,
            historical.FarmingAreaId);

        Assert.Equal(
            invalidSubmitted.ResponsibleManagerId,
            historical.ResponsibleManagerId);

        Assert.Equal(scenario.ManagerId, historical.ReviewedByUserId);
        Assert.Equal(rejected.ReviewNotes, historical.ReviewNotes);
        Assert.Equal(historical.ReviewedAt, historical.UpdatedAt);

        // Compare every persisted summary field when
        // checking the immutability of the rejected revision.
        static string HistoricalState(CrabLotStockingSummary x)
        {
            return JsonSerializer.Serialize(new
            {
                x.Id,
                x.CrabLotId,
                x.StockingAssignmentId,
                x.FarmingAreaId,
                x.ResponsibleManagerId,
                x.GeneratedByUserId,
                x.GeneratedAt,
                x.Revision,
                x.Status,
                x.RegisteredCount,
                x.BoxCount,
                x.TotalInitialWeightGram,
                x.SnapshotJson,
                x.SourceFingerprint,
                x.Notes,
                x.InvalidatedAt,
                x.ConcurrencyVersion,
                x.SubmittedByUserId,
                x.SubmittedAt,
                x.ReviewedByUserId,
                x.ReviewedAt,
                x.ReviewNotes,
                x.CreatedAt,
                x.UpdatedAt
            });
        }

        var immutableHistory = HistoricalState(historical);

        var afterRejection = await ReadReviewAsync(scenario, ct);

        Assert.Null(afterRejection.Summary);
        Assert.Null(afterRejection.CurrentSummaryMetadata);

        Assert.Equal(
            draft.Id,
            afterRejection.LatestRejectedSummaryMetadata!.SummaryId);

        Assert.Equal(1, afterRejection.HistoryCount);

        // The previous rejected revision is not a working
        // mutation target.
        var correction =
            await CorrectionRequestAsync(scenario, 130m, ct);

        Assert.Null(correction.Request.ExpectedSummaryVersion);

        var corrected = await CorrectAsync(
            scenario,
            correction.CrabId,
            correction.Request,
            ct);

        Assert.True(corrected.Changed);
        Assert.NotNull(corrected.CorrectionId);
        Assert.False(corrected.SummaryInvalidated);
        Assert.Null(corrected.SummaryId);
        Assert.Null(corrected.SummaryConcurrencyVersion);

        Assert.Equal("Allocating", corrected.LotStatus);
        Assert.Equal("InProgress", corrected.AssignmentStatus);

        Assert.Equal(
            immutableHistory,
            HistoricalState(await ReadHistoricalAsync()));

        // A new working revision must be generated with
        // a fresh identity and a monotonic revision number.
        var generationRequest =
            Request(await ReadReviewAsync(scenario, ct));

        Assert.Null(generationRequest.ExpectedSummaryVersion);

        var revision2 = await GenerateAsync(
            scenario,
            generationRequest,
            ct);

        Assert.NotEqual(draft.Id, revision2.Id);
        Assert.Equal(2, revision2.Revision);
        Assert.Equal("Draft", revision2.Status);
        Assert.Equal(0L, revision2.SummaryConcurrencyVersion);

        Assert.Equal(draft.StockingAssignmentId,
            revision2.StockingAssignmentId);

        Assert.Equal(6, revision2.RegisteredCount);
        Assert.Equal(6, revision2.BoxCount);
        Assert.Equal(730m, revision2.TotalInitialWeightGram);

        Assert.NotEqual(
            draft.SourceFingerprint,
            revision2.SourceFingerprint);

        Assert.Null(revision2.SubmittedAt);
        Assert.Null(revision2.SubmittedByUserId);
        Assert.Null(revision2.InvalidatedAt);

        Assert.Equal(
            immutableHistory,
            HistoricalState(await ReadHistoricalAsync()));

        var currentReview = await ReadReviewAsync(scenario, ct);

        Assert.Equal("Valid", currentReview.Validity.Status);
        Assert.Equal(revision2.Id, currentReview.Summary!.Id);
        Assert.Equal(2, currentReview.HistoryCount);

        // The new current versions must not authorize
        // submission of the old rejected identity.
        var submitRevision2 =
            new SubmitCrabLotStockingSummaryRequest
            {
                ExpectedLotVersion =
                    currentReview.LotConcurrencyVersion,
                ExpectedAssignmentVersion =
                    currentReview.AssignmentConcurrencyVersion,
                ExpectedSummaryVersion =
                    revision2.SummaryConcurrencyVersion
            };

        var beforeResubmission =
            await CaptureSummaryStateAsync(scenario, ct);

        await using (var db = CreateContext())
        {
            var service = CreateStockingService(
                db, scenario.StaffAId);

            var oldIdentity =
                await Assert.ThrowsAsync<AppException>(
                    () => service.SubmitStockingSummaryAsync(
                        scenario.LotId,
                        draft.Id,
                        submitRevision2,
                        ct));

            Assert.Equal(409, oldIdentity.StatusCode);
        }

        Assert.Equal(
            beforeResubmission,
            await CaptureSummaryStateAsync(scenario, ct));

        CrabLotStockingSummaryWorkflowResultDto resubmitted;

        await using (var db = CreateContext())
        {
            var service = CreateStockingService(
                db, scenario.StaffAId);

            var response = await service.SubmitStockingSummaryAsync(
                scenario.LotId,
                revision2.Id,
                submitRevision2,
                ct);

            Assert.True(response.Success);

            resubmitted =
                Assert.IsType<CrabLotStockingSummaryWorkflowResultDto>(
                    response.Data);
        }

        Assert.Equal(revision2.Id, resubmitted.SummaryId);
        Assert.Equal(2, resubmitted.Revision);
        Assert.Equal("Submitted", resubmitted.SummaryStatus);
        Assert.Equal("PendingApproval", resubmitted.LotStatus);
        Assert.Equal("SummarySubmitted", resubmitted.AssignmentStatus);

        Assert.Equal(
            currentReview.LotConcurrencyVersion + 1u,
            resubmitted.LotConcurrencyVersion);

        Assert.Equal(
            currentReview.AssignmentConcurrencyVersion + 1L,
            resubmitted.AssignmentConcurrencyVersion);

        Assert.Equal(1L, resubmitted.SummaryConcurrencyVersion);
        Assert.Equal(draft.StockedAt, resubmitted.StockedAt);
        Assert.Null(resubmitted.ClosedAt);

        Assert.Equal(
            immutableHistory,
            HistoricalState(await ReadHistoricalAsync()));

        // Old review requests remain invalid after a new
        // revision has entered the same lifecycle state.
        var beforeFinalReads =
            await CaptureSummaryStateAsync(scenario, ct);

        await using (var db = CreateContext())
        {
            var service = CreateStockingService(
                db, scenario.ManagerId);

            var oldApproval =
                await Assert.ThrowsAsync<AppException>(
                    () => service.ApproveStockingSummaryAsync(
                        scenario.LotId,
                        draft.Id,
                        approveRequest,
                        ct));

            Assert.Equal(409, oldApproval.StatusCode);

            var oldRejection =
                await Assert.ThrowsAsync<AppException>(
                    () => service.RejectStockingSummaryAsync(
                        scenario.LotId,
                        draft.Id,
                        rejectRequest,
                        ct));

            Assert.Equal(409, oldRejection.StatusCode);
        }

        // Read history using production services and an
        // independent context.
        await using (var db = CreateContext())
        {
            var service = CreateStockingService(
                db, scenario.ManagerId);

            var response =
                await service.GetStockingSummaryHistoryAsync(
                    scenario.LotId,
                    ct);

            Assert.True(response.Success);

            var history =
                Assert.IsType<CrabLotStockingSummaryHistoryDto>(
                    response.Data);

            Assert.Equal(2, history.HistoryCount);
            Assert.Equal(revision2.Id, history.CurrentSummaryId);

            Assert.Collection(
                history.Revisions,
                first =>
                {
                    Assert.Equal(draft.Id, first.SummaryId);
                    Assert.Equal(1, first.Revision);
                    Assert.Equal("Rejected", first.Status);

                    Assert.Equal(
                        historical.ConcurrencyVersion,
                        first.ConcurrencyVersion);

                    Assert.Equal(
                        historical.SubmittedAt,
                        first.SubmittedAt);

                    Assert.Equal(
                        historical.ReviewedAt,
                        first.ReviewedAt);

                    Assert.Equal(
                        scenario.ManagerId,
                        first.ReviewedByUserId);

                    Assert.Equal(
                        historical.ReviewNotes,
                        first.ReviewNotes);
                },
                second =>
                {
                    Assert.Equal(revision2.Id, second.SummaryId);
                    Assert.Equal(2, second.Revision);
                    Assert.Equal("Submitted", second.Status);
                    Assert.Equal(1L, second.ConcurrencyVersion);

                    Assert.Equal(
                        scenario.StaffAId,
                        second.SubmittedByUserId);

                    Assert.NotNull(second.SubmittedAt);
                    Assert.Null(second.ReviewedAt);
                    Assert.Null(second.ReviewedByUserId);
                    Assert.Null(second.ReviewNotes);
                });

            Assert.Equal(
                2,
                await db.Set<CrabLotStockingSummary>()
                    .CountAsync(
                        x => x.CrabLotId == scenario.LotId,
                        ct));

            Assert.Equal(
                2,
                await db.OperationLogs.CountAsync(
                    x => x.EntityId == scenario.LotId &&
                         x.Action == "SUBMIT_STOCKING_SUMMARY",
                    ct));

            var rejectionAudit =
                await db.OperationLogs.AsNoTracking()
                    .SingleAsync(
                        x => x.EntityId == scenario.LotId &&
                             x.Action == "REJECT_STOCKING_SUMMARY",
                        ct);

            Assert.Equal(
                scenario.ManagerId,
                rejectionAudit.UserId);

            Assert.False(
                await db.OperationLogs.AnyAsync(
                    x => x.EntityId == scenario.LotId &&
                         x.Action == "APPROVE_STOCKING_SUMMARY",
                    ct));
        }

        Assert.Equal(
            beforeFinalReads,
            await CaptureSummaryStateAsync(scenario, ct));

        Assert.Equal(
            immutableHistory,
            HistoricalState(await ReadHistoricalAsync()));
    }

    /// <summary>
    /// CT09-04: Verifies final approval, scoped historical
    /// reads and independent canonical lot closure using
    /// production services and real PostgreSQL persistence.
    /// </summary>
    [Wf08PostgresFact]
    public async Task CT09_04_Approval_PreservesHistoryAndEnablesIndependentClosure()
    {
        using var timeout =
            new CancellationTokenSource(TimeSpan.FromSeconds(180));

        var ct = timeout.Token;
        var scenario = await PrepareCompleteAsync(ct);
        await using (var db = CreateContext())
        {
            var crabs = await db.Set<Crab>().Where(c => c.CrabLotId == scenario.LotId).ToListAsync(ct);
            Assert.NotEmpty(crabs);
            Assert.All(crabs, c => { Assert.NotNull(c.BoxId); Assert.Null(c.PlannedStockingBoxId); });
            var ids = crabs.Select(c => c.Id).ToArray();
            Assert.Equal(ids.Length, await db.Set<CrabBoxAllocation>().CountAsync(a => ids.Contains(a.CrabId) && a.EndTime == null, ct));
        }
        var foreign = await SeedScenarioAsync(ct);

        var draft = await GenerateAsync(
            scenario,
            Request(await ReadReviewAsync(scenario, ct)),
            ct);

        CrabLotStockingSummaryWorkflowResultDto submitted;

        await using (var db = CreateContext())
        {
            var service = CreateStockingService(
                db, scenario.StaffAId);

            var response = await service.SubmitStockingSummaryAsync(
                scenario.LotId,
                draft.Id,
                new SubmitCrabLotStockingSummaryRequest
                {
                    ExpectedLotVersion =
                        draft.LotConcurrencyVersion,
                    ExpectedAssignmentVersion =
                        draft.AssignmentConcurrencyVersion,
                    ExpectedSummaryVersion =
                        draft.SummaryConcurrencyVersion
                },
                ct);

            Assert.True(response.Success);

            submitted =
                Assert.IsType<CrabLotStockingSummaryWorkflowResultDto>(
                    response.Data);
        }

        var closeRequest = new CloseCrabLotRequest(
            Disposition:
                "Transfer remaining unmolted crabs after lot closure.");

        // Use the real closure service with a persisted
        // actor and real UnitOfWork. Image storage is
        // unrelated to this operation.
        FarmLotService CreateClosureService(
            AppDbContext db,
            Guid managerId)
        {
            return new FarmLotService(
                new UnitOfWork(db),
                Mock.Of<IPublicImageStorage>(),
                CreateCurrentUser(managerId).Object);
        }

        async Task<CrabLotStockingSummary> ReadStoredSummaryAsync()
        {
            await using var db = CreateContext();

            return await db.Set<CrabLotStockingSummary>()
                .AsNoTracking()
                .SingleAsync(x => x.Id == draft.Id, ct);
        }

        // Capture all persisted Summary fields to detect
        // unintended historical mutation after approval.
        static string SummaryState(CrabLotStockingSummary x)
        {
            return JsonSerializer.Serialize(new
            {
                x.Id,
                x.CrabLotId,
                x.StockingAssignmentId,
                x.FarmingAreaId,
                x.ResponsibleManagerId,
                x.GeneratedByUserId,
                x.GeneratedAt,
                x.Revision,
                x.Status,
                x.RegisteredCount,
                x.BoxCount,
                x.TotalInitialWeightGram,
                x.SnapshotJson,
                x.SourceFingerprint,
                x.Notes,
                x.InvalidatedAt,
                x.ConcurrencyVersion,
                x.SubmittedByUserId,
                x.SubmittedAt,
                x.ReviewedByUserId,
                x.ReviewedAt,
                x.ReviewNotes,
                x.CreatedAt,
                x.UpdatedAt
            });
        }

        var original = await ReadStoredSummaryAsync();

        var beforeApproval =
            await CaptureSummaryStateAsync(scenario, ct);

        // StockedAt and complete registration are not
        // sufficient to authorize premature closure.
        await using (var db = CreateContext())
        {
            var service = CreateClosureService(
                db, scenario.ManagerId);

            var conflict = await Assert.ThrowsAsync<AppException>(
                () => service.CloseLotAsync(
                    scenario.LotId, closeRequest, ct));

            Assert.Equal(409, conflict.StatusCode);
        }

        Assert.Equal(
            beforeApproval,
            await CaptureSummaryStateAsync(scenario, ct));

        var approveRequest =
            new ApproveCrabLotStockingSummaryRequest
            {
                ExpectedLotVersion =
                    submitted.LotConcurrencyVersion,
                ExpectedAssignmentVersion =
                    submitted.AssignmentConcurrencyVersion,
                ExpectedSummaryVersion =
                    submitted.SummaryConcurrencyVersion,
                ReviewNotes = "  Canonical stocking approved.  "
            };

        CrabLotStockingSummaryWorkflowResultDto approved;

        await using (var db = CreateContext())
        {
            var service = CreateStockingService(
                db, scenario.ManagerId);

            var response = await service.ApproveStockingSummaryAsync(
                scenario.LotId,
                draft.Id,
                approveRequest,
                ct);

            Assert.True(response.Success);

            approved =
                Assert.IsType<CrabLotStockingSummaryWorkflowResultDto>(
                    response.Data);

            Assert.Null(db.Database.CurrentTransaction);
        }

        Assert.Equal(scenario.LotId, approved.CrabLotId);
        Assert.Equal(draft.Id, approved.SummaryId);

        Assert.Equal(
            draft.StockingAssignmentId,
            approved.StockingAssignmentId);

        Assert.Equal(draft.Revision, approved.Revision);
        Assert.Equal("Completed", approved.LotStatus);
        Assert.Equal("Completed", approved.AssignmentStatus);
        Assert.Equal("Approved", approved.SummaryStatus);

        Assert.Equal(
            submitted.LotConcurrencyVersion + 1u,
            approved.LotConcurrencyVersion);

        Assert.Equal(
            submitted.AssignmentConcurrencyVersion + 1L,
            approved.AssignmentConcurrencyVersion);

        Assert.Equal(
            submitted.SummaryConcurrencyVersion + 1L,
            approved.SummaryConcurrencyVersion);

        Assert.Equal(scenario.StaffAId, approved.SubmittedByUserId);
        Assert.Equal(scenario.ManagerId, approved.ReviewedByUserId);
        Assert.NotNull(approved.ReviewedAt);

        Assert.Equal(
            approveRequest.ReviewNotes!.Trim(),
            approved.ReviewNotes);

        Assert.Equal(submitted.StockedAt, approved.StockedAt);
        Assert.Null(approved.ClosedAt);

        // Read committed state independently from the
        // mutation context.
        var historical = await ReadStoredSummaryAsync();
        await using (var db = CreateContext())
        {
            var crabs = await db.Set<Crab>().Where(c => c.CrabLotId == scenario.LotId).ToListAsync(ct);
            Assert.NotEmpty(crabs);
            Assert.All(crabs, c => Assert.NotNull(c.BoxId));
            var boxIds = crabs.Select(c => c.BoxId!.Value).ToArray();
            Assert.Equal(boxIds.Length, await db.Set<Box>().CountAsync(b => boxIds.Contains(b.Id) && b.IsOccupied, ct));
            var ids = crabs.Select(c => c.Id).ToArray();
            Assert.Equal(ids.Length, await db.Set<CrabBoxAllocation>().CountAsync(a => ids.Contains(a.CrabId), ct));
        }

        Assert.Equal("Approved", historical.Status);
        Assert.Equal(scenario.ManagerId, historical.ReviewedByUserId);
        Assert.Equal(scenario.StaffAId, historical.SubmittedByUserId);
        Assert.NotNull(historical.ReviewedAt);

        Assert.Equal(original.SnapshotJson, historical.SnapshotJson);
        Assert.Equal(original.SourceFingerprint, historical.SourceFingerprint);
        Assert.Equal(original.GeneratedAt, historical.GeneratedAt);
        Assert.Equal(original.GeneratedByUserId, historical.GeneratedByUserId);
        Assert.Equal(original.SubmittedAt, historical.SubmittedAt);
        Assert.Equal(original.SubmittedByUserId, historical.SubmittedByUserId);
        Assert.Equal(original.CreatedAt, historical.CreatedAt);
        Assert.Equal(original.Notes, historical.Notes);
        Assert.Equal(original.InvalidatedAt, historical.InvalidatedAt);
        Assert.Equal(original.RegisteredCount, historical.RegisteredCount);
        Assert.Equal(original.BoxCount, historical.BoxCount);

        Assert.Equal(
            original.TotalInitialWeightGram,
            historical.TotalInitialWeightGram);

        await using (var db = CreateContext())
        {
            var lot = await db.Set<CrabLot>()
                .AsNoTracking()
                .SingleAsync(x => x.Id == scenario.LotId, ct);

            var assignment = await db.Set<CrabLotStockingAssignment>()
                .AsNoTracking()
                .SingleAsync(
                    x => x.Id == draft.StockingAssignmentId,
                    ct);

            Assert.Equal(CrabLotStatuses.Completed, lot.Status);

            Assert.Equal(
                CrabLotStockingAssignmentStatus.Completed,
                assignment.Status);

            Assert.Equal(
                approved.LotConcurrencyVersion,
                lot.ConcurrencyVersion);

            Assert.Equal(
                approved.AssignmentConcurrencyVersion,
                assignment.ConcurrencyVersion);

            Assert.Equal(
                approved.SummaryConcurrencyVersion,
                historical.ConcurrencyVersion);

            Assert.Equal(historical.ReviewedAt, historical.UpdatedAt);
            Assert.Equal(historical.ReviewedAt, assignment.UpdatedAt);
            Assert.Equal(historical.ReviewedAt, lot.UpdatedAt);

            Assert.Equal(submitted.StockedAt, lot.StockedAt);
            Assert.Equal(lot.StockedAt, assignment.StartedAt);
            Assert.Null(lot.ClosedAt);

            var audit = await db.OperationLogs.AsNoTracking()
                .SingleAsync(
                    x => x.EntityId == scenario.LotId &&
                         x.Action == "APPROVE_STOCKING_SUMMARY",
                    ct);

            Assert.Equal(scenario.ManagerId, audit.UserId);

            Assert.False(
                await db.OperationLogs.AnyAsync(
                    x => x.EntityId == scenario.LotId &&
                         x.Action == "CloseCrabLot",
                    ct));
        }

        var immutableApproved = SummaryState(historical);

        var approvedState =
            await CaptureSummaryStateAsync(scenario, ct);

        // A terminal revision cannot be approved again,
        // even when the caller supplies current versions.
        await using (var db = CreateContext())
        {
            var service = CreateStockingService(
                db, scenario.ManagerId);

            var conflict = await Assert.ThrowsAsync<AppException>(
                () => service.ApproveStockingSummaryAsync(
                    scenario.LotId,
                    draft.Id,
                    new ApproveCrabLotStockingSummaryRequest
                    {
                        ExpectedLotVersion =
                            approved.LotConcurrencyVersion,
                        ExpectedAssignmentVersion =
                            approved.AssignmentConcurrencyVersion,
                        ExpectedSummaryVersion =
                            approved.SummaryConcurrencyVersion
                    },
                    ct));

            Assert.Equal(409, conflict.StatusCode);
        }

        // Exercise current and historical reads through
        // real services with persisted actor identities.
        foreach (var actorId in new[]
        {
            scenario.StaffAId,
            scenario.ManagerId,
            scenario.AdministratorId
        })
        {
            await using var db = CreateContext();

            var service = CreateStockingService(db, actorId);

            var response = await service.GetStockingSummaryAsync(
                scenario.LotId, ct);

            Assert.True(response.Success);

            var review =
                Assert.IsType<CrabLotStockingSummaryReviewDto>(
                    response.Data);

            Assert.True(review.HasSummary);
            Assert.Null(review.Summary);
            var approvedSnapshot = Assert.IsType<CrabLotStockingSummaryDto>(
                review.ApprovedSummary);
            Assert.Equal(draft.Id, approvedSnapshot.Id);
            Assert.Equal("Approved", approvedSnapshot.Status);
            Assert.Equal(historical.RegisteredCount, approvedSnapshot.RegisteredCount);
            Assert.Equal(historical.TotalInitialWeightGram, approvedSnapshot.TotalInitialWeightGram);
            Assert.Equal(System.Text.Json.JsonValueKind.Object, approvedSnapshot.Snapshot.ValueKind);
            Assert.Equal("Ineligible", review.Validity.Status);
            Assert.False(review.Validity.RequiresRegeneration);

            Assert.Equal("Completed", review.LotStatus);
            Assert.Equal("Completed", review.AssignmentStatus);

            Assert.Equal(1, review.HistoryCount);

            var metadata = Assert.IsType<
                CrabLotStockingSummaryRevisionMetadataDto>(
                    review.CurrentSummaryMetadata);

            Assert.Equal(draft.Id, metadata.SummaryId);
            Assert.Equal("Approved", metadata.Status);
            Assert.Equal(historical.Revision, metadata.Revision);

            Assert.Equal(
                historical.ConcurrencyVersion,
                metadata.ConcurrencyVersion);

            Assert.Equal(
                historical.ReviewedAt,
                metadata.ReviewedAt);

            Assert.Equal(
                historical.ReviewNotes,
                metadata.ReviewNotes);

            Assert.Equal(
                scenario.ManagerId,
                metadata.ReviewedByUserId);

            Assert.Null(review.LatestRejectedSummaryMetadata);

            var historyResponse =
                await service.GetStockingSummaryHistoryAsync(
                    scenario.LotId, ct);

            Assert.True(historyResponse.Success);

            var history =
                Assert.IsType<CrabLotStockingSummaryHistoryDto>(
                    historyResponse.Data);

            Assert.Equal(1, history.HistoryCount);
            Assert.Equal(draft.Id, history.CurrentSummaryId);

            var revision = Assert.Single(history.Revisions);

            Assert.Equal(draft.Id, revision.SummaryId);
            Assert.Equal("Approved", revision.Status);
            Assert.Equal(historical.ReviewedAt, revision.ReviewedAt);
            Assert.Equal(historical.ReviewNotes, revision.ReviewNotes);
        }

        // Neither current Summary nor historical review
        // metadata may escape authorized lot scope.
        foreach (var actorId in new[]
        {
            scenario.StaffBId,
            scenario.StaffCId,
            scenario.OtherManagerId,
            foreign.ManagerId,
            foreign.AdministratorId
        })
        {
            await using var db = CreateContext();

            var service = CreateStockingService(db, actorId);

            var currentDenied =
                await Assert.ThrowsAsync<AppException>(
                    () => service.GetStockingSummaryAsync(
                        scenario.LotId, ct));

            Assert.Equal(403, currentDenied.StatusCode);

            var historyDenied =
                await Assert.ThrowsAsync<AppException>(
                    () => service.GetStockingSummaryHistoryAsync(
                        scenario.LotId, ct));

            Assert.Equal(403, historyDenied.StatusCode);
        }

        Assert.Equal(
            approvedState,
            await CaptureSummaryStateAsync(scenario, ct));

        // Independently verify the new Approved Summary
        // closure invariant. Construct an isolated historical
        // Completed workflow without any Summary.
        var missingApproval =
            await PrepareCompleteAsync(ct);

        await using (var db = CreateContext())
        {
            var lot = await db.Set<CrabLot>()
                .SingleAsync(
                    x => x.Id == missingApproval.LotId,
                    ct);

            var assignment =
                await db.Set<CrabLotStockingAssignment>()
                    .SingleAsync(
                        x => x.CrabLotId == missingApproval.LotId,
                        ct);

            Assert.False(
                await db.Set<CrabLotStockingSummary>()
                    .AnyAsync(
                        x => x.CrabLotId == missingApproval.LotId,
                        ct));

            // Deliberate test-only historical state setup.
            lot.Status = CrabLotStatuses.Completed;

            db.Entry(assignment)
                .Property(x => x.Status)
                .CurrentValue =
                    CrabLotStockingAssignmentStatus.Completed;

            lot.ConcurrencyVersion++;
            db.Entry(assignment)
                .Property(x => x.ConcurrencyVersion)
                .CurrentValue =
                    checked(assignment.ConcurrencyVersion + 1L);

            var now = DateTime.UtcNow;

            lot.UpdatedAt = now;
            assignment.UpdatedAt = now;

            await db.SaveChangesAsync(ct);
        }

        var missingApprovalState =
            await CaptureSummaryStateAsync(missingApproval, ct);

        await using (var db = CreateContext())
        {
            var service = CreateClosureService(
                db, missingApproval.ManagerId);

            var conflict = await Assert.ThrowsAsync<AppException>(
                () => service.CloseLotAsync(
                    missingApproval.LotId,
                    closeRequest,
                    ct));

            Assert.Equal(409, conflict.StatusCode);
        }

        Assert.Equal(
            missingApprovalState,
            await CaptureSummaryStateAsync(missingApproval, ct));

        // Approval must not bypass unrelated closure rules.
        // All six fixture crabs are initially unmolted.
        await using (var db = CreateContext())
        {
            var service = CreateClosureService(
                db, scenario.ManagerId);

            var invalid = await Assert.ThrowsAsync<AppException>(
                () => service.CloseLotAsync(
                    scenario.LotId,
                    new CloseCrabLotRequest(),
                    ct));

            Assert.Equal(400, invalid.StatusCode);
        }

        Assert.Equal(
            approvedState,
            await CaptureSummaryStateAsync(scenario, ct));

        // Close the genuinely approved lot through the
        // real closure service.
        await using (var db = CreateContext())
        {
            var service = CreateClosureService(
                db, scenario.ManagerId);

            var response = await service.CloseLotAsync(
                scenario.LotId,
                closeRequest,
                ct);

            Assert.True(response.Success);

            var closed = Assert.IsType<CrabLotDto>(
                response.Data);

            Assert.Equal("Closed", closed.Status);
            Assert.Equal("Completed", closed.WorkflowStatus);
            Assert.NotNull(closed.ClosedAt);

            Assert.Equal(submitted.StockedAt, closed.StockedAt);

            Assert.Equal(6, closed.RegistrationTargetQuantity);
            Assert.Equal(6, closed.RegisteredQuantity);
            Assert.Equal(0, closed.RemainingQuantity);
            Assert.Equal(6, closed.RegisteredCountAtClose);
            Assert.Equal(6, closed.AliveCountAtClose);
            Assert.Equal(6, closed.UnmoltedCountAtClose);
            Assert.Equal(0, closed.UnstockedCountAtClose);

            Assert.Equal(
                closeRequest.Disposition,
                closed.CloseDisposition);
        }

        // Closure changes the Lot only. The approved
        // Summary and completed Assignment stay historical.
        await using (var db = CreateContext())
        {
            var lot = await db.Set<CrabLot>()
                .AsNoTracking()
                .SingleAsync(x => x.Id == scenario.LotId, ct);

            var assignment =
                await db.Set<CrabLotStockingAssignment>()
                    .AsNoTracking()
                    .SingleAsync(
                        x => x.Id == draft.StockingAssignmentId,
                        ct);

            Assert.Equal(CrabLotStatuses.Completed, lot.Status);
            Assert.NotNull(lot.ClosedAt);
            Assert.Equal(submitted.StockedAt, lot.StockedAt);
            Assert.True(lot.ClosedAt >= lot.StockedAt);

            Assert.Equal(
                approved.LotConcurrencyVersion + 1u,
                lot.ConcurrencyVersion);

            Assert.Equal(
                CrabLotStockingAssignmentStatus.Completed,
                assignment.Status);

            Assert.Equal(
                approved.AssignmentConcurrencyVersion,
                assignment.ConcurrencyVersion);

            Assert.Equal(
                historical.ReviewedAt,
                assignment.UpdatedAt);

            Assert.Equal(6, lot.RegisteredCountAtClose);
            Assert.Equal(6, lot.AliveCountAtClose);
            Assert.Equal(6, lot.UnmoltedCountAtClose);
            Assert.Equal(0, lot.UnstockedCountAtClose);

            var closureAudit =
                await db.OperationLogs.AsNoTracking()
                    .SingleAsync(
                        x => x.EntityId == scenario.LotId &&
                             x.Action == "CloseCrabLot",
                        ct);

            Assert.Equal(scenario.ManagerId, closureAudit.UserId);

            Assert.Equal(
                1,
                await db.OperationLogs.CountAsync(
                    x => x.EntityId == scenario.LotId &&
                         x.Action == "APPROVE_STOCKING_SUMMARY",
                    ct));
        }

        Assert.Equal(
            immutableApproved,
            SummaryState(await ReadStoredSummaryAsync()));

        var closedState =
            await CaptureSummaryStateAsync(scenario, ct);

        // Closure must not invalidate historical read access.
        await using (var db = CreateContext())
        {
            var service = CreateStockingService(
                db, scenario.ManagerId);

            var response =
                await service.GetStockingSummaryHistoryAsync(
                    scenario.LotId, ct);

            Assert.True(response.Success);

            var history =
                Assert.IsType<CrabLotStockingSummaryHistoryDto>(
                    response.Data);

            Assert.Equal(draft.Id, history.CurrentSummaryId);
            Assert.Equal("Approved", Assert.Single(history.Revisions).Status);
        }

        // Repeated closure cannot create another audit
        // record or advance any version.
        await using (var db = CreateContext())
        {
            var service = CreateClosureService(
                db, scenario.ManagerId);

            var duplicate = await Assert.ThrowsAsync<AppException>(
                () => service.CloseLotAsync(
                    scenario.LotId, closeRequest, ct));

            Assert.Equal(409, duplicate.StatusCode);
        }

        Assert.Equal(
            closedState,
            await CaptureSummaryStateAsync(scenario, ct));

        Assert.Equal(
            immutableApproved,
            SummaryState(await ReadStoredSummaryAsync()));
    }

    /// <summary>
    /// CT09-05: Verifies relational rollback for submission,
    /// approval and rejection, followed by a deterministic
    /// concurrent approval/rejection race.
    /// </summary>
    [Wf08PostgresFact]
    public async Task CT09_05_ConcurrentReviewAndPersistenceFailure_RemainAtomic()
    {
        using var timeout =
            new CancellationTokenSource(TimeSpan.FromSeconds(180));

        var ct = timeout.Token;
        var scenario = await PrepareCompleteAsync(ct);

        var draft = await GenerateAsync(
            scenario,
            Request(await ReadReviewAsync(scenario, ct)),
            ct);

        var submitRequest =
            new SubmitCrabLotStockingSummaryRequest
            {
                ExpectedLotVersion =
                    draft.LotConcurrencyVersion,
                ExpectedAssignmentVersion =
                    draft.AssignmentConcurrencyVersion,
                ExpectedSummaryVersion =
                    draft.SummaryConcurrencyVersion
            };

        // Reuse the existing relational failure interceptor.
        // Only the exact injected exception is acceptable.
        async Task VerifyRollbackAsync(
            Guid actorId,
            Func<CrabLotStockingService, Task> operation)
        {
            var before =
                await CaptureSummaryStateAsync(scenario, ct);

            var failure = new FailAfterSaveInterceptor();

            await using (var db = CreateContext(failure))
            {
                var service =
                    CreateStockingService(db, actorId);

                var exception =
                    await Assert.ThrowsAsync<InvalidOperationException>(
                        () => operation(service));

                Assert.Same(failure.Failure, exception);

                Assert.Equal(
                    1,
                    failure.CompletedSaveCount);

                // Lot, Assignment, Summary and audit record.
                Assert.True(
                    failure.AffectedEntries >= 4,
                    "Expected all workflow writes before rollback.");

                Assert.True(
                    failure.ObservedActiveTransaction);

                Assert.Null(
                    db.Database.CurrentTransaction);

                Assert.Empty(
                    db.ChangeTracker.Entries());
            }

            // Verify committed state in an independent context.
            Assert.Equal(
                before,
                await CaptureSummaryStateAsync(scenario, ct));
        }

        // Phase A: submission failure must roll back every
        // lifecycle mutation and the associated audit record.
        await VerifyRollbackAsync(
            scenario.StaffAId,
            service => service.SubmitStockingSummaryAsync(
                scenario.LotId,
                draft.Id,
                submitRequest,
                ct));

        var afterFailedSubmission =
            await ReadReviewAsync(scenario, ct);

        Assert.Equal("Allocating", afterFailedSubmission.LotStatus);
        Assert.Equal("InProgress",
            afterFailedSubmission.AssignmentStatus);

        Assert.Equal("Draft",
            afterFailedSubmission.Summary!.Status);

        Assert.Equal("Valid",
            afterFailedSubmission.Validity.Status);

        Assert.Equal(
            draft.LotConcurrencyVersion,
            afterFailedSubmission.LotConcurrencyVersion);

        Assert.Equal(
            draft.AssignmentConcurrencyVersion,
            afterFailedSubmission.AssignmentConcurrencyVersion);

        Assert.Equal(
            draft.SummaryConcurrencyVersion,
            afterFailedSubmission.Summary.SummaryConcurrencyVersion);

        // A legitimate retry with the original versions
        // must succeed after rollback.
        CrabLotStockingSummaryWorkflowResultDto submitted;

        await using (var db = CreateContext())
        {
            var service = CreateStockingService(
                db, scenario.StaffAId);

            var response = await service.SubmitStockingSummaryAsync(
                scenario.LotId,
                draft.Id,
                submitRequest,
                ct);

            Assert.True(response.Success);

            submitted =
                Assert.IsType<CrabLotStockingSummaryWorkflowResultDto>(
                    response.Data);

            Assert.Null(db.Database.CurrentTransaction);
        }

        Assert.Equal("PendingApproval", submitted.LotStatus);
        Assert.Equal("SummarySubmitted", submitted.AssignmentStatus);
        Assert.Equal("Submitted", submitted.SummaryStatus);

        Assert.Equal(
            draft.LotConcurrencyVersion + 1u,
            submitted.LotConcurrencyVersion);

        Assert.Equal(
            draft.AssignmentConcurrencyVersion + 1L,
            submitted.AssignmentConcurrencyVersion);

        Assert.Equal(
            draft.SummaryConcurrencyVersion + 1L,
            submitted.SummaryConcurrencyVersion);

        var approveRequest =
            new ApproveCrabLotStockingSummaryRequest
            {
                ExpectedLotVersion =
                    submitted.LotConcurrencyVersion,
                ExpectedAssignmentVersion =
                    submitted.AssignmentConcurrencyVersion,
                ExpectedSummaryVersion =
                    submitted.SummaryConcurrencyVersion,
                ReviewNotes = "Concurrent approval"
            };

        var rejectRequest =
            new RejectCrabLotStockingSummaryRequest
            {
                ExpectedLotVersion =
                    submitted.LotConcurrencyVersion,
                ExpectedAssignmentVersion =
                    submitted.AssignmentConcurrencyVersion,
                ExpectedSummaryVersion =
                    submitted.SummaryConcurrencyVersion,
                RejectionReason = "Concurrent rejection"
            };

        CrabLotStockingSummary originalSubmitted;

        await using (var db = CreateContext())
        {
            originalSubmitted =
                await db.Set<CrabLotStockingSummary>()
                    .AsNoTracking()
                    .SingleAsync(x => x.Id == draft.Id, ct);
        }

        // Phase B: approval and rejection must each
        // preserve the pending state after persistence failure.
        await VerifyRollbackAsync(
            scenario.ManagerId,
            service => service.ApproveStockingSummaryAsync(
                scenario.LotId,
                draft.Id,
                approveRequest,
                ct));

        await VerifyRollbackAsync(
            scenario.ManagerId,
            service => service.RejectStockingSummaryAsync(
                scenario.LotId,
                draft.Id,
                rejectRequest,
                ct));

        var afterFailedReviews =
            await ReadReviewAsync(scenario, ct);

        Assert.Equal("PendingApproval",
            afterFailedReviews.LotStatus);

        Assert.Equal("SummarySubmitted",
            afterFailedReviews.AssignmentStatus);

        Assert.Equal("Submitted",
            afterFailedReviews.Summary!.Status);

        Assert.Equal("Valid",
            afterFailedReviews.Validity.Status);

        Assert.Equal(
            submitted.LotConcurrencyVersion,
            afterFailedReviews.LotConcurrencyVersion);

        Assert.Equal(
            submitted.AssignmentConcurrencyVersion,
            afterFailedReviews.AssignmentConcurrencyVersion);

        Assert.Equal(
            submitted.SummaryConcurrencyVersion,
            afterFailedReviews.Summary.SummaryConcurrencyVersion);

        var beforeRace =
            await CaptureSummaryStateAsync(scenario, ct);

        // Every optimistic concurrency token must
        // independently protect review operations.
        var staleApprovals = new[]
        {
            new ApproveCrabLotStockingSummaryRequest
            {
                ExpectedLotVersion =
                    submitted.LotConcurrencyVersion + 1u,
                ExpectedAssignmentVersion =
                    submitted.AssignmentConcurrencyVersion,
                ExpectedSummaryVersion =
                    submitted.SummaryConcurrencyVersion
            },
            new ApproveCrabLotStockingSummaryRequest
            {
                ExpectedLotVersion =
                    submitted.LotConcurrencyVersion,
                ExpectedAssignmentVersion =
                    submitted.AssignmentConcurrencyVersion + 1L,
                ExpectedSummaryVersion =
                    submitted.SummaryConcurrencyVersion
            },
            new ApproveCrabLotStockingSummaryRequest
            {
                ExpectedLotVersion =
                    submitted.LotConcurrencyVersion,
                ExpectedAssignmentVersion =
                    submitted.AssignmentConcurrencyVersion,
                ExpectedSummaryVersion =
                    submitted.SummaryConcurrencyVersion + 1L
            }
        };

        foreach (var stale in staleApprovals)
        {
            await using var db = CreateContext();

            var service = CreateStockingService(
                db, scenario.ManagerId);

            var conflict = await Assert.ThrowsAsync<AppException>(
                () => service.ApproveStockingSummaryAsync(
                    scenario.LotId,
                    draft.Id,
                    stale,
                    ct));

            Assert.Equal(409, conflict.StatusCode);

            Assert.Null(db.Database.CurrentTransaction);
        }

        // Rejection must also reject stale versions.
        foreach (var stale in staleApprovals)
        {
            await using var db = CreateContext();

            var service = CreateStockingService(
                db, scenario.ManagerId);

            var conflict = await Assert.ThrowsAsync<AppException>(
                () => service.RejectStockingSummaryAsync(
                    scenario.LotId,
                    draft.Id,
                    new RejectCrabLotStockingSummaryRequest
                    {
                        ExpectedLotVersion =
                            stale.ExpectedLotVersion,
                        ExpectedAssignmentVersion =
                            stale.ExpectedAssignmentVersion,
                        ExpectedSummaryVersion =
                            stale.ExpectedSummaryVersion,
                        RejectionReason = "Stale review request"
                    },
                    ct));

            Assert.Equal(409, conflict.StatusCode);

            Assert.Null(db.Database.CurrentTransaction);
        }

        Assert.Equal(
            beforeRace,
            await CaptureSummaryStateAsync(scenario, ct));

        // Phase C: both review requests must complete
        // application validation and reach SaveChanges.
        var barrier = new ConcurrentSaveBarrierInterceptor();

        async Task<CrabLotStockingSummaryWorkflowResultDto?>
            RunReviewAsync(bool approve)
        {
            await using var db = CreateContext(barrier);

            var service = CreateStockingService(
                db, scenario.ManagerId);

            try
            {
                var response = approve
                    ? await service.ApproveStockingSummaryAsync(
                        scenario.LotId,
                        draft.Id,
                        approveRequest,
                        ct)
                    : await service.RejectStockingSummaryAsync(
                        scenario.LotId,
                        draft.Id,
                        rejectRequest,
                        ct);

                Assert.True(response.Success);

                var result = Assert.IsType<
                    CrabLotStockingSummaryWorkflowResultDto>(
                        response.Data);

                Assert.Equal(
                    approve ? "Approved" : "Rejected",
                    result.SummaryStatus);

                Assert.Null(
                    db.Database.CurrentTransaction);

                return result;
            }
            catch (AppException ex)
                when (ex.StatusCode == 409)
            {
                Assert.Null(
                    db.Database.CurrentTransaction);

                Assert.Empty(
                    db.ChangeTracker.Entries());

                return null;
            }
        }

        var outcomes = await Task.WhenAll(
            RunReviewAsync(true),
            RunReviewAsync(false));

        // A sequential execution cannot satisfy this test.
        Assert.Equal(2, barrier.ArrivalCount);

        Assert.Single(outcomes.Where(x => x is null));

        var winner = Assert.Single(
            outcomes.OfType<
                CrabLotStockingSummaryWorkflowResultDto>());

        var approvalWon =
            winner.SummaryStatus == "Approved";

        Assert.Contains(
            winner.SummaryStatus,
            new[] { "Approved", "Rejected" });

        var expectedLotStatus =
            approvalWon ? "Completed" : "Allocating";

        var expectedAssignmentStatus =
            approvalWon ? "Completed" : "InProgress";

        var expectedNotes =
            approvalWon
                ? approveRequest.ReviewNotes
                : rejectRequest.RejectionReason;

        var expectedAuditAction =
            approvalWon
                ? "APPROVE_STOCKING_SUMMARY"
                : "REJECT_STOCKING_SUMMARY";

        Assert.Equal(expectedLotStatus, winner.LotStatus);
        Assert.Equal(expectedAssignmentStatus, winner.AssignmentStatus);

        Assert.Equal(
            submitted.LotConcurrencyVersion + 1u,
            winner.LotConcurrencyVersion);

        Assert.Equal(
            submitted.AssignmentConcurrencyVersion + 1L,
            winner.AssignmentConcurrencyVersion);

        Assert.Equal(
            submitted.SummaryConcurrencyVersion + 1L,
            winner.SummaryConcurrencyVersion);

        Assert.Equal(draft.Id, winner.SummaryId);
        Assert.Equal(scenario.ManagerId, winner.ReviewedByUserId);
        Assert.Equal(expectedNotes, winner.ReviewNotes);

        Assert.Equal(submitted.StockedAt, winner.StockedAt);
        Assert.Null(winner.ClosedAt);

        // Verify that all three committed entities belong
        // to the same winning transition.
        await using (var db = CreateContext())
        {
            var lot = await db.Set<CrabLot>()
                .AsNoTracking()
                .SingleAsync(x => x.Id == scenario.LotId, ct);

            var assignment =
                await db.Set<CrabLotStockingAssignment>()
                    .AsNoTracking()
                    .SingleAsync(
                        x => x.Id == draft.StockingAssignmentId,
                        ct);

            var summary =
                await db.Set<CrabLotStockingSummary>()
                    .AsNoTracking()
                    .SingleAsync(x => x.Id == draft.Id, ct);

            Assert.Equal(expectedLotStatus, lot.Status);

            Assert.Equal(
                expectedAssignmentStatus,
                assignment.Status.ToString());

            Assert.Equal(
                winner.SummaryStatus,
                summary.Status);

            Assert.Equal(
                winner.LotConcurrencyVersion,
                lot.ConcurrencyVersion);

            Assert.Equal(
                winner.AssignmentConcurrencyVersion,
                assignment.ConcurrencyVersion);

            Assert.Equal(
                winner.SummaryConcurrencyVersion,
                summary.ConcurrencyVersion);

            Assert.Equal(
                scenario.ManagerId,
                summary.ReviewedByUserId);

            Assert.Equal(expectedNotes, summary.ReviewNotes);

            Assert.NotNull(summary.ReviewedAt);

            Assert.Equal(summary.ReviewedAt, summary.UpdatedAt);
            Assert.Equal(summary.ReviewedAt, assignment.UpdatedAt);
            Assert.Equal(summary.ReviewedAt, lot.UpdatedAt);

            Assert.Equal(submitted.StockedAt, lot.StockedAt);
            Assert.Equal(lot.StockedAt, assignment.StartedAt);
            Assert.Null(lot.ClosedAt);

            // Neither failed nor successful reviews may
            // modify the original submitted payload.
            Assert.Equal(
                originalSubmitted.SnapshotJson,
                summary.SnapshotJson);

            Assert.Equal(
                originalSubmitted.SourceFingerprint,
                summary.SourceFingerprint);

            Assert.Equal(
                originalSubmitted.SubmittedAt,
                summary.SubmittedAt);

            Assert.Equal(
                originalSubmitted.SubmittedByUserId,
                summary.SubmittedByUserId);

            Assert.Equal(
                originalSubmitted.GeneratedAt,
                summary.GeneratedAt);

            Assert.Equal(
                originalSubmitted.GeneratedByUserId,
                summary.GeneratedByUserId);

            Assert.Equal(
                originalSubmitted.CreatedAt,
                summary.CreatedAt);

            Assert.Equal(
                originalSubmitted.RegisteredCount,
                summary.RegisteredCount);

            Assert.Equal(
                originalSubmitted.BoxCount,
                summary.BoxCount);

            Assert.Equal(
                originalSubmitted.TotalInitialWeightGram,
                summary.TotalInitialWeightGram);

            Assert.Equal(
                originalSubmitted.Notes,
                summary.Notes);

            Assert.Equal(
                originalSubmitted.InvalidatedAt,
                summary.InvalidatedAt);

            Assert.Equal(
                1,
                await db.Set<CrabLotStockingSummary>()
                    .CountAsync(
                        x => x.CrabLotId == scenario.LotId,
                        ct));

            Assert.Equal(
                1,
                await db.OperationLogs.CountAsync(
                    x => x.EntityId == scenario.LotId &&
                         x.Action == "SUBMIT_STOCKING_SUMMARY",
                    ct));

            var reviewAudits =
                await db.OperationLogs.AsNoTracking()
                    .Where(
                        x => x.EntityId == scenario.LotId &&
                            (x.Action == "APPROVE_STOCKING_SUMMARY" ||
                             x.Action == "REJECT_STOCKING_SUMMARY"))
                    .ToListAsync(ct);

            var audit = Assert.Single(reviewAudits);

            Assert.Equal(expectedAuditAction, audit.Action);
            Assert.Equal(scenario.ManagerId, audit.UserId);
        }

        var committed =
            await CaptureSummaryStateAsync(scenario, ct);

        // Both original requests must now be stale.
        await using (var db = CreateContext())
        {
            var service = CreateStockingService(
                db, scenario.ManagerId);

            var approveConflict =
                await Assert.ThrowsAsync<AppException>(
                    () => service.ApproveStockingSummaryAsync(
                        scenario.LotId,
                        draft.Id,
                        approveRequest,
                        ct));

            Assert.Equal(409, approveConflict.StatusCode);

            var rejectConflict =
                await Assert.ThrowsAsync<AppException>(
                    () => service.RejectStockingSummaryAsync(
                        scenario.LotId,
                        draft.Id,
                        rejectRequest,
                        ct));

            Assert.Equal(409, rejectConflict.StatusCode);

            Assert.Null(db.Database.CurrentTransaction);
        }

        Assert.Equal(
            committed,
            await CaptureSummaryStateAsync(scenario, ct));
    }

private static async Task<Scenario> PrepareCompleteAsync(
    CancellationToken ct)
{
    var scenario = await SeedScenarioAsync(ct);

    await PrepareActiveRegistrationAsync(
        scenario,
        ct);

    await RegisterAllAsync(
        scenario,
        ct);

    return scenario;
}

private static async Task RegisterAllAsync(
    Scenario scenario,
    CancellationToken ct)
{
    var request =
        await CreateRegistrationRequestAsync(
            scenario,
            scenario.AreaABoxIds,
            ct);

    await using var db = CreateContext();

    var service = CreateStockingService(
        db,
        scenario.StaffAId);

    var response = await service.RegisterCrabsAsync(
        scenario.LotId,
        request,
        ct);

    Assert.True(response.Success);
    Assert.NotNull(response.Data);

    Assert.Equal(
        6,
        response.Data!.RegisteredQuantity);
}

private static GenerateCrabLotStockingSummaryRequest Request(
    CrabLotStockingSummaryReviewDto review)
{
    return new GenerateCrabLotStockingSummaryRequest
    {
        ExpectedLotVersion =
            review.LotConcurrencyVersion,

        ExpectedAssignmentVersion =
            review.AssignmentConcurrencyVersion,

        ExpectedSummaryVersion =
            review.Summary?.SummaryConcurrencyVersion,

        Notes = "WF08 test"
    };
}

private static async Task<CrabLotStockingSummaryReviewDto>
    ReadReviewAsync(
        Scenario scenario,
        CancellationToken ct)
{
    await using var db = CreateContext();

    var service = CreateStockingService(
        db,
        scenario.StaffAId);

    var result = await service.GetStockingSummaryAsync(
        scenario.LotId,
        ct);

    Assert.True(result.Success);

    return Assert.IsType<CrabLotStockingSummaryReviewDto>(
        result.Data);
}

private static async Task<CrabLotStockingSummaryDto>
    GenerateAsync(
        Scenario scenario,
        GenerateCrabLotStockingSummaryRequest request,
        CancellationToken ct,
        params IInterceptor[] interceptors)
{
    await using var db = CreateContext(interceptors);

    var service = CreateStockingService(
        db,
        scenario.StaffAId);

    var result = await service.GenerateStockingSummaryAsync(
        scenario.LotId,
        request,
        ct);

    Assert.True(result.Success);

    Assert.Null(
        db.Database.CurrentTransaction);

    return Assert.IsType<CrabLotStockingSummaryDto>(
        result.Data);
}

private static async Task<(
    Guid CrabId,
    CorrectCrabLotRegistrationRequest Request)>
    CorrectionRequestAsync(
        Scenario scenario,
        decimal weight,
        CancellationToken ct)
{
    var review = await ReadReviewAsync(
        scenario,
        ct);

    await using var db = CreateContext();

    var crab = await db.Set<Crab>()
        .AsNoTracking()
        .Where(x => x.CrabLotId == scenario.LotId)
        .OrderBy(x => x.Id)
        .FirstAsync(ct);

    var history = await db.Set<CrabWeightHistory>()
        .AsNoTracking()
        .SingleAsync(
            x => x.Id == crab.InitialWeightHistoryId,
            ct);

    var request = new CorrectCrabLotRegistrationRequest
    {
        ExpectedLotVersion =
            review.LotConcurrencyVersion,

        ExpectedAssignmentVersion =
            review.AssignmentConcurrencyVersion,

        ExpectedSummaryVersion =
            review.Summary?.SummaryConcurrencyVersion,

        ExpectedCrabVersion =
            crab.ConcurrencyVersion,

        WeightGram =
            weight,

        CarapaceWidthMm =
            history.CarapaceWidthMm,

        CarapaceLengthMm =
            history.CarapaceLengthMm,

        Gender =
            crab.InitialGender!.Value.ToString(),

        CrabType =
            crab.InitialCrabType,

        InitialCondition =
            crab.InitialCondition,

        Notes =
            crab.InitialRegistrationNotes,

        Reason =
            "WF08 initial measurement correction"
    };

    return (crab.Id, request);
}

private static async Task<CrabLotRegistrationCorrectionResultDto>
    CorrectAsync(
        Scenario scenario,
        Guid crabId,
        CorrectCrabLotRegistrationRequest request,
        CancellationToken ct)
{
    await using var db = CreateContext();

    var service = CreateStockingService(
        db,
        scenario.StaffAId);

    var result =
        await service.CorrectCrabRegistrationAsync(
            scenario.LotId,
            crabId,
            request,
            ct);

    Assert.True(result.Success);

    return Assert.IsType<
        CrabLotRegistrationCorrectionResultDto>(
            result.Data);
}

private static async Task<string>
    CaptureSummaryStateAsync(
        Scenario scenario,
        CancellationToken ct)
{
    await using var db = CreateContext();

    var crabs = await db.Set<Crab>()
        .AsNoTracking()
        .Where(
            x => x.CrabLotId == scenario.LotId)
        .OrderBy(x => x.Id)
        .ToListAsync(ct);

    var ids = crabs
        .Select(x => x.Id)
        .ToArray();

    return JsonSerializer.Serialize(new
    {
        Lot = await db.Set<CrabLot>()
            .AsNoTracking()
            .Where(x => x.Id == scenario.LotId)
            .Select(x => new
            {
                x.Status,
                x.ConcurrencyVersion,
                x.StockedAt,
                x.ClosedAt,
                x.UpdatedAt
            })
            .SingleAsync(ct),

        Assignment =
            await db.Set<CrabLotStockingAssignment>()
                .AsNoTracking()
                .Where(
                    x => x.CrabLotId == scenario.LotId)
                .Select(x => new
                {
                    x.Status,
                    x.ConcurrencyVersion,
                    x.StartedAt,
                    x.UpdatedAt
                })
                .SingleAsync(ct),

        Crabs = crabs.Select(x => new
        {
            x.Id,
            x.Code,
            x.QrCode,
            x.BoxId,
            x.StockedAt,
            x.InitialWeightGram,
            x.InitialGender,
            x.InitialCrabType,
            x.InitialCondition,
            x.InitialRegistrationNotes,
            x.InitialBoxAllocationId,
            x.InitialWeightHistoryId,
            x.WeightGram,
            x.ConcurrencyVersion,
            x.UpdatedAt
        }),

        Measurements =
            await db.Set<CrabWeightHistory>()
                .AsNoTracking()
                .Where(
                    x => ids.Contains(x.CrabId))
                .OrderBy(x => x.Id)
                .Select(x => new
                {
                    x.Id,
                    x.WeightGram,
                    x.CarapaceWidthMm,
                    x.CarapaceLengthMm,
                    x.MeasuredAt,
                    x.UpdatedAt
                })
                .ToListAsync(ct),

        Allocations =
            await db.Set<CrabBoxAllocation>()
                .AsNoTracking()
                .Where(
                    x => ids.Contains(x.CrabId))
                .OrderBy(x => x.Id)
                .Select(x => new
                {
                    x.Id,
                    x.CrabId,
                    x.BoxId,
                    x.StartTime,
                    x.EndTime,
                    x.Notes,
                    x.UpdatedAt
                })
                .ToListAsync(ct),

        Summaries =
            await db.Set<CrabLotStockingSummary>()
                .AsNoTracking()
                .Where(
                    x => x.CrabLotId == scenario.LotId)
                .OrderBy(x => x.Id)
                .Select(x => new
                {
                    x.Id,
                    x.Status,
                    x.Revision,
                    x.ConcurrencyVersion,
                    x.CrabLotId,
                    x.StockingAssignmentId,
                    x.FarmingAreaId,
                    x.ResponsibleManagerId,
                    x.GeneratedByUserId,
                    x.RegisteredCount,
                    x.BoxCount,
                    x.Notes,
                    x.SubmittedByUserId,
                    x.SubmittedAt,
                    x.ReviewedByUserId,
                    x.ReviewedAt,
                    x.ReviewNotes,
                    x.CreatedAt,
                    x.SourceFingerprint,
                    x.SnapshotJson,
                    x.TotalInitialWeightGram,
                    x.InvalidatedAt,
                    x.GeneratedAt,
                    x.UpdatedAt
                })
                .ToListAsync(ct),

        Corrections =
            await db.Set<CrabEventCorrection>()
                .AsNoTracking()
                .Where(
                    x => ids.Contains(x.CrabId))
                .OrderBy(x => x.Id)
                .Select(x => new
                {
                    x.Id,
                    x.PreviousDataJson,
                    x.NewDataJson,
                    x.Reason,
                    x.CorrectedAt
                })
                .ToListAsync(ct),

        Logs =
            await db.OperationLogs
                .AsNoTracking()
                .Where(
                    x => x.EntityId == scenario.LotId)
                .OrderBy(x => x.Id)
                .Select(x => new
                {
                    x.Id,
                    x.UserId,
                    x.Action,
                    x.Details
                })
                .ToListAsync(ct)
    });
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

    if (string.Equals(
            configuredProfile,
            Wf09LocalProfile,
            StringComparison.Ordinal))
    {
        return new DatabaseExecutionProfile(
            Wf09LocalProfile,
            LocalPort,
            Wf09LocalDatabase,
            LocalUsername,
            LocalClusterDirectory);
    }

    if (!string.Equals(
            configuredProfile,
            CiProfile,
            StringComparison.Ordinal))
    {
        throw new InvalidOperationException(
            "Unsupported WF-08 database execution profile.");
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
        "The isolated WF-08 connection is required.");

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
        "CrabSense.WF08.IntegrationTests";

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
        CancellationToken ct = default)
{
    await AssignToStaffAAsync(scenario, ct);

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
        CancellationToken ct = default)
{
    await using var db = CreateContext();
    var images = boxIds.Select(_ => new MediaAsset { Id = Guid.NewGuid(),
        Category = "image", RelatedEntityType = "crab-pending", UploadedBy = scenario.StaffAId }).ToArray();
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
                Gender = "Male"
            })
            .ToList()
    };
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
    $"The PostgreSQL server does not belong to the expected isolated test cluster. " +
    $"Expected: [{expectedClusterPath}]. Actual: [{actualClusterPath}].");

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

Assert.Single(
    knownMigrations.Where(id =>
        id.EndsWith(
            "_ReconcileCrabLotStockingSummarySchema",
            StringComparison.Ordinal)));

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
                ) IS NOT NULL
                AND to_regclass(
                    'be."CrabLotStockingSummaries"'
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
                $"wf08_{suffix}",

            Email =
                $"wf08_{suffix}@example.test",

            FullName =
                "WF08 Integration User",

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
                $"WF08-{Guid.NewGuid():N}"[..17],

            Name =
                "WF08 Integration Area",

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
                $"WF08-R-{Guid.NewGuid():N}"[..19],

            Name =
                "WF08 Integration Row",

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
                    $"WF08-B-{Guid.NewGuid():N}"[..19],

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
                $"WF08-{Guid.NewGuid():N}"[..17],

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
            "Injected failure after WF-08 PostgreSQL persistence.");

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

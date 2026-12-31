using System.Net.Http.Json;
using CrabSenseBE.UnitTests.Api;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;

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
    public async Task Phase2D_CreateMultiArea_PersistsOneLotAndReservations()
    {
        var ct = CancellationToken.None;
        var scenario = await SeedScenarioAsync(ct);
        await using (var db = CreateContext())
        {
            var old = await db.Set<CrabLot>().SingleAsync(l => l.Id == scenario.LotId, ct);
            old.Status = CrabLotStatuses.Cancelled;
            await db.SaveChangesAsync(ct);
        }
        await using var context = CreateContext();
        var service = new FarmLotService(new UnitOfWork(context),
            Mock.Of<IPublicImageStorage>(), CreateCurrentUser(scenario.ManagerId).Object);
        var response = await service.CreateLotAsync(
            new CreateCrabLotRequest(Name: "Phase 2D", Quantity: 14,
                SupplierName: "Test supplier", TotalWeightKg: 2.813m,
                WeightMinGram: 150.25m, WeightMaxGram: 250.75m,
                FarmingAreaIds: [scenario.AreaAId, scenario.AreaBId]), ct);
        Assert.True(response.Success);
        var id = Assert.IsType<CrabLotDto>(response.Data).Id;
        var persisted = await context.Set<CrabLot>().AsNoTracking().SingleAsync(l => l.Id == id, ct);
        Assert.Equal(2.813m, persisted.TotalWeightKg);
        Assert.Equal(150.25m, persisted.WeightMinGram);
        Assert.Equal(250.75m, persisted.WeightMaxGram);
        var links = await context.Set<CrabLotArea>().AsNoTracking()
            .Where(a => a.CrabLotId == id).ToListAsync(ct);
        Assert.Equal(2, links.Count);
        Assert.Equal(6, links.Single(a => a.FarmingAreaId == scenario.AreaAId).PlannedQuantity);
        Assert.Equal(8, links.Single(a => a.FarmingAreaId == scenario.AreaBId).PlannedQuantity);
        Assert.False(await context.Set<Crab>().AnyAsync(c => c.CrabLotId == id, ct));
        Assert.False(await context.Set<CrabLotStockingAssignment>().AnyAsync(a => a.CrabLotId == id, ct));
        Assert.False(await context.Set<Box>().AnyAsync(b =>
            (scenario.AreaABoxIds.Contains(b.Id) || scenario.AreaBBoxIds.Contains(b.Id)) && b.IsOccupied, ct));
        var capacity = await CrabLotImportCapacity.ReadAsync(new UnitOfWork(context),
            [scenario.AreaAId, scenario.AreaBId], null, ct);
        Assert.All(capacity, c => Assert.Equal(0, c.AvailableQuantity));
    }

    [Wf06PostgresFact]
    public async Task Phase2D_AdjustMultiArea_AtomicAndRejectsStaleVersion()
    {
        var ct = CancellationToken.None;
        var scenario = await SeedScenarioAsync(ct);
        await using (var db = CreateContext())
        {
            var old = await db.Set<CrabLot>().SingleAsync(l => l.Id == scenario.LotId, ct);
            old.Status = CrabLotStatuses.Cancelled;
            await db.SaveChangesAsync(ct);
        }
        await using var context = CreateContext();
        var service = new FarmLotService(new UnitOfWork(context),
            Mock.Of<IPublicImageStorage>(), CreateCurrentUser(scenario.ManagerId).Object);
        var created = (await service.CreateLotAsync(
            new CreateCrabLotRequest(Name: "Phase 2D adjustment", Quantity: 12,
                SupplierName: "Test supplier", TotalWeightKg: 2.4m,
                FarmingAreaIds: [scenario.AreaAId, scenario.AreaBId]), ct)).Data!;
        var request = new AdjustCrabLotAreaPlanRequest(created.ConcurrencyVersion,
            [new(scenario.AreaAId, 4), new(scenario.AreaBId, 8)]);
        var adjusted = await service.AdjustAreaPlanAsync(created.Id, request, ct);
        Assert.True(adjusted.Success);
        await Assert.ThrowsAsync<AppException>(() => service.AdjustAreaPlanAsync(created.Id, request, ct));
        async Task<bool> ConcurrentAdjust(int a, int b)
        {
            await using var db = CreateContext();
            var scoped = new FarmLotService(new UnitOfWork(db), Mock.Of<IPublicImageStorage>(),
                CreateCurrentUser(scenario.ManagerId).Object);
            try
            {
                return (await scoped.AdjustAreaPlanAsync(created.Id, new AdjustCrabLotAreaPlanRequest(
                    adjusted.Data!.ConcurrencyVersion, [new(scenario.AreaAId, a), new(scenario.AreaBId, b)]), ct)).Success;
            }
            catch (AppException ex) when (ex.StatusCode == 409) { return false; }
            catch (DbUpdateConcurrencyException) { return false; }
        }
        var outcomes = await Task.WhenAll(ConcurrentAdjust(5, 7), ConcurrentAdjust(6, 6));
        Assert.Single(outcomes.Where(x => x));
        await using var verify = CreateContext();
        var links = await verify.Set<CrabLotArea>().AsNoTracking()
            .Where(a => a.CrabLotId == created.Id).ToListAsync(ct);
        var a = links.Single(x => x.FarmingAreaId == scenario.AreaAId).PlannedQuantity;
        var b = links.Single(x => x.FarmingAreaId == scenario.AreaBId).PlannedQuantity;
        Assert.Equal(12, a + b);
        Assert.True((a == 5 && b == 7) || (a == 6 && b == 6));

        await using var inspectionDb = CreateContext();
        var manager = CreateCurrentUser(scenario.ManagerId).Object;
        var inspection = new CrabLotInspectionService(new UnitOfWork(inspectionDb), manager);
        var task = await inspection.AssignAreaInspectionAsync(created.Id, scenario.AreaAId,
            new(scenario.StaffAId, null), ct);
        Assert.Equal(a, task.PlannedQuantity);

        var currentVersion = await verify.Set<CrabLot>().AsNoTracking()
            .Where(lot => lot.Id == created.Id).Select(lot => lot.ConcurrencyVersion).SingleAsync(ct);
        var verifyService = new FarmLotService(new UnitOfWork(verify), Mock.Of<IPublicImageStorage>(), manager);
        var error = await Assert.ThrowsAsync<AppException>(() => verifyService.AdjustAreaPlanAsync(
            created.Id, request with { ExpectedLotVersion = currentVersion }, ct));
        Assert.Equal(409, error.StatusCode);
    }

    [Wf06PostgresFact]
    public async Task Phase2D_CreateFault_RollsBackLotReservationAndImage()
    {
        var ct = CancellationToken.None;
        var scenario = await SeedScenarioAsync(ct);
        var imageId = Guid.NewGuid();
        await using var setup = CreateContext();
        var old = await setup.Set<CrabLot>().SingleAsync(l => l.Id == scenario.LotId, ct);
        old.Status = CrabLotStatuses.Cancelled;
        var manager = await setup.AppUsers.SingleAsync(u => u.Id == scenario.ManagerId, ct);
        setup.Set<MediaAsset>().Add(new MediaAsset {
            Id = imageId, Category = "image", UploadedBy = manager.Id,
            RelatedEntityId = manager.OwningFarmAdministratorId ?? manager.Id,
            RelatedEntityType = "CrabLotTemporary", CreatedAt = DateTime.UtcNow
        });
        await setup.SaveChangesAsync(ct);
        var lotCount = await setup.Set<CrabLot>().CountAsync(ct);
        await setup.Database.ExecuteSqlRawAsync("""
            CREATE FUNCTION be.phase2d_fail_receipt() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN RAISE EXCEPTION 'phase2d injected receipt failure'; END $$;
            CREATE TRIGGER phase2d_fail_receipt BEFORE INSERT ON be."CrabLotCreateReceipts"
            FOR EACH ROW EXECUTE FUNCTION be.phase2d_fail_receipt();
            """, ct);
        try
        {
            await using var db = CreateContext();
            var service = new FarmLotService(new UnitOfWork(db), Mock.Of<IPublicImageStorage>(),
                CreateCurrentUser(scenario.ManagerId).Object);
            var request = new CreateCrabLotRequest(Name: "Phase 2D fault", Quantity: 10,
                SupplierName: "Test supplier", TotalWeightKg: 2m,
                FarmingAreaIds: [scenario.AreaAId, scenario.AreaBId], TemporaryAttachmentIds: [imageId]);
            await Assert.ThrowsAnyAsync<DbUpdateException>(() =>
                service.CreateLotIdempotentAsync(request, Guid.NewGuid().ToString("D"), ct));
            await using var verify = CreateContext();
            Assert.Equal(lotCount, await verify.Set<CrabLot>().CountAsync(ct));
            var image = await verify.Set<MediaAsset>().AsNoTracking().SingleAsync(x => x.Id == imageId, ct);
            Assert.Equal("CrabLotTemporary", image.RelatedEntityType);
            var capacity = await CrabLotImportCapacity.ReadAsync(new UnitOfWork(verify),
                [scenario.AreaAId, scenario.AreaBId], null, ct);
            Assert.Equal(14, capacity.Sum(c => c.AvailableQuantity));
        }
        finally
        {
            await setup.Database.ExecuteSqlRawAsync("""
                DROP TRIGGER IF EXISTS phase2d_fail_receipt ON be."CrabLotCreateReceipts";
                DROP FUNCTION IF EXISTS be.phase2d_fail_receipt();
                """, ct);
        }
    }

    [Wf06PostgresFact]
    public async Task Phase2D_IdempotentCreate_ConcurrentReplayConsumesImageOnce()
    {
        var ct = CancellationToken.None;
        var scenario = await SeedScenarioAsync(ct);
        var imageId = Guid.NewGuid();
        await using (var db = CreateContext())
        {
            var old = await db.Set<CrabLot>().SingleAsync(l => l.Id == scenario.LotId, ct);
            old.Status = CrabLotStatuses.Cancelled;
            var manager = await db.AppUsers.SingleAsync(u => u.Id == scenario.ManagerId, ct);
            db.Set<MediaAsset>().Add(new MediaAsset {
                Id = imageId, Category = "image", UploadedBy = manager.Id,
                RelatedEntityId = manager.OwningFarmAdministratorId ?? manager.Id,
                RelatedEntityType = "CrabLotTemporary", CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync(ct);
        }
        var request = new CreateCrabLotRequest(Name: "Phase 2D replay", Quantity: 10,
            SupplierName: "Test supplier", TotalWeightKg: 2m,
            FarmingAreaIds: [scenario.AreaAId, scenario.AreaBId],
            TemporaryAttachmentIds: [imageId],
            AreaPlan: [new(scenario.AreaAId, 4), new(scenario.AreaBId, 6)]);
        var key = Guid.NewGuid().ToString("D");
        async Task<Guid> Create(CreateCrabLotRequest payload)
        {
            await using var db = CreateContext();
            var service = new FarmLotService(new UnitOfWork(db), Mock.Of<IPublicImageStorage>(),
                CreateCurrentUser(scenario.ManagerId).Object);
            return (await service.CreateLotIdempotentAsync(payload, key, ct)).Data!.Id;
        }
        async Task<Guid?> Concurrent()
        {
            try { return await Create(request); }
            catch (DbUpdateConcurrencyException) { return null; }
            catch (AppException ex) when (ex.StatusCode == 409) { return null; }
        }
        var results = await Task.WhenAll(Concurrent(), Concurrent());
        var id = Assert.Single(results.Where(x => x.HasValue).Select(x => x!.Value).Distinct());
        // The first response may be lost after commit. Replaying from a new
        // context must return the same lot without consuming the image again.
        Assert.Equal(id, await Create(request));
        await Assert.ThrowsAsync<AppException>(() => Create(request with {
            AreaPlan = [new(scenario.AreaAId, 5), new(scenario.AreaBId, 5)]
        }));
        await using var verify = CreateContext();
        Assert.Equal(1, await verify.Set<CrabLotCreateReceipt>().CountAsync(r => r.OwnerId == scenario.ManagerId && r.RequestKey == key, ct));
        var image = await verify.Set<MediaAsset>().AsNoTracking().SingleAsync(x => x.Id == imageId, ct);
        Assert.Equal(id, image.RelatedEntityId);
        Assert.Equal("CrabLot", image.RelatedEntityType);
        var capacity = await CrabLotImportCapacity.ReadAsync(new UnitOfWork(verify),
            [scenario.AreaAId, scenario.AreaBId], null, ct);
        Assert.Equal(4, capacity.Sum(c => c.AvailableQuantity));
    }

    [Wf06PostgresFact]
    public async Task Phase2D_CreateFortyThirtyFiveTwentyFive_ReservesExactlyOneHundred()
    {
        var ct = CancellationToken.None;
        var scenario = await SeedScenarioAsync(ct);
        Guid areaCId;
        await using (var db = CreateContext())
        {
            var old = await db.Set<CrabLot>().SingleAsync(l => l.Id == scenario.LotId, ct);
            old.Status = CrabLotStatuses.Cancelled;
            var manager = await db.AppUsers.SingleAsync(u => u.Id == scenario.ManagerId, ct);
            var admin = await db.AppUsers.SingleAsync(u => u.Id == manager.OwningFarmAdministratorId, ct);
            var rowA = await db.Set<FarmingRow>().SingleAsync(r => r.Id == scenario.RowAId, ct);
            var rowB = await db.Set<FarmingRow>().SingleAsync(r => r.Id == scenario.RowBId, ct);
            var areaC = CreateArea(admin);
            areaCId = areaC.Id;
            var rowC = CreateRow(areaC, 25);
            rowA.Capacity = 40;
            rowB.Capacity = 35;
            db.FarmingAreas.Add(areaC);
            db.Set<FarmingRow>().Add(rowC);
            db.Set<Box>().AddRange(CreateBoxes(rowA, 34));
            db.Set<Box>().AddRange(CreateBoxes(rowB, 27));
            db.Set<Box>().AddRange(CreateBoxes(rowC, 25));
            db.Set<FarmManagerAssignment>().Add(CreateManagerMembership(manager, areaC, admin));
            await db.SaveChangesAsync(ct);
        }
        await using var context = CreateContext();
        var service = new FarmLotService(new UnitOfWork(context), Mock.Of<IPublicImageStorage>(),
            CreateCurrentUser(scenario.ManagerId).Object);
        var created = (await service.CreateLotAsync(new CreateCrabLotRequest(Name: "Phase 2D 100",
            Quantity: 100, SupplierName: "Test supplier", TotalWeightKg: 20m,
            FarmingAreaIds: [scenario.AreaAId, scenario.AreaBId, areaCId]), ct)).Data!;
        var links = await context.Set<CrabLotArea>().AsNoTracking()
            .Where(a => a.CrabLotId == created.Id).ToListAsync(ct);
        Assert.Equal(40, links.Single(a => a.FarmingAreaId == scenario.AreaAId).PlannedQuantity);
        Assert.Equal(35, links.Single(a => a.FarmingAreaId == scenario.AreaBId).PlannedQuantity);
        Assert.Equal(25, links.Single(a => a.FarmingAreaId == areaCId).PlannedQuantity);
        Assert.False(await context.Set<Crab>().AnyAsync(c => c.CrabLotId == created.Id, ct));
        Assert.False(await context.Set<CrabLotStockingAssignment>().AnyAsync(a => a.CrabLotId == created.Id, ct));
        var capacity = await CrabLotImportCapacity.ReadAsync(new UnitOfWork(context),
            [scenario.AreaAId, scenario.AreaBId, areaCId], null, ct);
        Assert.All(capacity, c => Assert.Equal(0, c.AvailableQuantity));
    }

    [Wf06PostgresFact]
    public async Task Phase2E_ThreeAreas_InspectionStockingApprovalAndClosure()
    {
        var ct = CancellationToken.None;
        var scenario = await SeedScenarioAsync(ct);
        Guid areaC, staffC;
        Guid[] boxesA, boxesB, boxesC;
        await using (var db = CreateContext())
        {
            var old = await db.Set<CrabLot>().SingleAsync(l => l.Id == scenario.LotId, ct);
            old.Status = CrabLotStatuses.Cancelled;
            var manager = await db.AppUsers.SingleAsync(u => u.Id == scenario.ManagerId, ct);
            var admin = await db.AppUsers.SingleAsync(u => u.Id == scenario.AdministratorId, ct);
            var area = CreateArea(admin);
            areaC = area.Id;
            var row = CreateRow(area, 25);
            var rowA = await db.Set<FarmingRow>().SingleAsync(r => r.Id == scenario.RowAId, ct);
            var rowB = await db.Set<FarmingRow>().SingleAsync(r => r.Id == scenario.RowBId, ct);
            rowA.Capacity = 40;
            rowB.Capacity = 35;
            var a = CreateBoxes(rowA, 34);
            var b = CreateBoxes(rowB, 27);
            var c = CreateBoxes(row, 25);
            // Include the original boxes as well as the newly created boxes.
            boxesA = scenario.AreaABoxIds.Concat(a.Select(x => x.Id)).ToArray();
            boxesB = scenario.AreaBBoxIds.Concat(b.Select(x => x.Id)).ToArray();
            boxesC = c.Select(x => x.Id).ToArray();
            var staff = CreateUser(UserRole.FarmStaff, admin.Id);
            staffC = staff.Id;
            db.FarmingAreas.Add(area);
            db.Set<FarmingRow>().Add(row);
            db.Set<Box>().AddRange(a.Concat(b).Concat(c));
            db.AppUsers.Add(staff);
            db.Set<FarmManagerAssignment>().Add(CreateManagerMembership(manager, area, admin));
            db.Set<FarmStaffAssignment>().Add(CreateStaffMembership(staff, manager, area, admin));
            await db.SaveChangesAsync(ct);
        }
        var root = Path.Combine(Path.GetTempPath(), "crabsense-e2e-" + Guid.NewGuid().ToString("N"));
        try
        {
            var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["MediaStorage:LocalRoot"] = root }).Build();
            var storage = new CrabSenseBE.Infrastructure.Services.LocalMediaStorageService(config,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<CrabSenseBE.Infrastructure.Services.LocalMediaStorageService>.Instance);
            await using var api = PermissionApiFactory.Create(services =>
            {
                services.AddDbContext<AppDbContext>(options => options.UseNpgsql(GetConnectionString(), pg =>
                {
                    pg.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName);
                    pg.MigrationsHistoryTable("__EFMigrationsHistory", "be");
                }));
                services.AddScoped<IUnitOfWork, UnitOfWork>();
                services.AddSingleton(Mock.Of<IPublicImageStorage>());
                services.AddSingleton<IInboundMediaStorage>(storage);
                services.AddScoped<IFarmLotService, FarmLotService>();
                services.AddScoped<CrabLotInspectionService>();
                services.AddScoped<ICrabLotInspectionService, CrabLotInspectionService>();
                services.AddScoped<ICrabLotStockingService, CrabLotStockingService>();
            });
            async Task<T> Post<T>(Guid actor, string role, string path, object body, string? key = null)
            {
                using var response = await api.SendAsync(role, actor, HttpMethod.Post, path, JsonContent.Create(body), key);
                var json = await response.Content.ReadAsStringAsync(ct);
                Assert.True(response.IsSuccessStatusCode, $"HTTP {(int)response.StatusCode}: {json}");
                return JsonSerializer.Deserialize<ApiResponse<T>>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.Data!;
            }
            Guid upload;
            using (var bitmap = new SkiaSharp.SKBitmap(2, 2))
            using (var image = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100))
            using (var form = new MultipartFormDataContent())
            {
                var content = new ByteArrayContent(image.ToArray());
                content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
                form.Add(content, "file", "lot.png");
                using var response = await api.SendAsync("FarmManager", scenario.ManagerId, HttpMethod.Post,
                    "/api/crab-lots/temporary-images", form);
                Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(ct));
                upload = JsonSerializer.Deserialize<ApiResponse<Guid>>(await response.Content.ReadAsStringAsync(ct),
                    new JsonSerializerOptions(JsonSerializerDefaults.Web))!.Data;
            }
            var request = new CreateCrabLotRequest(Name: "Three area acceptance", Quantity: 100,
                SupplierName: "Test supplier", TotalWeightKg: 20m,
                FarmingAreaIds: [scenario.AreaAId, scenario.AreaBId, areaC], TemporaryAttachmentIds: [upload]);
            var key = Guid.NewGuid().ToString("D");
            var createdLot = await Post<CrabLotDto>(scenario.ManagerId, "FarmManager", "/api/crab-lots", request, key);
            Assert.Equal(CrabLotStatuses.Pending, createdLot.Status);
            var lotId = createdLot.Id;
            Assert.Equal(lotId, (await Post<CrabLotDto>(scenario.ManagerId, "FarmManager", "/api/crab-lots", request, key)).Id);
            await using (var db = CreateContext())
            {
                var links = await db.Set<CrabLotArea>().Where(x => x.CrabLotId == lotId).ToListAsync(ct);
                Assert.Equal(40, links.Single(x => x.FarmingAreaId == scenario.AreaAId).PlannedQuantity);
                Assert.Equal(35, links.Single(x => x.FarmingAreaId == scenario.AreaBId).PlannedQuantity);
                Assert.Equal(25, links.Single(x => x.FarmingAreaId == areaC).PlannedQuantity);
                var cap = await CrabLotImportCapacity.ReadAsync(new UnitOfWork(db), [scenario.AreaAId, scenario.AreaBId, areaC], null, ct);
                Assert.All(cap, x => Assert.Equal(0, x.AvailableQuantity));
            }
            var firstAreaPath = $"/api/crab-lots/{lotId}/area-inspections/{scenario.AreaAId}";
            using (var delegated = await api.SendAsync("FarmManager", scenario.ManagerId, HttpMethod.Put,
                $"{firstAreaPath}/assignment", JsonContent.Create(new AreaInspectionAssignmentRequest(scenario.StaffAId, null))))
                Assert.Equal(System.Net.HttpStatusCode.Forbidden, delegated.StatusCode);

            using (var legacy = await api.SendAsync("FarmManager", scenario.ManagerId, HttpMethod.Post,
                $"/api/crab-lots/{lotId}/inspections/assign", JsonContent.Create(new { staffUserId = scenario.StaffAId })))
                Assert.False(legacy.IsSuccessStatusCode);

            foreach (var (areaId, quantity) in new[] { (scenario.AreaAId, 40), (scenario.AreaBId, 35), (areaC, 25) })
            {
                var path = $"/api/crab-lots/{lotId}/area-inspections/{areaId}";
                using var claimed = await api.SendAsync("FarmManager", scenario.ManagerId, HttpMethod.Put,
                    $"{path}/assignment", JsonContent.Create(new AreaInspectionAssignmentRequest(scenario.ManagerId, null)));
                var claimJson = await claimed.Content.ReadAsStringAsync(ct);
                Assert.True(claimed.IsSuccessStatusCode, claimJson);
                using var claim = JsonDocument.Parse(claimJson);
                var task = claim.RootElement.GetProperty("data");
                var submission = new AreaInspectionSubmission(task.GetProperty("version").GetInt64(),
                    quantity, 0, "Good", null, quantity, 0, 0);
                using var staffSubmit = await api.SendAsync("FarmStaff", scenario.StaffAId, HttpMethod.Post,
                    $"/api/area-inspections/tasks/{task.GetProperty("id").GetGuid()}/submit", JsonContent.Create(submission));
                Assert.False(staffSubmit.IsSuccessStatusCode);
                using var staffConfirm = await api.SendAsync("FarmStaff", scenario.StaffAId, HttpMethod.Post,
                    $"{path}/confirm", JsonContent.Create(submission));
                Assert.Equal(System.Net.HttpStatusCode.Forbidden, staffConfirm.StatusCode);
                var inspected = await Post<CrabLotAreaInspection>(scenario.ManagerId, "FarmManager",
                    $"{path}/confirm", submission);
                Assert.Equal("Accepted", inspected.Status);
                Assert.Equal(quantity, inspected.AcceptedLiveQuantity);
            }
            await using (var db = CreateContext())
            {
                var inspectedLot = await db.Set<CrabLot>().AsNoTracking().SingleAsync(lot => lot.Id == lotId, ct);
                Assert.Equal(CrabLotStatuses.PendingStocking, inspectedLot.Status);
            }
            async Task<uint> Version()
            {
                await using var db = CreateContext();
                return await db.Set<CrabLot>().Where(x => x.Id == lotId).Select(x => x.ConcurrencyVersion).SingleAsync(ct);
            }
            async Task<CrabLotStockingOperationDto> Assign(Guid staff, Guid area)
            {
                return await Post<CrabLotStockingOperationDto>(scenario.ManagerId, "FarmManager",
                    $"/api/crab-lots/{lotId}/stocking/assign", new AssignCrabLotStockingRequest {
                        StaffUserId = staff, FarmingAreaId = area, ExpectedLotVersion = await Version() });
            }
            async Task<System.Net.HttpStatusCode> TryAssign(Guid actor, string role, Guid area)
            {
                using var response = await api.SendAsync(role, actor, HttpMethod.Post,
                    $"/api/crab-lots/{lotId}/stocking/assign",
                    JsonContent.Create(new AssignCrabLotStockingRequest {
                        StaffUserId = scenario.StaffAId, FarmingAreaId = area, ExpectedLotVersion = await Version() }));
                return response.StatusCode;
            }
            Assert.Equal(System.Net.HttpStatusCode.Forbidden,
                await TryAssign(scenario.StaffAId, "FarmStaff", scenario.AreaAId));
            Assert.Equal(System.Net.HttpStatusCode.Forbidden,
                await TryAssign(scenario.OtherManagerId, "FarmManager", scenario.AreaAId));
            Assert.False((int)await TryAssign(scenario.ManagerId, "FarmManager", Guid.NewGuid()) is >= 200 and < 300);
            var firstAssignment = await Assign(scenario.StaffAId, scenario.AreaAId);
            Assert.Equal(CrabLotStatuses.Allocating, firstAssignment.LotStatus);
            var assignments = new[] { firstAssignment,
                await Assign(scenario.StaffBId, scenario.AreaBId), await Assign(staffC, areaC) };
            Assert.Equal(System.Net.HttpStatusCode.Conflict,
                await TryAssign(scenario.ManagerId, "FarmManager", scenario.AreaAId));
            var staffIds = new[] { scenario.StaffAId, scenario.StaffBId, staffC };
            var boxSets = new[] { boxesA, boxesB, boxesC };
            for (var i = 0; i < 3; i++)
            {
                await using var db = CreateContext();
                await CreateStockingService(db, staffIds[i]).StartStockingAsync(lotId,
                    new StartCrabLotStockingRequest { ExpectedLotVersion = await Version(),
                        ExpectedAssignmentVersion = assignments[i].Assignment.ConcurrencyVersion }, ct);
            }

            for (var i = 0; i < 3; i++)
            {
                var id = assignments[i].Assignment.Id;
                long av;
                await using (var db = CreateContext())
                    av = await db.Set<CrabLotStockingAssignment>().Where(x => x.Id == id).Select(x => x.ConcurrencyVersion).SingleAsync(ct);
                var images = boxSets[i].Select(_ => new MediaAsset { Id = Guid.NewGuid(), Category = "image",
                    RelatedEntityType = "crab-pending", UploadedBy = staffIds[i] }).ToArray();
                await using (var db = CreateContext())
                {
                    db.Set<MediaAsset>().AddRange(images);
                    await db.SaveChangesAsync(ct);
                }
                await using (var db = CreateContext())
                {
                    var result = await CreateStockingService(db, staffIds[i]).RegisterCrabsAsync(lotId,
                        new RegisterCrabLotCrabsRequest { ExpectedLotVersion = await Version(), ExpectedAssignmentVersion = av,
                            AllocationMode = "Manual", Items = boxSets[i].Select((box, n) => new CrabLotRegistrationItem {
                                BoxId = box, ImageUrls = [$"/api/media/{images[n].Id:D}/content"],
                                WeightGram = 120m, CarapaceWidthMm = 85m, CarapaceLengthMm = 65m, Gender = "Male", InitialCondition = "Khỏe"
                            }).ToList() }, ct);
                    Assert.True(result.Success);
                }
            }
            await using (var db = CreateContext())
            {
                var draft = await LegacyStockingSummaryFixture.SeedDraftAsync(db, lotId, scenario.StaffAId, ct);
                Assert.Equal(100, draft.RegisteredCount);
                var submitted = await LegacyStockingSummaryFixture.SeedSubmittedAsync(db, draft.Id, ct);
                await using var reviewDb = CreateContext();
                Assert.True((await CreateStockingService(reviewDb, scenario.ManagerId).ApproveStockingSummaryAsync(lotId, draft.Id, new ApproveCrabLotStockingSummaryRequest {
                    ExpectedLotVersion = submitted.LotConcurrencyVersion, ExpectedAssignmentVersion = submitted.AssignmentConcurrencyVersion,
                    ExpectedSummaryVersion = submitted.SummaryConcurrencyVersion }, ct)).Success);
            }
            await using (var db = CreateContext())
            {
                var crabs = await db.Set<Crab>().AsNoTracking().Where(x => x.CrabLotId == lotId).ToListAsync(ct);
                Assert.Equal(100, crabs.Count);
                Assert.Equal(100, crabs.Where(x => x.BoxId.HasValue).Select(x => x.BoxId).Distinct().Count());
                var cap = await CrabLotImportCapacity.ReadAsync(new UnitOfWork(db), [scenario.AreaAId, scenario.AreaBId, areaC], null, ct);
                Assert.All(cap, x => Assert.Equal(0, x.AvailableQuantity));
                var service = new FarmLotService(new UnitOfWork(db), Mock.Of<IPublicImageStorage>(), CreateCurrentUser(scenario.ManagerId).Object, storage);
                Assert.True((await service.CloseLotAsync(lotId, new CloseCrabLotRequest("Test disposition"), ct)).Success);
            }
            // Exercise the real cleanup worker against isolated PostgreSQL and files.
            Guid expiredId;
            await using (var db = CreateContext())
            {
                var service = new FarmLotService(new UnitOfWork(db), Mock.Of<IPublicImageStorage>(),
                    CreateCurrentUser(scenario.ManagerId).Object, storage);
                using var bitmap = new SkiaSharp.SKBitmap(2, 2);
                using var image = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
                using var stream = new MemoryStream(image.ToArray());
                expiredId = (await service.UploadTemporaryImageAsync(new CrabImageFile(stream, "expired.png", "image/png"), ct)).Data;
            }
            string expiredKey, consumedKey;
            await using (var db = CreateContext())
            {
                var expired = await db.Set<MediaAsset>().SingleAsync(x => x.Id == expiredId, ct);
                expired.CreatedAt = DateTime.UtcNow.AddDays(-8);
                expiredKey = expired.StorageKey!;
                consumedKey = (await db.Set<MediaAsset>().SingleAsync(x => x.Id == upload, ct)).StorageKey!;
                await db.SaveChangesAsync(ct);
            }
            var flaky = new Mock<IInboundMediaStorage>();
            flaky.SetupGet(x => x.ProviderName).Returns(storage.ProviderName);
            var fail = true;
            flaky.Setup(x => x.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns((string key, CancellationToken token) =>
                {
                    if (fail) throw new IOException("Isolated simulated delete failure");
                    return storage.DeleteAsync(key, token);
                });
            var registrations = new ServiceCollection();
            registrations.AddDbContext<AppDbContext>(options => options.UseNpgsql(GetConnectionString(), pg =>
                pg.MigrationsHistoryTable("__EFMigrationsHistory", "be")));
            registrations.AddSingleton<IInboundMediaStorage>(flaky.Object);
            await using var provider = registrations.BuildServiceProvider();
            using var worker = new CrabSenseBE.Api.Services.CrabLotTemporaryImageCleanupWorker(
                provider.GetRequiredService<IServiceScopeFactory>(),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<CrabSenseBE.Api.Services.CrabLotTemporaryImageCleanupWorker>.Instance);
            async Task Clean()
            {
                var method = typeof(CrabSenseBE.Api.Services.CrabLotTemporaryImageCleanupWorker)
                    .GetMethod("CleanAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                await (Task)method.Invoke(worker, [ct])!;
            }
            await Clean();
            await using (var db = CreateContext())
            {
                Assert.Equal("CrabLotTemporaryDeleted", (await db.Set<MediaAsset>().SingleAsync(x => x.Id == expiredId, ct)).RelatedEntityType);
                Assert.True(await db.Set<MediaAsset>().AnyAsync(x => x.Id == upload, ct));
            }
            await using (var file = await storage.DownloadAsync(expiredKey, ct)) Assert.True(file.Length > 0);
            fail = false;
            await Clean();
            await Clean();
            await using (var db = CreateContext())
            {
                Assert.False(await db.Set<MediaAsset>().AnyAsync(x => x.Id == expiredId, ct));
                Assert.True(await db.Set<MediaAsset>().AnyAsync(x => x.Id == upload, ct));
            }
            await Assert.ThrowsAnyAsync<IOException>(() => storage.DownloadAsync(expiredKey, ct));
            await using (var file = await storage.DownloadAsync(consumedKey, ct)) Assert.True(file.Length > 0);
        }
        finally
        {
            if (Directory.Exists(root) && Path.GetFileName(root).StartsWith("crabsense-e2e-", StringComparison.Ordinal))
                Directory.Delete(root, recursive: true);
        }
    }

    [Wf06PostgresFact]
    public async Task WholeLotInspection_PartialAcceptance_AllocateThenComplete()
    {
        var ct = CancellationToken.None;
        var scenario = await SeedScenarioAsync(ct);
        await using (var setup = CreateContext())
        {
            var previous = await setup.Set<CrabLot>().SingleAsync(lot => lot.Id == scenario.LotId, ct);
            previous.Status = CrabLotStatuses.Cancelled;
            await setup.SaveChangesAsync(ct);
        }

        var manager = CreateCurrentUser(scenario.ManagerId).Object;
        await using var managerDb = CreateContext();
        var lotService = new FarmLotService(new UnitOfWork(managerDb), Mock.Of<IPublicImageStorage>(), manager);
        var managerInspection = new CrabLotInspectionService(new UnitOfWork(managerDb), manager);
        var stocking = CreateStockingService(managerDb, scenario.ManagerId);
        var lot = (await lotService.CreateLotAsync(new CreateCrabLotRequest(
            Name: "Whole lot quality", Quantity: 6, SupplierName: "Test supplier", TotalWeightKg: 1.2m,
            FarmingAreaIds: [scenario.AreaAId, scenario.AreaBId], AreaPlan: []), ct)).Data!;
        Assert.Equal(CrabLotStatuses.Pending, lot.Status);
        Assert.All(lot.AreaPlan!, area => Assert.Equal(0, area.Quantity));
        Assert.Equal("PENDING_INSPECTION", lot.InboundStage);

        async Task<CrabLotDto> ReadLot(Guid id)
        {
            await using var db = CreateContext();
            var reader = new FarmLotService(new UnitOfWork(db), Mock.Of<IPublicImageStorage>(), manager);
            return (await reader.GetLotByIdAsync(id, ct)).Data!;
        }

        var rejectedLot = (await lotService.CreateLotAsync(new CreateCrabLotRequest(
            Name: "Rejected quality", Quantity: 1, SupplierName: "Test supplier", TotalWeightKg: 0.2m,
            FarmingAreaIds: [scenario.AreaAId], AreaPlan: []), ct)).Data!;
        var rejectedReport = (await managerInspection.CreateDirectInspectionAsync(rejectedLot.Id,
            new CreateDirectCrabLotInspectionRequest
            {
                ActualQuantity = 1, ActualDeadOnArrival = 1,
                HealthyQuantity = 0, WeakQuantity = 0, InjuredQuantity = 0,
                Result = "Bad", AcceptedQuantity = 0, ConditionNotes = "Cua chết."
            }, ct)).Data!;
        Assert.Equal("REJECTED", (await ReadLot(rejectedLot.Id)).InboundStage);
        Assert.Equal("CANCELLED", (await ReadLot(scenario.LotId)).InboundStage);

        var totalBoxes = scenario.AreaABoxIds.Length + scenario.AreaBBoxIds.Length;
        var overCapacity = await Assert.ThrowsAsync<AppException>(() =>
            managerInspection.CreateDirectInspectionAsync(lot.Id,
                new CreateDirectCrabLotInspectionRequest
                {
                    ActualQuantity = totalBoxes + 1, ActualDeadOnArrival = 1,
                    HealthyQuantity = totalBoxes, WeakQuantity = 0, InjuredQuantity = 0,
                    Result = "Good", AcceptedQuantity = 3
                }, ct));
        Assert.Equal(400, overCapacity.StatusCode);
        Assert.Contains($"vượt quá {totalBoxes} hộp", overCapacity.Message);

        var report = (await managerInspection.CreateDirectInspectionAsync(lot.Id,
            new CreateDirectCrabLotInspectionRequest
            {
                ActualQuantity = totalBoxes, ActualDeadOnArrival = 1,
                HealthyQuantity = totalBoxes - 3, WeakQuantity = 1, InjuredQuantity = 1,
                Result = "Bad", AcceptedQuantity = 3,
                ConditionNotes = "Một con bị thương, một con chết."
            }, ct)).Data!;
        Assert.Equal("Bad", report.Result);
        Assert.Equal(totalBoxes, report.ActualQuantity);
        Assert.Equal(totalBoxes - 1, report.ActualLiveQuantity);
        Assert.Equal(3, report.AcceptedQuantity);
        Assert.Equal(CrabLotStatuses.PendingStocking, report.CrabLotStatus);

        var listed = (await lotService.GetLotsAsync(ct)).Data!.Single(row => row.Id == lot.Id);
        Assert.Equal(6, listed.Quantity);
        Assert.Equal("PENDING_ALLOCATION", listed.InboundStage);
        Assert.Equal((long?)totalBoxes, listed.ActualReceivedQuantity);
        Assert.Equal(1L, listed.InspectionDeadQuantity);

        async Task<uint> Version()
        {
            await using var db = CreateContext();
            return await db.Set<CrabLot>().AsNoTracking().Where(x => x.Id == lot.Id)
                .Select(x => x.ConcurrencyVersion).SingleAsync(ct);
        }

        async Task<CrabLotStockingOperationDto> Assign(Guid area, Guid staff)
        {
            var request = new AssignCrabLotStockingRequest
            {
                FarmingAreaId = area, StaffUserId = staff, ExpectedLotVersion = await Version()
            };
            return (await stocking.AssignStockingAsync(lot.Id, request, ct)).Data!;
        }

        await Assert.ThrowsAsync<AppException>(() => Assign(scenario.AreaAId, scenario.StaffAId));
        var version = await Version();
        await Assert.ThrowsAsync<AppException>(() => lotService.AdjustAreaPlanAsync(
            lot.Id, new(version, [new(scenario.AreaAId, 4)]), ct));
        async Task SetFirstAreaBoxStatus(string status)
        {
            await using var db = CreateContext();
            await db.Set<Box>().Where(box => scenario.AreaABoxIds.Contains(box.Id))
                .ExecuteUpdateAsync(setters => setters.SetProperty(box => box.Status, status), ct);
        }

        await SetFirstAreaBoxStatus("maintenance");
        var reducedCapacity = await Assert.ThrowsAsync<AppException>(() =>
            lotService.AdjustAreaPlanAsync(lot.Id, new(version, [new(scenario.AreaAId, 3)]), ct));
        Assert.Equal(409, reducedCapacity.StatusCode);
        Assert.Equal(version, await Version());
        await SetFirstAreaBoxStatus("empty");

        var plan = (await lotService.AdjustAreaPlanAsync(
            lot.Id, new(version, [new(scenario.AreaAId, 3)]), ct)).Data!;
        Assert.Equal(0, plan.AreaPlan!.Single(area => area.FarmingAreaId == scenario.AreaBId).Quantity);
        Assert.Equal("PENDING_ASSIGNMENT", plan.InboundStage);
        await Assert.ThrowsAsync<AppException>(() => Assign(scenario.AreaBId, scenario.StaffBId));

        var assigned = await Assign(scenario.AreaAId, scenario.StaffAId);
        Assert.Equal(CrabLotStatuses.Allocating, assigned.LotStatus);
        Assert.Equal(3, assigned.Assignment.TargetQuantity);
        Assert.Equal("PENDING_STOCKING", (await ReadLot(lot.Id)).InboundStage);

        await using var staffDb = CreateContext();
        var staff = CreateStockingService(staffDb, scenario.StaffAId);
        var started = (await staff.StartStockingAsync(lot.Id, new StartCrabLotStockingRequest
        {
            ExpectedLotVersion = await Version(), ExpectedAssignmentVersion = assigned.Assignment.ConcurrencyVersion
        }, ct)).Data!;
        Assert.Equal("STOCKING_IN_PROGRESS", (await staff.GetStockingDetailsAsync(lot.Id, ct)).Data!.InboundStage);
        var boxes = scenario.AreaABoxIds.Take(3).ToArray();
        var images = boxes.Select(_ => new MediaAsset { Id = Guid.NewGuid(), Category = "image",
            RelatedEntityType = "crab-pending", UploadedBy = scenario.StaffAId }).ToArray();
        staffDb.Set<MediaAsset>().AddRange(images);
        await staffDb.SaveChangesAsync(ct);
        var registered = (await staff.RegisterCrabsAsync(lot.Id, new RegisterCrabLotCrabsRequest
        {
            ExpectedLotVersion = await Version(),
            ExpectedAssignmentVersion = started.Assignment.ConcurrencyVersion,
            AllocationMode = "Manual",
            Items = boxes.Select((box, index) => new CrabLotRegistrationItem
            {
                BoxId = box, WeightGram = 120m, CarapaceWidthMm = 85m, CarapaceLengthMm = 65m,
                Gender = "Male", InitialCondition = "Khỏe", ImageUrls = [$"/api/media/{images[index].Id:D}/content"]
            }).ToList()
        }, ct)).Data!;
        Assert.Equal(3, registered.RegisteredQuantity);
        await staff.CompleteStockingAreaAsync(lot.Id, await Version(), registered.AssignmentConcurrencyVersion, ct);

        await using var verify = CreateContext();
        Assert.Equal(CrabLotStatuses.Completed, await verify.Set<CrabLot>().Where(x => x.Id == lot.Id)
            .Select(x => x.Status).SingleAsync(ct));
        var saved = await verify.Set<CrabLotInspectionReport>().AsNoTracking().SingleAsync(x => x.Id == report.Id, ct);
        var completedLot = await ReadLot(lot.Id);
        Assert.Equal("COMPLETED", completedLot.InboundStage);
        Assert.Equal(1, completedLot.StockingAreasTotal);
        Assert.Equal(1, completedLot.StockingAreasCompleted);
        var savedRejection = await verify.Set<CrabLotInspectionReport>().AsNoTracking()
            .SingleAsync(x => x.Id == rejectedReport.Id, ct);
        Assert.Equal(0, savedRejection.AcceptedQuantity);
        Assert.Equal(totalBoxes, saved.ActualQuantity);
        Assert.Equal(1, saved.ActualDeadOnArrival);
        Assert.Equal(1, saved.WeakQuantity);
        Assert.Equal(3, saved.AcceptedQuantity);
        Assert.False(await verify.Set<CrabLotAreaInspection>().AnyAsync(x => x.CrabLotId == lot.Id, ct));
    }

    [Wf06PostgresFact]
    public async Task Phase2D_ConcurrentCreate_RespectsSharedCapacity()
    {
        var ct = CancellationToken.None;
        var scenario = await SeedScenarioAsync(ct);
        await using (var db = CreateContext())
        {
            var old = await db.Set<CrabLot>().SingleAsync(l => l.Id == scenario.LotId, ct);
            old.Status = CrabLotStatuses.Cancelled;
            await db.SaveChangesAsync(ct);
        }
        async Task<bool> Create(string name)
        {
            await using var db = CreateContext();
            var service = new FarmLotService(new UnitOfWork(db), Mock.Of<IPublicImageStorage>(),
                CreateCurrentUser(scenario.ManagerId).Object);
            try
            {
                var result = await service.CreateLotAsync(new CreateCrabLotRequest(Name: name,
                    Quantity: 10, SupplierName: "Test supplier", TotalWeightKg: 2m,
                    FarmingAreaIds: [scenario.AreaAId, scenario.AreaBId]), ct);
                return result.Success;
            }
            catch (AppException) { return false; }
            catch (DbUpdateConcurrencyException) { return false; }
        }
        var results = await Task.WhenAll(Create("Concurrent A"), Create("Concurrent B"));
        Assert.Single(results.Where(x => x));
        await using var verify = CreateContext();
        var capacity = await CrabLotImportCapacity.ReadAsync(new UnitOfWork(verify),
            [scenario.AreaAId, scenario.AreaBId], null, ct);
        Assert.Equal(4, capacity.Sum(x => x.AvailableQuantity));
    }

    [Wf06PostgresFact]
    public Task Phase2D_AreasStartIndependently() => RunIndependentAreaStockingAsync(false);

    [Wf06PostgresFact]
    public Task DirectStocking_OnlyLastAreaCompletesLot() => RunIndependentAreaStockingAsync(true);

    [Wf06PostgresFact]
    public Task Shortfall_ZeroRegistered_AllMissing() => RunIndependentAreaStockingAsync(true, 0, 3);

    [Wf06PostgresFact]
    public Task Shortfall_PartialReduction_CanRegisterRemaining() => RunIndependentAreaStockingAsync(true, 0, 1);

    [Wf06PostgresFact]
    public Task Shortfall_MultipleApprovals_PreservesHistory() =>
        RunIndependentAreaStockingAsync(true, 0, 1, secondMissing: 1);

    private async Task RunIndependentAreaStockingAsync(bool directCompletion,
        int initiallyRegistered = 2, int missing = 1, int secondMissing = 0)
    {
        var ct = CancellationToken.None;
        var scenario = await SeedScenarioAsync(ct);
        await using (var db = CreateContext())
        {
            var approvedLot = await db.Set<CrabLot>().SingleAsync(l => l.Id == scenario.LotId, ct);
            var planService = new FarmLotService(new UnitOfWork(db), Mock.Of<IPublicImageStorage>(),
                CreateCurrentUser(scenario.ManagerId).Object);
            var result = await planService.AdjustAreaPlanAsync(scenario.LotId,
                new AdjustCrabLotAreaPlanRequest(approvedLot.ConcurrencyVersion,
                    [new(scenario.AreaAId, 3), new(scenario.AreaBId, 3)]), ct);
            Assert.Equal(3, result.Data!.AreaPlan!.Single(x => x.FarmingAreaId == scenario.AreaAId).Quantity);
            Assert.Equal(3, result.Data!.AreaPlan!.Single(x => x.FarmingAreaId == scenario.AreaBId).Quantity);
        }
        await using (var db = CreateContext())
        {
            var after = await CrabLotImportCapacity.ReadAsync(new UnitOfWork(db),
                [scenario.AreaAId, scenario.AreaBId], null, ct);
            Assert.Equal(3, after.Single(x => x.FarmingAreaId == scenario.AreaAId).AvailableQuantity);
            Assert.Equal(5, after.Single(x => x.FarmingAreaId == scenario.AreaBId).AvailableQuantity);
        }
        async Task<uint> Version()
        {
            await using var db = CreateContext();
            return await db.Set<CrabLot>().Where(l => l.Id == scenario.LotId)
                .Select(l => l.ConcurrencyVersion).SingleAsync(ct);
        }
        async Task<CrabLotStockingOperationDto> Assign(Guid staff, Guid area)
        {
            await using var db = CreateContext();
            var response = await CreateStockingService(db, scenario.ManagerId).AssignStockingAsync(
                scenario.LotId, new AssignCrabLotStockingRequest {
                    StaffUserId = staff, FarmingAreaId = area, ExpectedLotVersion = await Version()
                }, ct);
            return response.Data!;
        }
        var a = await Assign(scenario.StaffAId, scenario.AreaAId);
        await using (var db = CreateContext())
        {
            var planService = new FarmLotService(new UnitOfWork(db), Mock.Of<IPublicImageStorage>(),
                CreateCurrentUser(scenario.ManagerId).Object);
            var version = await Version();
            await Assert.ThrowsAsync<AppException>(() => planService.AdjustAreaPlanAsync(scenario.LotId,
                new AdjustCrabLotAreaPlanRequest(version,
                    [new(scenario.AreaAId, 2), new(scenario.AreaBId, 4)]), ct));
        }
        var b = await Assign(scenario.StaffBId, scenario.AreaBId);
        Assert.Equal(3, a.Assignment.TargetQuantity);
        Assert.Equal(3, b.Assignment.TargetQuantity);
        async Task Start(Guid staff, CrabLotStockingOperationDto assignment)
        {
            await using var db = CreateContext();
            await CreateStockingService(db, staff).StartStockingAsync(scenario.LotId,
                new StartCrabLotStockingRequest {
                    ExpectedLotVersion = await Version(),
                    ExpectedAssignmentVersion = assignment.Assignment.ConcurrencyVersion
                }, ct);
        }
        await Start(scenario.StaffAId, a);
        await Task.Delay(30, ct);
        await Start(scenario.StaffBId, b);
        await using var verify = CreateContext();
        var assignments = await verify.Set<CrabLotStockingAssignment>().AsNoTracking()
            .Where(x => x.CrabLotId == scenario.LotId).ToListAsync(ct);
        var first = assignments.Single(x => x.FarmingAreaId == scenario.AreaAId);
        var second = assignments.Single(x => x.FarmingAreaId == scenario.AreaBId);
        var lot = await verify.Set<CrabLot>().AsNoTracking().SingleAsync(x => x.Id == scenario.LotId, ct);
        Assert.Equal(first.StartedAt, lot.StockedAt);
        Assert.True(second.StartedAt > first.StartedAt);
        Assert.Equal(CrabLotStatuses.Allocating, lot.Status);

        async Task<long> AssignmentVersion(Guid id)
        {
            await using var db = CreateContext();
            return await db.Set<CrabLotStockingAssignment>().Where(x => x.Id == id)
                .Select(x => x.ConcurrencyVersion).SingleAsync(ct);
        }
        async Task Register(Guid staff, Guid assignmentId, Guid[] boxes)
        {
            var images = boxes.Select(_ => new MediaAsset { Id = Guid.NewGuid(),
                Category = "image", RelatedEntityType = "crab-pending", UploadedBy = staff }).ToArray();
            await using (var db = CreateContext())
            {
                db.Set<MediaAsset>().AddRange(images);
                await db.SaveChangesAsync(ct);
            }
            await using var serviceDb = CreateContext();
            var result = await CreateStockingService(serviceDb, staff).RegisterCrabsAsync(
                scenario.LotId, new RegisterCrabLotCrabsRequest {
                    ExpectedLotVersion = await Version(),
                    ExpectedAssignmentVersion = await AssignmentVersion(assignmentId),
                    AllocationMode = "Manual",
                    Items = boxes.Select((box, i) => new CrabLotRegistrationItem {
                        BoxId = box, ImageUrls = [$"/api/media/{images[i].Id:D}/content"],
                        WeightGram = 120m, CarapaceWidthMm = 85m, CarapaceLengthMm = 65m,
                        Gender = "Male", InitialCondition = "Khỏe"
                    }).ToList()
                }, ct);
            Assert.True(result.Success);
        }
        await Assert.ThrowsAnyAsync<AppException>(() => Register(scenario.StaffAId, a.Assignment.Id, [scenario.AreaBBoxIds[0]]));
        await Register(scenario.StaffAId, a.Assignment.Id, scenario.AreaABoxIds.Take(3).ToArray());
        if (directCompletion)
        {
            var notifications = new Mock<INotificationService>();
            async Task Complete(Guid staff, Guid assignmentId)
            {
                await using var db = CreateContext();
                var service = new CrabLotStockingService(new UnitOfWork(db),
                    CreateCurrentUser(staff).Object, notifications.Object);
                await service.CompleteStockingAreaAsync(
                    scenario.LotId, await Version(), await AssignmentVersion(assignmentId), ct);
            }

            await Complete(scenario.StaffAId, a.Assignment.Id);
            var areaNotice = Assert.Single(notifications.Invocations);
            Assert.Equal(NotificationTypeCodes.CrabLotStockingCompleted, areaNotice.Arguments[0]);
            Assert.Equal(scenario.AreaAId, areaNotice.Arguments[3]);
            Assert.Equal("false", Assert.IsAssignableFrom<IReadOnlyDictionary<string, string?>>(
                areaNotice.Arguments[5])["lotCompleted"]);
            Assert.Equal(scenario.ManagerId, Assert.Single(
                Assert.IsAssignableFrom<IReadOnlyCollection<Guid>>(areaNotice.Arguments[7])));
            await using var completedDb = CreateContext();
            Assert.Equal(CrabLotStatuses.Allocating, await completedDb.Set<CrabLot>().AsNoTracking()
                .Where(x => x.Id == scenario.LotId).Select(x => x.Status).SingleAsync(ct));
            await using var progressDb = CreateContext();
            var reader = new FarmLotService(new UnitOfWork(progressDb), Mock.Of<IPublicImageStorage>(),
                CreateCurrentUser(scenario.ManagerId).Object);
            var partial = (await reader.GetLotByIdAsync(scenario.LotId, ct)).Data!;
            Assert.Equal("STOCKING_IN_PROGRESS", partial.InboundStage);
            Assert.Equal(2, partial.StockingAreasTotal);
            Assert.Equal(1, partial.StockingAreasCompleted);
            if (initiallyRegistered > 0)
                await Register(scenario.StaffBId, b.Assignment.Id,
                    scenario.AreaBBoxIds.Take(initiallyRegistered).ToArray());
            var adjustedTarget = 3 - missing;
            await using (var reportDb = CreateContext())
            {
                await reportDb.Set<AppUser>().Where(user => user.Id == scenario.StaffBId)
                    .ExecuteUpdateAsync(update => update.SetProperty(user => user.FullName, "Nhân viên báo thiếu"), ct);
                var notificationsOnReport = new Mock<INotificationService>();
                var staff = new CrabLotStockingService(new UnitOfWork(reportDb),
                    CreateCurrentUser(scenario.StaffBId).Object, notificationsOnReport.Object);
                const string reason = "Thiếu cua trước khi thả.";
                await staff.ReportStockingShortfallAsync(scenario.LotId, missing, reason, ct);
                var pending = await staff.GetStockingDetailsAsync(scenario.LotId, scenario.AreaBId, ct);
                Assert.True(pending.Data!.HasPendingShortfall);
                await using var pendingListDb = CreateContext();
                var pendingList = new FarmLotService(new UnitOfWork(pendingListDb),
                    Mock.Of<IPublicImageStorage>(), CreateCurrentUser(scenario.ManagerId).Object);
                Assert.Equal(0, (await pendingList.GetLotsAsync(ct)).Data!
                    .Single(row => row.Id == scenario.LotId).ApprovedStockingShortfallQuantity);
                await Assert.ThrowsAsync<AppException>(() =>
                    staff.ReportStockingShortfallAsync(scenario.LotId, missing, reason, ct));

                var notice = Assert.Single(notificationsOnReport.Invocations);
                Assert.Equal("crab_lot_stocking_shortfall_reported", notice.Arguments[0]);
                Assert.Contains($"{missing} con", Assert.IsType<string>(notice.Arguments[1]));
                Assert.Contains(reason, Assert.IsType<string>(notice.Arguments[1]));
                Assert.Equal(scenario.AreaBId, notice.Arguments[3]);
                var tokens = Assert.IsAssignableFrom<IDictionary<string, string?>>(notice.Arguments[5]);
                Assert.Equal(b.Assignment.Id.ToString(), tokens["assignmentId"]);
                Assert.Equal(scenario.LotId.ToString(), tokens["targetId"]);
                Assert.Equal(scenario.ManagerId,
                    Assert.Single(Assert.IsAssignableFrom<IEnumerable<Guid>>(notice.Arguments[7])));
            }
            await using (var approveDb = CreateContext())
            {
                var shortfallNotifications = new Mock<INotificationService>();
                var manager = new CrabLotStockingService(new UnitOfWork(approveDb),
                    CreateCurrentUser(scenario.ManagerId).Object, shortfallNotifications.Object);
                var requests = await manager.GetStockingShortfallsAsync(scenario.LotId, scenario.AreaBId, ct);
                var report = Assert.Single(requests.Data!);
                Assert.Equal(missing, report.MissingQuantity);
                var shortfallApproval = await manager.ApproveStockingShortfallAsync(scenario.LotId,
                    scenario.AreaBId, report.Id, await Version(), await AssignmentVersion(b.Assignment.Id), ct);
                Assert.Equal(adjustedTarget, shortfallApproval.Data!.TargetQuantity);
                var approvedDetails = await manager.GetStockingDetailsAsync(scenario.LotId, scenario.AreaBId, ct);
                Assert.False(approvedDetails.Data!.HasPendingShortfall);
                await using var approvedListDb = CreateContext();
                var approvedList = new FarmLotService(new UnitOfWork(approvedListDb),
                    Mock.Of<IPublicImageStorage>(), CreateCurrentUser(scenario.ManagerId).Object);
                Assert.Equal(missing, (await approvedList.GetLotsAsync(ct)).Data!
                    .Single(row => row.Id == scenario.LotId).ApprovedStockingShortfallQuantity);
                var shortfallNotice = Assert.Single(shortfallNotifications.Invocations);
                Assert.Equal("crab_lot_stocking_shortfall_approved", shortfallNotice.Arguments[0]);
                Assert.Equal(scenario.AreaBId, shortfallNotice.Arguments[3]);
                var tokens = Assert.IsAssignableFrom<IDictionary<string, string?>>(shortfallNotice.Arguments[5]);
                Assert.Equal(b.Assignment.Id.ToString(), tokens["targetId"]);
                var recipients = Assert.IsAssignableFrom<IEnumerable<Guid>>(shortfallNotice.Arguments[7]);
                Assert.Equal(scenario.StaffBId, Assert.Single(recipients));
                if (secondMissing > 0)
                {
                    await using var duplicateDb = CreateContext();
                    var duplicate = CreateStockingService(duplicateDb, scenario.ManagerId);
                    var currentLotVersion = await Version();
                    var currentAssignmentVersion = await AssignmentVersion(b.Assignment.Id);
                    await Assert.ThrowsAsync<AppException>(() => duplicate.ApproveStockingShortfallAsync(
                        scenario.LotId, scenario.AreaBId, report.Id, currentLotVersion, currentAssignmentVersion, ct));
                }
            }
            if (secondMissing > 0)
            {
                await using (var reportDb = CreateContext())
                {
                    var staff = CreateStockingService(reportDb, scenario.StaffBId);
                    await staff.ReportStockingShortfallAsync(scenario.LotId, secondMissing, "Báo thiếu lần hai.", ct);
                }
                await using var approveDb = CreateContext();
                var manager = CreateStockingService(approveDb, scenario.ManagerId);
                var requests = await manager.GetStockingShortfallsAsync(scenario.LotId, scenario.AreaBId, ct);
                var request = Assert.Single(requests.Data!);
                var decision = await manager.ApproveStockingShortfallAsync(scenario.LotId,
                    scenario.AreaBId, request.Id, await Version(), await AssignmentVersion(b.Assignment.Id), ct);
                adjustedTarget -= secondMissing;
                Assert.Equal(adjustedTarget, decision.Data!.TargetQuantity);
                var history = (await manager.GetStockingShortfallHistoryAsync(
                    scenario.LotId, scenario.AreaBId, ct)).Data!;
                Assert.Equal(new[] { (2, 1), (3, 2) },
                    history.Select(entry => (entry.PreviousTargetQuantity, entry.TargetQuantity)).ToArray());
                Assert.Equal("Báo thiếu lần hai.", history[0].Reason);
                Assert.All(history, entry =>
                {
                    Assert.Equal(scenario.ManagerId, entry.ApprovedByUserId);
                    Assert.NotEqual(default, entry.ApprovedAt);
                    Assert.Equal("Nhân viên báo thiếu", entry.ReportedByName);
                    Assert.NotEqual(entry.ApprovedByName, entry.ReportedByName);
                    Assert.NotNull(entry.ReportedAt);
                    Assert.True(entry.ReportedAt <= entry.ApprovedAt);
                });
                Assert.Equal(2, await approveDb.Set<OperationLog>().CountAsync(log =>
                    log.EntityId == b.Assignment.Id && log.Action == "StockingShortfallApproved", ct));
            }
            await using (var readDb = CreateContext())
            {
                var staff = CreateStockingService(readDb, scenario.StaffBId);
                var details = await staff.GetStockingDetailsAsync(scenario.LotId, scenario.AreaBId, ct);
                Assert.Equal(adjustedTarget, details.Data!.Assignment.TargetQuantity);
                Assert.Equal(adjustedTarget - initiallyRegistered, details.Data.RemainingQuantity);
                var original = await readDb.Set<CrabLotInspectionReport>().AsNoTracking()
                    .SingleAsync(row => row.Id == b.Assignment.InspectionReportId, ct);
                Assert.Equal(TargetQuantity, original.ActualQuantity - original.ActualDeadOnArrival);
            }
            if (adjustedTarget > initiallyRegistered)
            {
                await Assert.ThrowsAsync<AppException>(() => Complete(scenario.StaffBId, b.Assignment.Id));
                await Register(scenario.StaffBId, b.Assignment.Id,
                    scenario.AreaBBoxIds.Skip(initiallyRegistered)
                        .Take(adjustedTarget - initiallyRegistered).ToArray());
            }
            await Complete(scenario.StaffBId, b.Assignment.Id);
            var completionNotices = notifications.Invocations
                .Where(call => Equals(call.Arguments[0], NotificationTypeCodes.CrabLotStockingCompleted)).ToArray();
            Assert.Equal(2, completionNotices.Length);
            var notification = completionNotices[1];
            Assert.Equal(scenario.AreaBId, notification.Arguments[3]);
            Assert.Equal("true", Assert.IsAssignableFrom<IReadOnlyDictionary<string, string?>>(
                notification.Arguments[5])["lotCompleted"]);
            Assert.Equal(scenario.ManagerId, Assert.Single(
                Assert.IsAssignableFrom<IReadOnlyCollection<Guid>>(notification.Arguments[7])));
            Assert.Equal(CrabLotStatuses.Completed, await completedDb.Set<CrabLot>().AsNoTracking()
                .Where(x => x.Id == scenario.LotId).Select(x => x.Status).SingleAsync(ct));
            Assert.Equal(2, await completedDb.Set<CrabLotStockingAssignment>().CountAsync(
                x => x.CrabLotId == scenario.LotId && x.Status == CrabLotStockingAssignmentStatus.Completed, ct));
            Assert.False(await completedDb.Set<CrabLotStockingSummary>()
                .AnyAsync(summary => summary.CrabLotId == scenario.LotId, ct));

            var close = new FarmLotService(new UnitOfWork(completedDb),
                Mock.Of<IPublicImageStorage>(), CreateCurrentUser(scenario.ManagerId).Object);
            Assert.True((await close.CloseLotAsync(scenario.LotId,
                new CloseCrabLotRequest("Tiếp tục theo dõi cua còn sống"), ct)).Success);
            var closed = await completedDb.Set<CrabLot>().AsNoTracking()
                .SingleAsync(lot => lot.Id == scenario.LotId, ct);
            Assert.NotNull(closed.ClosedAt);
            Assert.Equal(3 + adjustedTarget, closed.RegisteredCountAtClose);
            return;
        }
        async Task<bool> RegisterB()
        {
            try { await Register(scenario.StaffBId, b.Assignment.Id, scenario.AreaBBoxIds.Take(3).ToArray()); return true; }
            catch (AppException) { return false; }
            catch (DbUpdateConcurrencyException) { return false; }
        }
        var concurrent = await Task.WhenAll(RegisterB(), RegisterB());
        Assert.Single(concurrent.Where(x => x));
        await using var summaryDb = CreateContext();
        var draft = await LegacyStockingSummaryFixture.SeedDraftAsync(
            summaryDb, scenario.LotId, scenario.StaffAId, ct);
        Assert.Equal(6, draft.RegisteredCount);
        var submitted = await LegacyStockingSummaryFixture.SeedSubmittedAsync(summaryDb, draft.Id, ct);
        await using var reviewDb = CreateContext();
        var approved = await CreateStockingService(reviewDb, scenario.ManagerId)
            .ApproveStockingSummaryAsync(scenario.LotId, draft.Id,
                new ApproveCrabLotStockingSummaryRequest {
                    ExpectedLotVersion = submitted.LotConcurrencyVersion,
                    ExpectedAssignmentVersion = submitted.AssignmentConcurrencyVersion,
                    ExpectedSummaryVersion = submitted.SummaryConcurrencyVersion
                }, ct);
        Assert.True(approved.Success);
        await using var finalDb = CreateContext();
        var crabs = await finalDb.Set<Crab>().AsNoTracking().Where(c => c.CrabLotId == scenario.LotId).ToListAsync(ct);
        Assert.Equal(6, crabs.Count(c => c.BoxId.HasValue));
        Assert.Equal(3, crabs.Count(c => c.InitialStockingAssignmentId == a.Assignment.Id));
        Assert.Equal(3, crabs.Count(c => c.InitialStockingAssignmentId == b.Assignment.Id));
    }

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
    // Occupy all execution-area boxes.
    // ========================================

    await using (var db = CreateContext())
    {
        var boxes =
            await db.Set<Box>()
                .Where(
                    item =>
                        scenario.AreaABoxIds.Contains(item.Id))
                .ToListAsync(ct);
        foreach (var box in boxes)
        {
            box.Status = "Occupied";
            box.IsOccupied = true;
        }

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
            "ít nhất một hộp trống",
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
        var boxes =
            await db.Set<Box>()
                .Where(
                    item =>
                        scenario.AreaABoxIds.Contains(item.Id))
                .ToListAsync(ct);
        foreach (var box in boxes)
        {
            box.Status = "Empty";
            box.IsOccupied = false;
        }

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
                    winner.FarmingAreaId,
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
            "UX_CrabLotStockingAssignments_Lot_Area",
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
            CrabLotStatuses.PendingStocking,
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
            CrabLotStatuses.PendingStocking;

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

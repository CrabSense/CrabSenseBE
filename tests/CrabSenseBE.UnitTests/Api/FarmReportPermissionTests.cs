using System.Text;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using CrabSenseBE.UnitTests;
using static CrabSenseBE.UnitTests.AuthorizationFixtureExtensions;

namespace CrabSenseBE.UnitTests.Api;

/// <summary>Bước 5 — cài đặt trại, dashboard và báo cáo theo khu được phân công.</summary>
public sealed class FarmReportPermissionTests : IAsyncLifetime
{
    private static readonly Guid AreaA = Guid.Parse("aaaaaaa5-0000-0000-0000-00000000000a");
    private static readonly Guid AreaB = Guid.Parse("bbbbbbb5-0000-0000-0000-00000000000b");
    private static readonly Guid RowA = Guid.Parse("aaaaaaa5-0000-0000-0000-0000000000a1");
    private static readonly Guid RowB = Guid.Parse("bbbbbbb5-0000-0000-0000-0000000000b1");
    private static readonly Guid BoxA = Guid.Parse("aaaaaaa5-0000-0000-0000-0000000000a2");
    private static readonly Guid BoxB = Guid.Parse("bbbbbbb5-0000-0000-0000-0000000000b2");
    private static readonly Guid AdminA = Guid.Parse("aaaaaaa5-0000-0000-0000-0000000000f1");
    private static readonly Guid ManagerA = Guid.Parse("ccccccc5-0000-0000-0000-0000000000f3");
    private static readonly Guid StaffA = Guid.Parse("ddddddd5-0000-0000-0000-0000000000f4");
    private static readonly Guid SystemId = Guid.Parse("eeeeeee5-0000-0000-0000-0000000000f5");
    private static readonly Guid LotA = Guid.Parse("aaaaaaa5-0000-0000-0000-0000000000c1");
    private static readonly Guid LotB = Guid.Parse("bbbbbbb5-0000-0000-0000-0000000000c2");
    private static readonly Guid LotC = Guid.Parse("ccccccc5-0000-0000-0000-0000000000c3");

    private readonly Mock<IUnitOfWork> _store = new();
    private PermissionApiFactory _api = null!;

    public Task InitializeAsync()
    {
        var admin = new AppUser { Id = AdminA, Role = UserRole.FarmAdministrator, IsActive = true, Username = "fa-a" };
        var manager = new AppUser { Id = ManagerA, Role = UserRole.FarmManager, IsActive = true, Username = "fm-a" };
        var staff = new AppUser { Id = StaffA, Role = UserRole.FarmStaff, IsActive = true, Username = "fs-a" };
        var system = new AppUser { Id = SystemId, Role = UserRole.SystemAdministrator, IsActive = true, Username = "sa" };
        manager.OwningFarmAdministratorId = AdminA;
        staff.OwningFarmAdministratorId = AdminA;
        var users = new Dictionary<Guid, AppUser>
        {
            [AdminA] = admin, [ManagerA] = manager, [StaffA] = staff, [SystemId] = system
        };
        var areaA = new FarmingArea
        {
            Id = AreaA, Code = "AREA-A01", Name = "Khu A", IsActive = true, Status = FarmStatus.Active,
            Administrators = { admin }
        };
        var areaB = new FarmingArea
        {
            Id = AreaB, Code = "AREA-B01", Name = "Khu B", IsActive = true, Status = FarmStatus.Active
        };
        var rows = new[]
        {
            new FarmingRow { Id = RowA, FarmingAreaId = AreaA, Code = "DAY-A", Name = "Dãy A", IsActive = true },
            new FarmingRow { Id = RowB, FarmingAreaId = AreaB, Code = "DAY-B", Name = "Dãy B", IsActive = true }
        };
        var boxes = new[]
        {
            new Box { Id = BoxA, FarmingRowId = RowA, Code = "BOX-A", Status = "active", IsOccupied = true },
            new Box { Id = BoxB, FarmingRowId = RowB, Code = "BOX-B", Status = "active", IsOccupied = true }
        };
        var ended = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        var closedAt = new DateTime(2026, 10, 25, 0, 0, 0, DateTimeKind.Utc);
        var lots = new[]
        {
            new CrabLot
            {
                Id = LotA, LotCode = "LOT-A", Name = "Lô A", ImportDate = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
                Quantity = 2, Status = "Completed", StockedAt = new DateTime(2026, 9, 2, 0, 0, 0, DateTimeKind.Utc),
                ClosedAt = closedAt, UpdatedAt = ended
            },
            new CrabLot
            {
                Id = LotB, LotCode = "LOT-B", Name = "Lô B", ImportDate = new DateTime(2026, 9, 2, 0, 0, 0, DateTimeKind.Utc),
                Quantity = 1, Status = "Completed", UpdatedAt = ended
            },
            new CrabLot
            {
                Id = LotC, LotCode = "LOT-C", Name = "Lô C", ImportDate = new DateTime(2026, 9, 3, 0, 0, 0, DateTimeKind.Utc),
                Quantity = 2, Status = "Completed", StockedAt = ended, UpdatedAt = ended
            }
        };
        var lateCrabA = new Crab
        {
            Id = Guid.NewGuid(), CrabLotId = LotC, Code = "CRAB-C1",
            StockedAt = ended, Status = CrabStatus.Harvested
        };
        var lateCrabB = new Crab
        {
            Id = Guid.NewGuid(), CrabLotId = LotC, Code = "CRAB-C2",
            StockedAt = ended, Status = CrabStatus.Harvested
        };
        var lateCrabC = new Crab
        {
            Id = Guid.NewGuid(), CrabLotId = LotC, Code = "CRAB-C3",
            StockedAt = ended, Status = CrabStatus.Harvested
        };
        var baselineCrab = new Crab
        {
            Id = Guid.NewGuid(), CrabLotId = LotA, Code = "CRAB-A0",
            StockedAt = new DateTime(2026, 9, 2, 0, 0, 0, DateTimeKind.Utc),
            Status = CrabStatus.Alive
        };
        var crabs = new[]
        {
            new Crab { Id = Guid.NewGuid(), CrabLotId = LotA, BoxId = BoxA, Code = "CRAB-A", StockedAt = ended, Status = CrabStatus.Alive },
            new Crab { Id = Guid.NewGuid(), CrabLotId = LotB, BoxId = BoxB, Code = "CRAB-B", StockedAt = ended, Status = CrabStatus.Alive, MoltedAt = ended },
            baselineCrab,
            lateCrabA,
            lateCrabB,
            lateCrabC
        };
        var lateEventAt = new DateTime(2026, 11, 10, 0, 0, 0, DateTimeKind.Utc);
        var crabStatusHistories = new[]
        {
            new CrabStatusHistory
            {
                CrabId = lateCrabA.Id, OldStatus = CrabStatus.Alive,
                NewStatus = CrabStatus.Harvested, ChangedAt = lateEventAt
            },
            new CrabStatusHistory
            {
                CrabId = lateCrabB.Id, OldStatus = CrabStatus.Alive,
                NewStatus = CrabStatus.Harvested, ChangedAt = lateEventAt
            },
            new CrabStatusHistory
            {
                CrabId = lateCrabC.Id, OldStatus = CrabStatus.Alive,
                NewStatus = CrabStatus.Harvested, ChangedAt = lateEventAt
            }
        };
        var harvestHistories = new[]
        {
            new CrabHarvestHistory { CrabId = lateCrabA.Id, HarvestedAt = lateEventAt, WeightGram = 220m },
            new CrabHarvestHistory { CrabId = lateCrabB.Id, HarvestedAt = lateEventAt, WeightGram = 190m },
            new CrabHarvestHistory { CrabId = lateCrabC.Id, HarvestedAt = lateEventAt, WeightGram = 190m }
        };
        var moltingRecords = Array.Empty<MoltingRecord>();
        var vouchers = new[]
        {
            new HarvestVoucher
            {
                Id = Guid.NewGuid(), VoucherCode = "HV-A", Status = HarvestStatus.Completed,
                FarmingAreaId = AreaA, HarvestDate = ended, TotalQuantity = 4, TotalWeightKg = 0.6m, CreatedBy = AdminA
            },
            new HarvestVoucher
            {
                Id = Guid.NewGuid(), VoucherCode = "HV-B", Status = HarvestStatus.Completed,
                FarmingAreaId = AreaB, HarvestDate = ended, TotalQuantity = 9, TotalWeightKg = 5, CreatedBy = AdminA
            }
        };
        var settings = new List<FarmSettings>();

        var uow = _store;
        var lotRepo = new Mock<IRepository<CrabLot>>();
        lotRepo.Setup(repo => repo.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(lots);
        lotRepo.Setup(repo => repo.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<CrabLot, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                System.Linq.Expressions.Expression<Func<CrabLot, bool>> predicate,
                CancellationToken _) => lots.Where(predicate.Compile()).ToList());
        lotRepo.Setup(repo => repo.GetByIdAsync(
                It.IsAny<Guid>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) =>
                lots.FirstOrDefault(lot => lot.Id == id));

        uow.SetupAuthorizationGraph(
            users: users.Values,
            areas: new[] { areaA, areaB },
            managers: new[]
            {
                CreateManagerAssignment(
                    ManagerA,
                    AreaA,
                    AdminA)
            },
            staff: new[]
            {
                new FarmStaffAssignment
                {
                    Id = Guid.NewGuid(),
                    StaffUserId = StaffA,
                    ManagerUserId = ManagerA,
                    FarmingAreaId = AreaA,
                    AssignedByUserId = AdminA
                }
            });

        uow.Setup(u => u.FarmingRows).Returns(ListRepo(rows, queryable: true));
        uow.Setup(u => u.Boxes).Returns(ListRepo(boxes, queryable: true));
        uow.Setup(u => u.CrabLots).Returns(lotRepo.Object);
        uow.Setup(u => u.CrabLotAreas).Returns(ListRepo(new[]
        {
            new CrabLotArea { CrabLotId = LotA, FarmingAreaId = AreaA },
            new CrabLotArea { CrabLotId = LotB, FarmingAreaId = AreaB },
            new CrabLotArea { CrabLotId = LotC, FarmingAreaId = AreaA }
        }));
        uow.Setup(u => u.Crabs).Returns(ListRepo(crabs, queryable: true));
        uow.Setup(u => u.CrabBoxAllocations).Returns(ListRepo(Array.Empty<CrabBoxAllocation>(), queryable: true));
        uow.Setup(u => u.CrabStatusHistories).Returns(ListRepo(crabStatusHistories, queryable: true));
        uow.Setup(u => u.CrabMortalityRecords).Returns(ListRepo(Array.Empty<CrabMortalityRecord>(), queryable: true));
        uow.Setup(u => u.CrabHarvestHistories).Returns(ListRepo(harvestHistories, queryable: true));
        uow.Setup(u => u.HarvestVouchers).Returns(ListRepo(vouchers, queryable: true));
        uow.Setup(u => u.DeviceConnectionEvents).Returns(ListRepo(Array.Empty<DeviceConnectionEvent>(), queryable: true));
        uow.Setup(u => u.FarmOperations).Returns(ListRepo(Array.Empty<FarmOperation>(), queryable: true));
        uow.Setup(u => u.HarvestLines).Returns(ListRepo(Array.Empty<HarvestLine>()));
        uow.Setup(u => u.HarvestApprovedLines).Returns(ListRepo(Array.Empty<HarvestApprovedLine>()));
        uow.Setup(u => u.MoltingRecords).Returns(ListRepo(moltingRecords, queryable: true));
        uow.Setup(u => u.WaterSystems).Returns(ListRepo(Array.Empty<WaterSystem>(), queryable: true));
        uow.Setup(u => u.Sensors).Returns(ListRepo(Array.Empty<Sensor>(), queryable: true));
        uow.Setup(u => u.Devices).Returns(ListRepo(Array.Empty<Device>(), queryable: true));
        uow.Setup(u => u.Alerts).Returns(ListRepo(Array.Empty<Alert>(), queryable: true));
        uow.Setup(u => u.AiDetections).Returns(ListRepo(Array.Empty<AiDetection>(), queryable: true));
        uow.Setup(u => u.FrozenLots).Returns(ListRepo(new[]
        {
            new FrozenLot
            {
                FarmingAreaId = AreaA, Status = FrozenLotStatus.Reserved,
                Quantity = 3, WeightKg = 1.5m, ExpiryDate = DateTime.UtcNow.AddDays(5)
            },
            new FrozenLot
            {
                FarmingAreaId = AreaA, Status = FrozenLotStatus.Available,
                Quantity = 2, WeightKg = 1m, ExpiryDate = DateTime.UtcNow.AddDays(-2)
            }
        }));
        var settingRepo = new Mock<IRepository<FarmSettings>>();
        settingRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => settings.ToList());
        settingRepo.Setup(r => r.FirstOrDefaultAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<FarmSettings, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<FarmSettings, bool>> predicate, CancellationToken _) =>
                settings.FirstOrDefault(predicate.Compile()));
        settingRepo.Setup(r => r.AddAsync(It.IsAny<FarmSettings>(), It.IsAny<CancellationToken>()))
            .Callback<FarmSettings, CancellationToken>((item, _) => settings.Add(item))
            .Returns(Task.CompletedTask);
        uow.Setup(u => u.FarmSettings).Returns(settingRepo.Object);
        uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        _api = PermissionApiFactory.Create(services =>
        {
            services.AddSingleton(uow.Object);
            services.AddScoped<IDashboardService, DashboardService>();
            services.AddScoped<ICrabLotComparisonReportService, CrabLotComparisonReportService>();
            services.AddScoped<IHarvestReportService, HarvestReportService>();
            services.AddScoped<IInventoryReportService, InventoryReportService>();
            services.AddScoped<ISurvivalRateReportService, SurvivalRateReportService>();
            services.AddScoped<IMoltingReportService, MoltingReportService>();
            services.AddScoped<IOperationalEfficiencyReportService, OperationalEfficiencyReportService>();
        });
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task Reports_dashboard_and_settings_follow_the_assigned_area()
    {
        var setting = "{\"key\":\"feed-times\",\"value\":\"2\",\"category\":\"general\"}";
        var harvest = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get, "/api/reports/harvest", null);
        var otherArea = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get, $"/api/reports/harvest?farmingAreaId={AreaB}", null);
        var lots = await Send(AppRoles.FarmManager, ManagerA, HttpMethod.Get, "/api/reports/crab-lots/compare", null);
        var staffReport = await Send(AppRoles.FarmStaff, StaffA, HttpMethod.Get, "/api/reports/harvest", null);
        var systemReport = await Send(AppRoles.SystemAdministrator, SystemId, HttpMethod.Get, "/api/reports/inventory", null);
        var saved = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Put, "/api/settings", setting);
        var managerSetting = await Send(AppRoles.FarmManager, ManagerA, HttpMethod.Put, "/api/settings", setting);
        var staffSetting = await Send(AppRoles.FarmStaff, StaffA, HttpMethod.Put, "/api/settings", setting);
        var overview = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get, "/api/dashboard/overview", null);
        var lotOverview = await Send(
            AppRoles.FarmAdministrator,
            AdminA,
            HttpMethod.Get,
            $"/api/dashboard/overview?crabLotId={LotA}",
            null);
        var foreignLotOverview = await Send(
            AppRoles.FarmAdministrator,
            AdminA,
            HttpMethod.Get,
            $"/api/dashboard/overview?crabLotId={LotB}",
            null);
        var periodOverview = await Send(
            AppRoles.FarmAdministrator,
            AdminA,
            HttpMethod.Get,
            "/api/dashboard/overview?periodStartUtc=2026-10-01T00:00:00Z&periodEndUtc=2026-12-01T00:00:00Z",
            null);
        const string reportFilters = "fromDate=2026-10-01&toDate=2026-12-01";
        var kpiHarvest = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get,
            $"/api/reports/harvest?farmingAreaId={AreaA}&crabLotId={LotC}&{reportFilters}", null);
        var kpiSurvival = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get,
            $"/api/reports/survival-rate?areaId={AreaA}&crabLotId={LotC}&{reportFilters}", null);
        var kpiMolting = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get,
            $"/api/reports/molting?areaId={AreaA}&crabLotId={LotC}&{reportFilters}", null);
        var kpiEfficiency = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get,
            $"/api/reports/operational-efficiency?farmingAreaId={AreaA}&crabLotId={LotC}&{reportFilters}", null);

        var harvestBody = await harvest.Content.ReadAsStringAsync();
        var lotBody = await lots.Content.ReadAsStringAsync();
        var overviewBody = await overview.Content.ReadAsStringAsync();
        var lotOverviewBody = await lotOverview.Content.ReadAsStringAsync();
        var periodOverviewBody = await periodOverview.Content.ReadAsStringAsync();
        var failures = new List<string>();
        Expect(failures, "FA xem báo cáo khu mình", 200, (int)harvest.StatusCode, harvestBody);
        Expect(failures, "FA xem báo cáo khu khác", 403, (int)otherArea.StatusCode, await otherArea.Content.ReadAsStringAsync());
        Expect(failures, "FM xem báo cáo lô", 200, (int)lots.StatusCode, lotBody);
        Expect(failures, "FS xem báo cáo quản lý", 403, (int)staffReport.StatusCode, await staffReport.Content.ReadAsStringAsync());
        Expect(failures, "SA xem báo cáo nghiệp vụ", 403, (int)systemReport.StatusCode, await systemReport.Content.ReadAsStringAsync());
        Expect(failures, "FA sửa cài đặt trại", 200, (int)saved.StatusCode, await saved.Content.ReadAsStringAsync());
        Expect(failures, "FM sửa cài đặt trại", 403, (int)managerSetting.StatusCode, await managerSetting.Content.ReadAsStringAsync());
        Expect(failures, "FS sửa cài đặt trại", 403, (int)staffSetting.StatusCode, await staffSetting.Content.ReadAsStringAsync());
        Expect(failures, "FA xem dashboard", 200, (int)overview.StatusCode, overviewBody);
        Expect(failures, "FA lọc KPI theo lô trong khu", 200, (int)lotOverview.StatusCode, lotOverviewBody);
        Expect(failures, "FA không lọc KPI theo lô khu khác", 404,
            (int)foreignLotOverview.StatusCode,
            await foreignLotOverview.Content.ReadAsStringAsync());
        Expect(failures, "FA lọc KPI theo kỳ", 200,
            (int)periodOverview.StatusCode,
            periodOverviewBody);
        Expect(failures, "Thu hoạch dùng cùng lọc khu/lô/kỳ", 200,
            (int)kpiHarvest.StatusCode, await kpiHarvest.Content.ReadAsStringAsync());
        Expect(failures, "Tỷ lệ sống dùng cùng lọc khu/lô/kỳ", 200,
            (int)kpiSurvival.StatusCode, await kpiSurvival.Content.ReadAsStringAsync());
        Expect(failures, "Lột dùng cùng lọc khu/lô/kỳ", 200,
            (int)kpiMolting.StatusCode, await kpiMolting.Content.ReadAsStringAsync());
        Expect(failures, "Hiệu quả dùng cùng lọc khu/lô/kỳ", 200,
            (int)kpiEfficiency.StatusCode, await kpiEfficiency.Content.ReadAsStringAsync());

        using (var harvestJson = System.Text.Json.JsonDocument.Parse(
                   await kpiHarvest.Content.ReadAsStringAsync()))
        {
            var data = harvestJson.RootElement;
            if (data.GetProperty("totalQuantity").GetInt32() != 3
                || data.GetProperty("totalWeightKg").GetDecimal() != 0.6m)
                failures.Add("Báo cáo thu hoạch phải khớp 3 cua / 0,6 kg của cohort KPI.");
        }
        using (var survivalJson = System.Text.Json.JsonDocument.Parse(
                   await kpiSurvival.Content.ReadAsStringAsync()))
        {
            var data = survivalJson.RootElement.GetProperty("data");
            if (data.GetProperty("totalCrabs").GetInt32() != 3
                || data.GetProperty("harvestedCrabs").GetInt32() != 3
                || data.GetProperty("harvestRate").GetDecimal() != 100m)
                failures.Add("Báo cáo sống phải dùng cùng cohort và tỷ lệ thu hoạch KPI.");
        }
        using (var moltingJson = System.Text.Json.JsonDocument.Parse(
                   await kpiMolting.Content.ReadAsStringAsync()))
        {
            var data = moltingJson.RootElement.GetProperty("data");
            if (data.GetProperty("totalCrabs").GetInt32() != 3
                || data.GetProperty("moltedCrabs").GetInt32() != 0
                || data.GetProperty("moltingRate").GetDecimal() != 0m)
                failures.Add("Báo cáo lột phải chỉ tính sự kiện thành công trong cùng cohort.");
        }
        using (var efficiencyJson = System.Text.Json.JsonDocument.Parse(
                   await kpiEfficiency.Content.ReadAsStringAsync()))
        {
            var data = efficiencyJson.RootElement.GetProperty("data");
            if (data.GetProperty("totalCrabs").GetInt32() != 3
                || data.GetProperty("harvestedCrabs").GetInt32() != 3
                || data.GetProperty("harvestRate").GetDecimal() != 100m)
                failures.Add("Báo cáo hiệu quả phải khớp tỷ lệ thu hoạch KPI.");
        }

        if (overview.StatusCode == System.Net.HttpStatusCode.OK
            && lotOverview.StatusCode == System.Net.HttpStatusCode.OK)
        {
            using var areaKpiJson = System.Text.Json.JsonDocument.Parse(overviewBody);
            using var lotKpiJson = System.Text.Json.JsonDocument.Parse(lotOverviewBody);
            var areaSurvival = areaKpiJson.RootElement.GetProperty("data")
                .GetProperty("kpiSummary").GetProperty("survivalRate").GetDecimal();
            var lotSurvival = lotKpiJson.RootElement.GetProperty("data")
                .GetProperty("kpiSummary").GetProperty("survivalRate").GetDecimal();
            if (areaSurvival != 100m || lotSurvival != 100m)
                failures.Add($"KPI phải tách riêng theo lô. Khu: {areaSurvival}%, lô: {lotSurvival}%.");
        }
        if (periodOverview.StatusCode == System.Net.HttpStatusCode.OK)
        {
            using var periodKpiJson = System.Text.Json.JsonDocument.Parse(periodOverviewBody);
            var summary = periodKpiJson.RootElement.GetProperty("data")
                .GetProperty("kpiSummary");
            var rates = new[]
            {
                summary.GetProperty("survivalRate").GetDecimal(),
                summary.GetProperty("moltingRate").GetDecimal(),
                summary.GetProperty("harvestRate").GetDecimal(),
                summary.GetProperty("mortalityRate").GetDecimal()
            };
            if (rates.Any(rate => rate > 100m)
                || rates[0] != 100m
                || rates[1] != 0m
                || rates[2] != 60m
                || rates[3] != 0m)
            {
                failures.Add(
                    $"KPI kỳ phải tính cua sống đầu kỳ và cua mới thả trong kỳ; nhận được các tỷ lệ: {string.Join(", ", rates)}.");
            }
            if (summary.GetProperty("totalHarvestWeightKg").GetDecimal() != 0.6m)
            {
                failures.Add(
                    "Khối lượng thu hoạch phải khớp ba cua mới thả rồi thu hoạch trong kỳ (0,6 kg).");
            }
        }

        if (!harvestBody.Contains("\"totalQuantity\":3", StringComparison.Ordinal)
            || harvestBody.Contains("\"totalQuantity\":9", StringComparison.Ordinal)
            || harvestBody.Contains("\"totalQuantity\":13", StringComparison.Ordinal))
            failures.Add($"Báo cáo thu hoạch phải chỉ tính khu A. {harvestBody}");
        if (!lotBody.Contains("LOT-A", StringComparison.Ordinal)
            || lotBody.Contains("LOT-B", StringComparison.Ordinal)
            || !lotBody.Contains("unmoltedCount", StringComparison.OrdinalIgnoreCase)
            || !lotBody.Contains("2026-10-25", StringComparison.Ordinal)
            || lotBody.Contains("\"endedAt\":\"2026-11-01", StringComparison.Ordinal))
            failures.Add($"Báo cáo lô phải có lô A, ngày kết thúc và cua chưa lột, không có lô B. {lotBody}");
        if (!overviewBody.Contains("\"totalBoxes\":1", StringComparison.Ordinal))
            failures.Add($"Dashboard phải chỉ đếm hộp khu A. {overviewBody}");

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public async Task Dashboard_details_limit_rows_to_the_assigned_area_and_require_farm_admin()
    {
        const string path = "/api/dashboard/cards/boxes";
        using var allowed = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get, path, null);
        using var outside = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get,
            $"{path}?farmingAreaId={AreaB}", null);
        using var manager = await Send(AppRoles.FarmManager, ManagerA, HttpMethod.Get,
            $"{path}?farmingAreaId={AreaA}", null);
        using var invalid = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get,
            $"{path}?page=0", null);

        Assert.Equal(200, (int)allowed.StatusCode);
        Assert.Equal(403, (int)outside.StatusCode);
        Assert.Equal(403, (int)manager.StatusCode);
        Assert.Equal(400, (int)invalid.StatusCode);
        using var json = System.Text.Json.JsonDocument.Parse(await allowed.Content.ReadAsStringAsync());
        var only = Assert.Single(json.RootElement.GetProperty("data").GetProperty("items").EnumerateArray());
        Assert.Equal(AreaA, only.GetProperty("areaId").GetGuid());
        Assert.Equal(BoxA, only.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Dashboard_box_filters_bind_flat_query_parameters_and_validate_the_row_in_scope()
    {
        const string path = "/api/dashboard/cards/boxes";
        using var ok = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get,
            $"{path}?rowId={RowA}&search=box-a&pageSize=10&sort=desc&state=occupied", null);
        Assert.Equal(200, (int)ok.StatusCode);
        using var json = System.Text.Json.JsonDocument.Parse(await ok.Content.ReadAsStringAsync());
        var data = json.RootElement.GetProperty("data");
        Assert.Equal(10, data.GetProperty("pageSize").GetInt32());
        Assert.Equal(1, data.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, data.GetProperty("stateCounts").GetProperty("occupied").GetInt32());
        Assert.Equal(RowA, Assert.Single(data.GetProperty("rowOptions").EnumerateArray()).GetProperty("id").GetGuid());
        var box = Assert.Single(data.GetProperty("items").EnumerateArray());
        Assert.Equal(RowA, box.GetProperty("rowId").GetGuid());
        Assert.Equal("DAY-A", box.GetProperty("rowCode").GetString());
        foreach (var query in new[] { $"rowId={RowB}", "pageSize=1000", "state=online", "sort=invalid" })
        {
            using var invalid = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get, $"{path}?{query}", null);
            Assert.Equal(400, (int)invalid.StatusCode);
        }
    }

    [Fact]
    public async Task Production_trends_only_treats_request_cancellation_as_client_disconnect()
    {
        var dashboard = new Mock<IDashboardService>();
        dashboard.Setup(s => s.GetProductionTrendsAsync(null, "30d", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());
        var controller = new CrabSenseBE.Api.Controllers.DashboardController(dashboard.Object);
        var response = await controller.ProductionTrends(ct: new CancellationToken(canceled: true));
        Assert.Equal(499, Assert.IsType<Microsoft.AspNetCore.Mvc.StatusCodeResult>(response).StatusCode);
        await Assert.ThrowsAsync<OperationCanceledException>(() => controller.ProductionTrends());
    }

    [Fact]
    public async Task Dashboard_recent_activities_require_assigned_admin_and_valid_paging()
    {
        const string path = "/api/dashboard/recent-activities";
        using var ok = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get,
            $"{path}?farmingAreaId={AreaA}", null);
        Assert.Equal(200, (int)ok.StatusCode);
        using var json = System.Text.Json.JsonDocument.Parse(await ok.Content.ReadAsStringAsync());
        var data = json.RootElement.GetProperty("data");
        Assert.Equal(AreaA, data.GetProperty("farmingAreaId").GetGuid());
        Assert.Equal("all", data.GetProperty("category").GetString());
        Assert.InRange(data.GetProperty("items").GetArrayLength(), 0, 5);
        var eventId = Guid.NewGuid();
        foreach (var (role, user) in new[] { (AppRoles.FarmManager, ManagerA), (AppRoles.FarmStaff, StaffA),
                     (AppRoles.SystemAdministrator, SystemId) })
        {
            using var denied = await Send(role, user, HttpMethod.Get, path, null);
            Assert.Equal(403, (int)denied.StatusCode);
            using var detail = await Send(role, user, HttpMethod.Get, $"{path}/devices/{eventId}", null);
            Assert.Equal(403, (int)detail.StatusCode);
        }
        foreach (var (query, code) in new[] { ($"farmingAreaId={AreaB}", 403), ("limit=0", 400),
            ("range=yesterday", 400), ("search=" + new string('a', 81), 400),
            ("limit=51", 400), ("category=logs", 400), ("cursor=bad", 400) })
        {
            using var result = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get, $"{path}?{query}", null);
            Assert.Equal(code, (int)result.StatusCode);
        }
        foreach (var (suffix, code) in new[] { ($"devices/{eventId}?farmingAreaId={AreaB}", 403),
            ($"devices/{eventId}?farmingAreaId={AreaA}", 404), ($"all/{eventId}", 400), ($"care/{Guid.Empty}", 400) })
        {
            using var result = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get, $"{path}/{suffix}", null);
            Assert.Equal(code, (int)result.StatusCode);
        }
    }

    [Fact]
    public async Task Production_kpis_validate_area_lot_calendar_and_role()
    {
        const string path = "/api/dashboard/production-kpis";
        using var ok = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get,
            $"{path}?farmingAreaId={AreaA}&crabLotId={LotA}&periodStartUtc=2024-01-31T17:00:00Z&periodEndUtc=2024-02-29T17:00:00Z", null);
        Assert.Equal(200, (int)ok.StatusCode);
        using var json = System.Text.Json.JsonDocument.Parse(await ok.Content.ReadAsStringAsync());
        var data = json.RootElement.GetProperty("data");
        Assert.Equal("month", data.GetProperty("periodType").GetString());
        Assert.Equal(0, data.GetProperty("current").GetProperty("totalCrabs").GetInt32());
        Assert.Equal("2024-01-01", data.GetProperty("previous").GetProperty("fromDate").GetString());
        foreach (var (role, user) in new[] { (AppRoles.FarmManager, ManagerA), (AppRoles.FarmStaff, StaffA),
                     (AppRoles.SystemAdministrator, SystemId) })
        {
            using var denied = await Send(role, user, HttpMethod.Get, path, null);
            Assert.Equal(403, (int)denied.StatusCode);
        }
        foreach (var (query, code) in new[] { ($"farmingAreaId={AreaB}", 403), ($"crabLotId={LotB}", 404),
            ($"crabLotId={Guid.Empty}", 400), ("periodStartUtc=2024-01-01T00:00:00Z", 400),
            ("periodStartUtc=2024-01-01T00:00:00Z&periodEndUtc=2024-01-08T00:00:00Z", 400) })
        {
            using var result = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get, $"{path}?{query}", null);
            Assert.Equal(code, (int)result.StatusCode);
        }
        using var cards = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get,
            "/api/dashboard/overview?includeKpi=false", null);
        Assert.Equal(200, (int)cards.StatusCode);
        using var body = System.Text.Json.JsonDocument.Parse(await cards.Content.ReadAsStringAsync());
        Assert.False(body.RootElement.GetProperty("data").TryGetProperty("kpiSummary", out var value)
            && value.ValueKind != System.Text.Json.JsonValueKind.Null);
    }

    [Fact]
    public async Task Production_today_requires_farm_admin_and_rejects_other_areas_and_invalid_filters()
    {
        var path = $"/api/dashboard/production-today/details?category=harvest&farmingAreaId={AreaA}";
        foreach (var (role, user) in new[] { (AppRoles.FarmManager, ManagerA), (AppRoles.FarmStaff, StaffA),
            (AppRoles.SystemAdministrator, SystemId) })
        {
            using var denied = await Send(role, user, HttpMethod.Get, path, null);
            Assert.Equal(403, (int)denied.StatusCode);
        }
        foreach (var (url, status) in new[] { (path, 200), (path.Replace(AreaA.ToString(), AreaB.ToString()), 403),
            (path + "&pageSize=51", 400), (path + "&cause=Unknown", 400), (path + "&source=manual", 400),
            (path + "&status=unharvested", 400), (path.Replace("harvest", "devices"), 400) })
        {
            using var response = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get, url, null);
            Assert.Equal(status, (int)response.StatusCode);
        }
    }

    [Fact]
    public async Task Production_kpis_drawer_requires_admin_and_matching_area_lot_and_window()
    {
        var path = $"/api/dashboard/production-kpis/details?metric=survivalRate&farmingAreaId={AreaA}";
        using var ok = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get, $"{path}&crabLotId={LotA}", null);
        Assert.Equal(200, (int)ok.StatusCode);
        using var doc = System.Text.Json.JsonDocument.Parse(await ok.Content.ReadAsStringAsync());
        var data = doc.RootElement.GetProperty("data");
        Assert.Equal($"area:{AreaA:D}", data.GetProperty("scopeVersion").GetString());
        Assert.Equal("survivalRate", data.GetProperty("filter").GetProperty("metric").GetString());
        foreach (var (role, user) in new[] { (AppRoles.FarmManager, ManagerA), (AppRoles.FarmStaff, StaffA),
            (AppRoles.SystemAdministrator, SystemId) })
        {
            using var denied = await Send(role, user, HttpMethod.Get, path, null);
            Assert.Equal(403, (int)denied.StatusCode);
        }
        foreach (var (query, code) in new[] { (path.Replace(AreaA.ToString(), AreaB.ToString()), 403),
            ($"{path}&crabLotId={LotB}", 404), (path.Replace("survivalRate", "unknown"), 400),
            (path + "&pageSize=51", 400), (path + "&status=review", 400), (path + "&period=previous", 400),
            (path + "&periodStartUtc=2024-01-01T00:00:00Z", 400) })
        {
            using var response = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get, query, null);
            Assert.Equal(code, (int)response.StatusCode);
        }
    }

    [Fact]
    public async Task Production_trends_details_require_admin_scope_and_valid_bucket()
    {
        const string path = "/api/dashboard/production-trends/details";
        using var ok = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get,
            $"{path}?farmingAreaId={AreaA}&category=harvest&range=7d", null);
        Assert.Equal(200, (int)ok.StatusCode);
        using var json = System.Text.Json.JsonDocument.Parse(await ok.Content.ReadAsStringAsync());
        var data = json.RootElement.GetProperty("data");
        Assert.Equal($"area:{AreaA:D}", data.GetProperty("scopeVersion").GetString());
        Assert.Equal("harvest", data.GetProperty("filter").GetProperty("category").GetString());
        foreach (var (role, user) in new[] { (AppRoles.FarmManager, ManagerA), (AppRoles.FarmStaff, StaffA),
                     (AppRoles.SystemAdministrator, SystemId) })
        {
            using var denied = await Send(role, user, HttpMethod.Get, path, null);
            Assert.Equal(403, (int)denied.StatusCode);
        }
        using var outside = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get,
            $"{path}?farmingAreaId={AreaB}", null);
        Assert.Equal(403, (int)outside.StatusCode);
        foreach (var param in new[] { "page=0", "pageSize=51", "category=logs", "range=all",
            "date=1999-01-01", "date=2999-01-01", "date=bad", "search=" + new string('x', 81),
            $"range=12m&date={DateTime.UtcNow.AddMonths(-1):yyyy-MM}-02" })
        {
            using var invalid = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get, $"{path}?{param}", null);
            Assert.Equal(400, (int)invalid.StatusCode);
        }
    }

    [Fact]
    public async Task Production_trends_enforce_area_admin_role_supported_ranges_and_zero_days()
    {
        const string path = "/api/dashboard/production-trends";
        using var all = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get, path, null);
        Assert.Equal(200, (int)all.StatusCode);
        using var json = System.Text.Json.JsonDocument.Parse(await all.Content.ReadAsStringAsync());
        var data = json.RootElement.GetProperty("data");
        Assert.Equal("30d", data.GetProperty("range").GetString());
        Assert.Equal("Asia/Ho_Chi_Minh", data.GetProperty("timeZone").GetString());
        Assert.Equal(30, data.GetProperty("points").GetArrayLength());
        using var scoped = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get,
            $"{path}?farmingAreaId={AreaA}&range=7d", null);
        Assert.Equal(200, (int)scoped.StatusCode);
        using var page = System.Text.Json.JsonDocument.Parse(await scoped.Content.ReadAsStringAsync());
        var week = page.RootElement.GetProperty("data");
        Assert.Equal(AreaA, week.GetProperty("farmingAreaId").GetGuid());
        Assert.Equal(7, week.GetProperty("points").GetArrayLength());
        foreach (var (role, user) in new[] { (AppRoles.FarmManager, ManagerA), (AppRoles.FarmStaff, StaffA),
                     (AppRoles.SystemAdministrator, SystemId) })
        {
            using var denied = await Send(role, user, HttpMethod.Get, path, null);
            Assert.Equal(403, (int)denied.StatusCode);
        }
        using var outside = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get,
            $"{path}?farmingAreaId={AreaB}", null);
        Assert.Equal(403, (int)outside.StatusCode);
        using var invalid = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get, path + "?range=1y", null);
        Assert.Equal(400, (int)invalid.StatusCode);
    }

    [Fact]
    public async Task Dashboard_area_status_restricts_both_levels_to_the_assigned_administrator()
    {
        const string path = "/api/dashboard/area-status";
        using var all = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get, path, null);
        using var rows = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get, $"{path}?farmingAreaId={AreaA}", null);
        Assert.Equal(200, (int)all.StatusCode);
        Assert.Equal(200, (int)rows.StatusCode);
        using var areasJson = System.Text.Json.JsonDocument.Parse(await all.Content.ReadAsStringAsync());
        using var rowsJson = System.Text.Json.JsonDocument.Parse(await rows.Content.ReadAsStringAsync());
        var area = Assert.Single(areasJson.RootElement.GetProperty("data").GetProperty("items").EnumerateArray());
        var row = Assert.Single(rowsJson.RootElement.GetProperty("data").GetProperty("items").EnumerateArray());
        Assert.Equal(AreaA, area.GetProperty("areaId").GetGuid());
        Assert.Equal(RowA, row.GetProperty("rowId").GetGuid());
        Assert.Equal(1, row.GetProperty("totalBoxes").GetInt32());
        Assert.Equal(1, area.GetProperty("livingCrabs").GetInt32());
        foreach (var (role, user) in new[] { (AppRoles.FarmManager, ManagerA), (AppRoles.FarmStaff, StaffA),
                     (AppRoles.SystemAdministrator, SystemId) })
        {
            using var denied = await Send(role, user, HttpMethod.Get, path, null);
            Assert.Equal(403, (int)denied.StatusCode);
        }
        using var outside = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get,
            $"{path}?farmingAreaId={AreaB}", null);
        Assert.Equal(403, (int)outside.StatusCode);
        foreach (var query in new[] { "pageSize=101", "page=0", "pageSize=0", $"farmingAreaId={Guid.Empty}" })
        {
            using var invalid = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get, $"{path}?{query}", null);
            Assert.Equal(400, (int)invalid.StatusCode);
        }
    }

    [Fact]
    public async Task Dashboard_molting_reviews_only_allow_assigned_administrators_and_valid_pages()
    {
        const string path = "/api/dashboard/molting-reviews";
        using var allowed = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get, path, null);
        using var outside = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get,
            $"{path}?farmingAreaId={AreaB}", null);
        using var manager = await Send(AppRoles.FarmManager, ManagerA, HttpMethod.Get, path, null);
        using var invalid = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get, $"{path}?pageSize=0", null);
        Assert.Equal(200, (int)allowed.StatusCode);
        Assert.Equal(403, (int)outside.StatusCode);
        Assert.Equal(403, (int)manager.StatusCode);
        Assert.Equal(400, (int)invalid.StatusCode);
        using var json = System.Text.Json.JsonDocument.Parse(await allowed.Content.ReadAsStringAsync());
        var data = json.RootElement.GetProperty("data");
        Assert.Equal(0, data.GetProperty("pendingCount").GetInt32());
        Assert.False(data.GetProperty("hasDetectionData").GetBoolean());
        Assert.Empty(data.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Dashboard_and_inventory_exclude_overdue_lots_before_worker()
    {
        using var overview = await Send(AppRoles.FarmAdministrator, AdminA,
            HttpMethod.Get, $"/api/dashboard/overview?farmingAreaId={AreaA}", null);
        using var inventory = await Send(AppRoles.FarmAdministrator, AdminA,
            HttpMethod.Get, $"/api/reports/inventory?farmingAreaId={AreaA}", null);

        Assert.Equal(200, (int)overview.StatusCode);
        Assert.Equal(200, (int)inventory.StatusCode);
        using var overviewJson = System.Text.Json.JsonDocument.Parse(
            await overview.Content.ReadAsStringAsync());
        using var inventoryJson = System.Text.Json.JsonDocument.Parse(
            await inventory.Content.ReadAsStringAsync());
        var kpi = overviewJson.RootElement.GetProperty("data").GetProperty("kpiSummary");
        var report = inventoryJson.RootElement.GetProperty("data");
        Assert.Equal(1.5m, kpi.GetProperty("frozenInventoryWeightKg").GetDecimal());
        Assert.Equal(1.5m, report.GetProperty("totalInventoryWeightKg").GetDecimal());
        Assert.Equal(1, report.GetProperty("expiredLots").GetInt32());
    }

    [Fact]
    public async Task Efficiency_enforces_requested_area_and_returns_scope_marker()
    {
        const string dates = "&fromDate=2026-11-01&toDate=2026-11-01";
        var allowed = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get,
            $"/api/reports/operational-efficiency?farmingAreaId={AreaA}{dates}", null);
        var denied = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get,
            $"/api/reports/operational-efficiency?farmingAreaId={AreaB}{dates}", null);
        var body = await allowed.Content.ReadAsStringAsync();
        Assert.Equal(200, (int)allowed.StatusCode);
        Assert.Equal(403, (int)denied.StatusCode);
        using var json = System.Text.Json.JsonDocument.Parse(body);
        var data = json.RootElement.GetProperty("data");
        Assert.Equal(5, data.GetProperty("totalCrabs").GetInt32());
        Assert.Equal(5, data.GetProperty("aliveCrabs").GetInt32());
        Assert.Equal(100m, data.GetProperty("survivalRate").GetDecimal());
        Assert.Equal(0m, data.GetProperty("harvestRate").GetDecimal());
        Assert.Equal(AreaA, data.GetProperty("farmingAreaId").GetGuid());
        Assert.Equal("dashboard-kpi-event-cohort-v1", data.GetProperty("cohortBasis").GetString());
    }

    private static IRepository<T> ListRepo<T>(IEnumerable<T> items, bool queryable = false) where T : class
    {
        var list = items.ToList();
        var repo = new Mock<IRepository<T>>();
        if (queryable)
            repo.Setup(r => r.Query()).Returns(() => list.AsQueryable());
        repo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(list);
        repo.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<T, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                System.Linq.Expressions.Expression<Func<T, bool>> predicate,
                CancellationToken _) => list.Where(predicate.Compile()).ToList());
        return repo.Object;
    }

    [Fact]
    public async Task Dashboard_PartialResult_IsOptIn_AndNeverCountsATimeoutAsZero()
    {
        _store.Setup(u => u.CrabMortalityRecords).Throws(new TimeoutException());
        const string url = "/api/dashboard/overview?includeKpi=false";
        using var response = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get, url + "&allowPartial=true", null);
        response.EnsureSuccessStatusCode();
        using var payload = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var data = payload.RootElement.GetProperty("data");
        Assert.Equal("partial", data.GetProperty("dataStatus").GetString());
        Assert.Equal("mortality", Assert.Single(data.GetProperty("unavailableSections").EnumerateArray()).GetString());
        Assert.True(!data.TryGetProperty("deathsToday", out var count) || count.ValueKind == System.Text.Json.JsonValueKind.Null);
        Assert.Equal(1, data.GetProperty("totalBoxes").GetInt32());
        Assert.Equal(0, data.GetProperty("availableBoxes").GetInt32());

        using var legacy = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get, url, null);
        Assert.False(legacy.IsSuccessStatusCode);
        using var forbidden = await Send(AppRoles.FarmAdministrator, AdminA, HttpMethod.Get,
            url + $"&allowPartial=true&farmingAreaId={AreaB}", null);
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    private Task<HttpResponseMessage> Send(string role, Guid userId, HttpMethod method, string path, string? json)
    {
        HttpContent? content = json is null ? null : new StringContent(json, Encoding.UTF8, "application/json");
        return _api.SendAsync(role, userId, method, path, content);
    }

    private static void Expect(List<string> failures, string name, int expected, int actual, string body)
    {
        var ok = expected == 200 ? actual is 200 or 201 : actual == expected;
        if (!ok)
            failures.Add($"{name}: mong đợi {expected}, nhận {actual}. {body}");
    }
}

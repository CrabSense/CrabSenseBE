using CrabSenseBE.Application;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Linq.Expressions;
using Moq;
using CrabSenseBE.UnitTests;
using static CrabSenseBE.UnitTests.AuthorizationFixtureExtensions;

namespace CrabSenseBE.UnitTests.Application;

public sealed class FarmAreaScopeTests
{


private sealed class StaffReassignmentScopeFixture
{
    public Guid OldAreaId { get; } = Guid.NewGuid();

    public Guid NewAreaId { get; } = Guid.NewGuid();

    public Guid OldManagerId { get; } = Guid.NewGuid();

    public Guid NewManagerId { get; } = Guid.NewGuid();

    public Guid AdministratorId { get; } = Guid.NewGuid();

    public AppUser Staff { get; }

    public FarmStaffAssignment Assignment { get; }

    public FarmingRow OldRow { get; }

    public FarmingRow NewRow { get; }

    public Box OldBox { get; }

    public Box NewBox { get; }

    public Mock<IUnitOfWork> UnitOfWork { get; } = new();

    public Mock<ICurrentUserService> CurrentUser { get; } = new();

    public Mock<IRepository<FarmStaffAssignment>>
        Assignments { get; } = new();

    public bool HasAssignment { get; set; } = true;

    public StaffReassignmentScopeFixture()
    {
        Staff = new AppUser
        {
            Id = Guid.NewGuid(),
            Username = "reassignment_staff",
            Role = UserRole.FarmStaff,
            IsActive = true,
            OwningFarmAdministratorId = AdministratorId,
            TokenVersion = 5,
            RefreshTokenVersion = 7
        };

        Assignment = new FarmStaffAssignment
        {
            StaffUserId = Staff.Id,
            ManagerUserId = OldManagerId,
            FarmingAreaId = OldAreaId,
            AssignedByUserId = AdministratorId
        };

        OldRow = new FarmingRow
        {
            Id = Guid.NewGuid(),
            FarmingAreaId = OldAreaId
        };

        NewRow = new FarmingRow
        {
            Id = Guid.NewGuid(),
            FarmingAreaId = NewAreaId
        };

        OldBox = new Box
        {
            Id = Guid.NewGuid(),
            FarmingRowId = OldRow.Id
        };

        NewBox = new Box
        {
            Id = Guid.NewGuid(),
            FarmingRowId = NewRow.Id
        };

        CurrentUser
            .SetupGet(service => service.IsAuthenticated)
            .Returns(true);

        CurrentUser
            .SetupGet(service => service.UserId)
            .Returns(Staff.Id);


        var administrator = CreateAdministrator(AdministratorId);

        var oldManager = CreateManager(
            OldManagerId,
            AdministratorId);

        var newManager = CreateManager(
            NewManagerId,
            AdministratorId);

        var userRows = new List<AppUser>
        {
            Staff,
            administrator,
            oldManager,
            newManager
        };

        var users = AuthorizationRepository(() => userRows);

        var areaRows = new List<FarmingArea>
        {
            CreateOwnedArea(OldAreaId, administrator),
            CreateOwnedArea(NewAreaId, administrator)
        };

        var managerRows = new List<FarmManagerAssignment>
        {
            CreateManagerAssignment(
                OldManagerId, OldAreaId, AdministratorId),

            CreateManagerAssignment(
                OldManagerId, NewAreaId, AdministratorId),

            CreateManagerAssignment(
                NewManagerId, OldAreaId, AdministratorId),

            CreateManagerAssignment(
                NewManagerId, NewAreaId, AdministratorId)
        };

        UnitOfWork.Setup(x => x.FarmingAreas)
            .Returns(AuthorizationRepository(() => areaRows).Object);

        UnitOfWork.Setup(x => x.FarmManagerAssignments)
            .Returns(AuthorizationRepository(() => managerRows).Object);

        Assignments.SetupAuthorizationReads(() =>
        {
            if (!HasAssignment)
                return Array.Empty<FarmStaffAssignment>();

            return new[]
            {
                new FarmStaffAssignment
                {
                    Id = Assignment.Id,
                    StaffUserId = Assignment.StaffUserId,
                    ManagerUserId = Assignment.ManagerUserId,
                    FarmingAreaId = Assignment.FarmingAreaId,
                    AssignedByUserId = Assignment.AssignedByUserId,
                    CreatedAt = Assignment.CreatedAt,
                    UpdatedAt = Assignment.UpdatedAt
                }
            };
        });


        var rows = new Mock<IRepository<FarmingRow>>();

        rows.Setup(repository => repository.GetByIdAsync(
                It.IsAny<Guid>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) =>
                new[] { OldRow, NewRow }
                    .SingleOrDefault(row => row.Id == id));

        var boxes = new Mock<IRepository<Box>>();

        boxes.Setup(repository => repository.GetByIdAsync(
                It.IsAny<Guid>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) =>
                new[] { OldBox, NewBox }
                    .SingleOrDefault(box => box.Id == id));

        UnitOfWork.Setup(unit => unit.Users)
            .Returns(users.Object);

        UnitOfWork.Setup(unit => unit.FarmStaffAssignments)
            .Returns(Assignments.Object);

        UnitOfWork.Setup(unit => unit.FarmingRows)
            .Returns(rows.Object);

        UnitOfWork.Setup(unit => unit.Boxes)
            .Returns(boxes.Object);
    }

    public FarmAreaScope CreateScope()
    {
        return new FarmAreaScope(
            UnitOfWork.Object,
            CurrentUser.Object);
    }

    public ReportAreaGate CreateReportGate()
    {
        return new ReportAreaGate(
            UnitOfWork.Object,
            CurrentUser.Object);
    }

    public void SimulateCommittedReassignment(
        bool changeArea = true,
        bool changeManager = true)
    {
        var targetAreaId = changeArea
            ? NewAreaId
            : Assignment.FarmingAreaId;

        var targetManagerId = changeManager
            ? NewManagerId
            : Assignment.ManagerUserId;

        if (Assignment.FarmingAreaId == targetAreaId
            && Assignment.ManagerUserId == targetManagerId)
        {
            return;
        }

        var changedAt = DateTime.UtcNow;

        Assignment.Reassign(
            targetAreaId,
            targetManagerId,
            AdministratorId,
            changedAt);

        Staff.InvalidateSessionsForStaffReassignment(
            changedAt);
    }
}


    [Fact]
    public async Task Injected_unauthenticated_context_is_rejected()
    {
        var current = new Mock<ICurrentUserService>();
        current.SetupGet(service => service.IsAuthenticated).Returns(false);
        var scope = new FarmAreaScope(Mock.Of<IUnitOfWork>(), current.Object);

        var act = () => scope.AreaIdsAsync(CancellationToken.None);

        var error = await act.Should().ThrowAsync<AppException>();
        error.Which.StatusCode.Should().Be(401);
    }

    [Fact]
    public async Task Missing_context_is_an_explicit_unit_test_bypass()
    {
        var scope = new FarmAreaScope(Mock.Of<IUnitOfWork>());

        var result = await scope.AreaIdsAsync(CancellationToken.None);

        result.Should().BeNull();
    }

    [Fact]
    public async Task Authenticated_staff_without_assignment_gets_empty_scope()
    {
        var userId = Guid.NewGuid();
        var current = new Mock<ICurrentUserService>();
        current.SetupGet(service => service.IsAuthenticated).Returns(true);
        current.SetupGet(service => service.UserId).Returns(userId);

        var users = new Mock<IRepository<AppUser>>();
        users.Setup(repo => repo.GetByIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppUser
            {
                Id = userId,
                Username = "unassigned-staff",
                Role = UserRole.FarmStaff,
                IsActive = true
            });
        var assignments = new Mock<IRepository<FarmStaffAssignment>>();
        assignments.Setup(repo => repo.FirstOrDefaultAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<FarmStaffAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((FarmStaffAssignment?)null);
        var uow = new Mock<IUnitOfWork>();
        uow.Setup(unit => unit.Users).Returns(users.Object);
        uow.Setup(unit => unit.FarmStaffAssignments).Returns(assignments.Object);

        var result = await new FarmAreaScope(uow.Object, current.Object)
            .AreaIdsAsync(CancellationToken.None);

        result.Should().NotBeNull();
        result.Should().BeEmpty();
    }


[Fact]
public async Task Manager_scope_contains_every_assigned_area()
{
    var userId = Guid.NewGuid();
    var areaA = Guid.NewGuid();
    var areaB = Guid.NewGuid();

    var administrator =
        CreateAdministrator(Guid.NewGuid());

    var manager = CreateManager(
        userId,
        administrator.Id);

    var current = new Mock<ICurrentUserService>();

    current.SetupGet(x => x.IsAuthenticated)
        .Returns(true);

    current.SetupGet(x => x.UserId)
        .Returns(userId);

    var uow = new Mock<IUnitOfWork>();

    uow.SetupAuthorizationGraph(
        users: new[] { administrator, manager },
        areas: new[]
        {
            CreateOwnedArea(areaA, administrator),
            CreateOwnedArea(areaB, administrator)
        },
        managers: new[]
        {
            CreateManagerAssignment(
                userId, areaA, administrator.Id),

            CreateManagerAssignment(
                userId, areaB, administrator.Id)
        },
        staff: Array.Empty<FarmStaffAssignment>());

    var result = await new FarmAreaScope(
        uow.Object,
        current.Object)
        .AreaIdsAsync(CancellationToken.None);

    result.Should().BeEquivalentTo([areaA, areaB]);
}


    [Fact]
    public void AddApplication_rejects_missing_current_user_registration()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();

        var act = () => services.AddApplication(configuration);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*ICurrentUserService*");
    }

    [Fact]
    public void Prioritized_scoped_services_require_current_user_dependency()
    {
        Type[] serviceTypes =
        [
            typeof(FarmLotService),
            typeof(HarvestService),
            typeof(FrozenStorageService),
            typeof(TraceabilityService),
            typeof(FarmHistoryService),
            typeof(MortalityService)
        ];

        foreach (var serviceType in serviceTypes)
        {
            var parameter = serviceType.GetConstructors()
                .SelectMany(constructor => constructor.GetParameters())
                .Single(item => item.ParameterType == typeof(ICurrentUserService));

            parameter.HasDefaultValue.Should().BeFalse(
                $"{serviceType.Name} must fail DI resolution when current-user wiring is missing");
        }
    }

    [Fact]
    public async Task Unassigned_staff_cannot_list_lots_from_other_areas()
    {
        var (uow, current) = UnassignedStaff();

uow.SetupSerializableExecution<
    ApiResponse<IEnumerable<CrabLotDto>>>();

var lotId = Guid.NewGuid();
        var lots = RepositoryWithAll(new CrabLot { Id = lotId, LotCode = "LOT-OTHER", Name = "Other" });
        var links = RepositoryWithAll(new CrabLotArea
        {
            CrabLotId = lotId,
            FarmingAreaId = Guid.NewGuid()
        });
        uow.Setup(unit => unit.CrabLots).Returns(lots.Object);
        uow.Setup(unit => unit.CrabLotAreas).Returns(links.Object);
        uow.Setup(unit => unit.Crabs).Returns(RepositoryWithAll<Crab>().Object);
        uow.Setup(unit => unit.FarmingRows).Returns(RepositoryWithAll<FarmingRow>().Object);
        uow.Setup(unit => unit.Boxes).Returns(RepositoryWithAll<Box>().Object);
        var service = new FarmLotService(uow.Object, Mock.Of<IPublicImageStorage>(), current.Object);

        var response = await service.GetLotsAsync();

        response.Data.Should().BeEmpty();
    }

    [Fact]
    public async Task Partially_scoped_lot_read_hides_other_area_and_global_totals()
    {
        var userId = Guid.NewGuid();
        var areaA = Guid.NewGuid();
        var areaB = Guid.NewGuid();
        var rowA = Guid.NewGuid();
        var rowB = Guid.NewGuid();
        var boxA = Guid.NewGuid();
        var boxB = Guid.NewGuid();
        var lotId = Guid.NewGuid();
        var current = new Mock<ICurrentUserService>();
        current.SetupGet(service => service.IsAuthenticated).Returns(true);
        current.SetupGet(service => service.UserId).Returns(userId);
        var uow = new Mock<IUnitOfWork>();

        uow.SetupSerializableExecution<
    ApiResponse<CrabLotDto>>();

var administrator =
    CreateAdministrator(Guid.NewGuid());

var manager = CreateManager(
    userId,
    administrator.Id);

uow.SetupAuthorizationGraph(
    users: new[] { administrator, manager },

    areas: new[]
    {
        CreateOwnedArea(areaA, administrator),
        CreateOwnedArea(areaB, administrator)
    },

    managers: new[]
    {
        CreateManagerAssignment(
            userId,
            areaA,
            administrator.Id)
    },

    staff: Array.Empty<FarmStaffAssignment>());

        var lot = new CrabLot
        {
            Id = lotId,
            LotCode = "LOT-AB",
            Name = "Lô A+B",
            Quantity = 20,
            SupplierName = "Không được lộ",
            TotalWeightKg = 10
        };
        var lots = RepositoryWithAll(lot);
        lots.Setup(repo => repo.GetByIdAsync(lotId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(lot);
        uow.Setup(unit => unit.CrabLots).Returns(lots.Object);
        uow.Setup(unit => unit.CrabLotAreas).Returns(RepositoryWithAll(
            new CrabLotArea { CrabLotId = lotId, FarmingAreaId = areaA },
            new CrabLotArea { CrabLotId = lotId, FarmingAreaId = areaB }).Object);
        uow.Setup(unit => unit.FarmingRows).Returns(RepositoryWithAll(
            new FarmingRow { Id = rowA, FarmingAreaId = areaA },
            new FarmingRow { Id = rowB, FarmingAreaId = areaB }).Object);
        uow.Setup(unit => unit.Boxes).Returns(RepositoryWithAll(
            new Box { Id = boxA, FarmingRowId = rowA, Code = "BOX-A" },
            new Box { Id = boxB, FarmingRowId = rowB, Code = "BOX-B" }).Object);
        uow.Setup(unit => unit.Crabs).Returns(RepositoryWithAll(
            new Crab { CrabLotId = lotId, BoxId = boxA, Code = "CRAB-A" },
            new Crab { CrabLotId = lotId, BoxId = boxB, Code = "CRAB-B" }).Object);
        var service = new FarmLotService(
            uow.Object, Mock.Of<IPublicImageStorage>(), current.Object);

        var result = await service.GetLotByIdAsync(lotId);

        result.Data!.IsPartialScope.Should().BeTrue();
        result.Data.FarmingAreaIds.Should().Equal(areaA);
        result.Data.PlacedCount.Should().Be(1);
        result.Data.Quantity.Should().Be(1);
        result.Data.SupplierName.Should().BeNull();
        result.Data.TotalWeightKg.Should().BeNull();
    }

    [Fact]
    public async Task Unassigned_staff_cannot_infer_global_next_lot_code()
    {
        var (uow, current) = UnassignedStaff();
        var service = new FarmLotService(
            uow.Object, Mock.Of<IPublicImageStorage>(), current.Object);

        var act = () => service.GetNextLotCodeAsync();

        var error = await act.Should().ThrowAsync<AppException>();
        error.Which.StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task Unassigned_staff_cannot_list_harvest_vouchers()
    {
        var (uow, current) = UnassignedStaff();
        uow.Setup(unit => unit.HarvestVouchers)
            .Returns(RepositoryWithAll(new HarvestVoucher
            {
                Id = Guid.NewGuid(),
                VoucherCode = "HV-OTHER",
                FarmingAreaId = Guid.NewGuid()
            }).Object);
        var service = new HarvestService(
            uow.Object,
            current.Object,
            new HarvestRecorder(uow.Object, current.Object));
        var response = await service.GetAllAsync();

        response.Data.Should().BeEmpty();
    }

    [Fact]
    public async Task Unassigned_staff_cannot_list_frozen_lots()
    {
        var (uow, current) = UnassignedStaff();
        uow.Setup(unit => unit.FrozenLots)
            .Returns(RepositoryWithAll(new FrozenLot
            {
                Id = Guid.NewGuid(),
                LotCode = "FL-OTHER",
                FarmingAreaId = Guid.NewGuid()
            }).Object);
        var notificationService = Mock.Of<INotificationService>();
        var service = new FrozenStorageService(uow.Object, current.Object, notificationService);

        var response = await service.GetAllAsync();

        response.Data.Should().BeEmpty();
    }

    [Fact]
    public async Task Unassigned_staff_cannot_list_box_history_status()
    {
        var (uow, current) = UnassignedStaff();
        var rowId = Guid.NewGuid();
        uow.Setup(unit => unit.FarmingRows)
            .Returns(RepositoryWithAll(new FarmingRow
            {
                Id = rowId,
                FarmingAreaId = Guid.NewGuid(),
                Code = "ROW-OTHER"
            }).Object);
        uow.Setup(unit => unit.Boxes)
            .Returns(RepositoryWithAll(new Box
            {
                Id = Guid.NewGuid(),
                FarmingRowId = rowId,
                Code = "BOX-OTHER"
            }).Object);
        var service = new FarmHistoryService(
            uow.Object, Mock.Of<IPublicImageStorage>(), current.Object);

        var response = await service.ListBoxesFarmingStatusAsync();

        response.Data.Should().BeEmpty();
    }

    [Fact]
    public async Task Unassigned_staff_cannot_list_mortality_records()
    {
        var (uow, current) = UnassignedStaff();
        uow.Setup(unit => unit.GetMortalityRecordsWithDetailsAsync(
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new CrabMortalityRecord
                {
                    Id = Guid.NewGuid(),
                    CrabId = Guid.NewGuid(),
                    BoxId = Guid.NewGuid()
                }
            ]);
        var service = new MortalityService(uow.Object, current.Object);

        var result = await service.GetMortalityRecordsAsync();

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task Unassigned_staff_cannot_read_internal_product_qr()
    {
        var (uow, current) = UnassignedStaff();
        var lotId = Guid.NewGuid();
        var qrs = new Mock<IRepository<QrCode>>();
        qrs.Setup(repo => repo.FirstOrDefaultAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<QrCode, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new QrCode
            {
                Id = Guid.NewGuid(),
                Code = "FL-OTHER",
                EntityType = "frozen_lot",
                FrozenLotId = lotId,
                IsActive = true
            });
        var lots = new Mock<IRepository<FrozenLot>>();
        lots.Setup(repo => repo.GetByIdAsync(lotId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FrozenLot
            {
                Id = lotId,
                LotCode = "FL-OTHER",
                FarmingAreaId = Guid.NewGuid()
            });
        uow.Setup(unit => unit.QrCodes).Returns(qrs.Object);
        uow.Setup(unit => unit.FrozenLots).Returns(lots.Object);
        var service = new TraceabilityService(uow.Object, current.Object);

        var act = () => service.GetFrozenLotQrAsync(lotId);

        var error = await act.Should().ThrowAsync<AppException>();
        error.Which.StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task Boxes_overview_never_reuses_first_area_or_global_devices()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var rowA = Guid.NewGuid();
        var rowB = Guid.NewGuid();
        var sensorA = Guid.NewGuid();
        var sensorB = Guid.NewGuid();
        var systemA = Guid.NewGuid();
        var systemB = Guid.NewGuid();
        var now = DateTime.UtcNow.AddSeconds(-10);
        var uow = new Mock<IUnitOfWork>();
        uow.Setup(x => x.FarmingAreas).Returns(RepositoryWithAll(
            new FarmingArea { Id = a, Name = "A" }, new FarmingArea { Id = b, Name = "B" }).Object);
        uow.Setup(x => x.FarmingRows).Returns(RepositoryWithAll(
            new FarmingRow { Id = rowA, FarmingAreaId = a },
            new FarmingRow { Id = rowB, FarmingAreaId = b }).Object);
        uow.Setup(x => x.Boxes).Returns(RepositoryWithAll(
            new Box { Id = Guid.NewGuid(), FarmingRowId = rowA, Code = "A", CreatedAt = default },
            new Box { Id = Guid.NewGuid(), FarmingRowId = rowB, Code = "B", CreatedAt = now, UpdatedAt = now.AddDays(1) }).Object);
        uow.Setup(x => x.WaterSystems).Returns(RepositoryWithAll(
            new WaterSystem { Id = systemA, FarmingAreaId = a },
            new WaterSystem { Id = systemB, FarmingAreaId = b }).Object);
        uow.Setup(x => x.RasComponents).Returns(RepositoryWithAll<RasComponent>().Object);
        uow.Setup(x => x.Sensors).Returns(RepositoryWithAll(
            new Sensor { Id = sensorA, WaterSystemId = systemA, SensorType = "Temperature", Unit = "°C" },
            new Sensor { Id = sensorB, WaterSystemId = systemB, SensorType = "Temperature", Unit = "°C", MaxThreshold = 25 }).Object);
        uow.Setup(x => x.DeviceMonitoringPolicies).Returns(RepositoryWithAll<DeviceMonitoringPolicy>().Object);
        uow.Setup(x => x.Devices).Returns(RepositoryWithAll(
            new Device { Id = Guid.NewGuid(), FarmingAreaId = b, Status = DeviceStatus.Online },
            new Device { Id = Guid.NewGuid(), Status = DeviceStatus.Online }).Object);
        uow.Setup(x => x.WaterMeasurements).Returns(RepositoryWithAll(
            new WaterMeasurement { SensorId = sensorA, ObservedAreaId = a, ObservedSensorType = "Temperature",
                Unit = "°C", Value = 0, MeasuredAt = now, ReceivedAt = now, DataQuality = "Realtime" },
            new WaterMeasurement { SensorId = sensorB, ObservedAreaId = b, ObservedSensorType = "Temperature",
                Unit = "°C", Value = 28, MeasuredAt = now, ReceivedAt = now, DataQuality = "Realtime" }).Object);
        uow.Setup(x => x.Alerts).Returns(RepositoryWithAll<Alert>().Object);
        uow.Setup(x => x.Crabs).Returns(RepositoryWithAll<Crab>().Object);
        uow.Setup(x => x.CrabBoxAllocations).Returns(RepositoryWithAll<CrabBoxAllocation>().Object);
        uow.Setup(x => x.CrabLots).Returns(RepositoryWithAll<CrabLot>().Object);
        uow.Setup(x => x.MoltingRecords).Returns(RepositoryWithAll<MoltingRecord>().Object);
        uow.Setup(x => x.FarmOperations).Returns(RepositoryWithAll<FarmOperation>().Object);
        var service = new BoxOverviewService(uow.Object);
        var all = (await service.GetOverviewAsync()).Data!;
        all.FarmingAreaId.Should().BeNull();
        all.AreaWater.Temperature.Should().BeNull();
        all.AreaDevices.TotalCount.Should().Be(0);
        var first = all.Items.Single(i => i.FarmingAreaId == a);
        var second = all.Items.Single(i => i.FarmingAreaId == b);
        first.Health.Score.Should().BeNull();
        first.Health.AiConfidence.Should().BeNull();
        first.Health.Trend.Should().BeNull();
        first.HealthStatus.Should().Be("unknown");
        first.AiRecommendation.Should().BeNull();
        first.Priority.Should().BeNull();
        first.LastUpdated.Should().BeNull();
        second.LastUpdated.Should().Be(now);
        all.Summary.Healthy.Should().BeNull();
        all.Summary.Warning.Should().BeNull();
        all.Summary.Critical.Should().BeNull();
        all.Summary.Offline.Should().BeNull();
        all.Summary.WithAiRecommendation.Should().BeNull();
        first.Water.Temperature.Should().Be(0);
        second.Water.Temperature.Should().Be(28);
        first.Water.Alarms.Should().BeEmpty();
        second.Water.Alarms.Should().ContainSingle().Which.Should().Be("Temperature above_max");
        first.Devices.TotalCount.Should().Be(0);
        first.Devices.IsOnline.Should().BeFalse();
        second.Devices.TotalCount.Should().Be(1);
        var selected = (await service.GetOverviewAsync(a)).Data!;
        selected.AreaWater.Temperature.Should().Be(0);
        selected.AreaDevices.TotalCount.Should().Be(0);
        selected.Items.Should().ContainSingle();
        var emptyScope = (await service.GetOverviewAsync(Guid.NewGuid())).Data!;
        emptyScope.AreaWater.Temperature.Should().BeNull();
        emptyScope.AreaDevices.TotalCount.Should().Be(0);
    }

    private static (Mock<IUnitOfWork> Uow, Mock<ICurrentUserService> Current) UnassignedStaff()
    {
        var userId = Guid.NewGuid();
        var current = new Mock<ICurrentUserService>();
        current.SetupGet(service => service.IsAuthenticated).Returns(true);
        current.SetupGet(service => service.UserId).Returns(userId);

        var users = new Mock<IRepository<AppUser>>();
        users.Setup(repo => repo.GetByIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppUser
            {
                Id = userId,
                Username = "unassigned-staff",
                Role = UserRole.FarmStaff,
                IsActive = true
            });
        var assignments = new Mock<IRepository<FarmStaffAssignment>>();
        assignments.Setup(repo => repo.FirstOrDefaultAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<FarmStaffAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((FarmStaffAssignment?)null);
        var uow = new Mock<IUnitOfWork>();
        uow.Setup(unit => unit.Users).Returns(users.Object);
        uow.Setup(unit => unit.FarmStaffAssignments).Returns(assignments.Object);
        return (uow, current);
    }

    [Fact]
    public async Task Operations_PageAfterCheckingEveryBoxAndCrabAtOperationTime()
    {
        var f = new StaffReassignmentScopeFixture();
        var uow = f.UnitOfWork;
        uow.Setup(u => u.FarmingRows).Returns(RepositoryWithAll(f.OldRow, f.NewRow).Object);
        uow.Setup(u => u.Boxes).Returns(RepositoryWithAll(f.OldBox, f.NewBox).Object);
        var now = DateTime.UtcNow;
        var crab = new Crab { BoxId = f.NewBox.Id };
        uow.Setup(u => u.Crabs).Returns(RepositoryWithAll(crab).Object);
        uow.Setup(u => u.CrabBoxAllocations).Returns(RepositoryWithAll(
            new CrabBoxAllocation { CrabId = crab.Id, BoxId = f.OldBox.Id,
                StartTime = now.AddDays(-1), EndTime = now }).Object);
        var mixed = new FarmOperation { BoxIdsJson = $"[\"{f.OldBox.Id}\",\"{f.NewBox.Id}\"]", Timestamp = now };
        var outside = new FarmOperation { CrabIdsJson = $"[\"{crab.Id}\"]", Timestamp = now };
        var inside = new FarmOperation { CrabIdsJson = outside.CrabIdsJson, Timestamp = now.AddMinutes(-1) };
        var oldest = new FarmOperation { BoxIdsJson = $"[\"{f.OldBox.Id}\"]", Timestamp = now.AddMinutes(-2) };
        var operations = RepositoryWithAll(oldest, inside, outside, mixed);
        uow.Setup(u => u.FarmOperations).Returns(operations.Object);
        var service = new FarmOperationService(uow.Object, f.CurrentUser.Object);

        var first = await service.ListAllAsync(page: 1, limit: 1);
        var second = await service.ListAllAsync(page: 2, limit: 1, type: "NOTE");
        first.Data.Should().ContainSingle(o => o.Id == inside.Id);
        second.Data.Should().ContainSingle(o => o.Id == oldest.Id);
        operations.Verify(r => r.GetAllAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RecentLogs_ApplyAreaBeforeLimit_IncludingDeviceDetails()
    {
        var f = new StaffReassignmentScopeFixture();
        f.UnitOfWork.Setup(u => u.FarmingRows).Returns(RepositoryWithAll(f.OldRow, f.NewRow).Object);
        f.UnitOfWork.Setup(u => u.Boxes).Returns(RepositoryWithAll(f.OldBox, f.NewBox).Object);
        var now = DateTime.UtcNow;
        var device = new OperationLog { EntityType = "Device", Details = f.OldRow.FarmingAreaId.ToString("N"),
            CreatedAt = now.AddSeconds(-1) };
        var logs = RepositoryWithAll(
            new OperationLog { EntityId = f.NewBox.Id, CreatedAt = now }, device,
            new OperationLog { EntityId = f.OldBox.Id, CreatedAt = now.AddSeconds(-2) });
        f.UnitOfWork.Setup(u => u.OperationLogs).Returns(logs.Object);
        var service = new OperationLogService(f.UnitOfWork.Object, f.CurrentUser.Object);
        var result = await service.GetRecentAsync(limit: 1);
        result.Data.Should().ContainSingle(log => log.Id == device.Id.ToString());
        logs.Verify(r => r.GetAllAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    private static Mock<IRepository<T>> RepositoryWithAll<T>(params T[] items)
        where T : BaseEntity
    {
        var repository = new Mock<IRepository<T>>();
        repository.Setup(repo => repo.Query()).Returns(() => items.AsQueryable());
        repository.Setup(repo => repo.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(items);
        repository.Setup(repo => repo.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => items.FirstOrDefault(item => item.Id == id));
        repository.Setup(repo => repo.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<T, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                System.Linq.Expressions.Expression<Func<T, bool>> predicate,
                CancellationToken _) => items.Where(predicate.Compile()).ToArray());
        return repository;
    }


    [Fact]
    public async Task StaffReassignment_ScopeContainsOnlyDestinationArea()
    {
        var fixture = new StaffReassignmentScopeFixture();

        var before = await fixture.CreateScope()
            .AreaIdsAsync(CancellationToken.None);

        before.Should().BeEquivalentTo(
            new[] { fixture.OldAreaId });

        fixture.SimulateCommittedReassignment();

        var after = await fixture.CreateScope()
            .AreaIdsAsync(CancellationToken.None);

        after.Should().BeEquivalentTo(
            new[] { fixture.NewAreaId });

        after.Should().NotContain(fixture.OldAreaId);

        fixture.Staff.TokenVersion.Should().Be(6);

        fixture.Staff.RefreshTokenVersion.Should().Be(8);


fixture.Assignments.Verify(
    repository => repository.FindAsync(
        It.IsAny<Expression<
            Func<FarmStaffAssignment, bool>>>(),
        It.IsAny<CancellationToken>()),
    Times.Exactly(2));

    }


[Fact]
public async Task StaffReassignment_ScopeReloadsAssignmentOnEachCall()
{
    var fixture = new StaffReassignmentScopeFixture();

    var scope = fixture.CreateScope();

    var before = await scope.AreaIdsAsync(
        CancellationToken.None);

    before.Should().BeEquivalentTo(
        new[] { fixture.OldAreaId });

    fixture.SimulateCommittedReassignment();

    var after = await scope.AreaIdsAsync(
        CancellationToken.None);

    after.Should().BeEquivalentTo(
        new[] { fixture.NewAreaId });

    before.Should().BeEquivalentTo(
        new[] { fixture.OldAreaId });


fixture.Assignments.Verify(
    repository => repository.FindAsync(
        It.IsAny<Expression<
            Func<FarmStaffAssignment, bool>>>(),
        It.IsAny<CancellationToken>()),
    Times.Exactly(2));

}


[Fact]
public async Task StaffReassignment_ManagerOnlyPreservesAreaScope()
{
    var fixture = new StaffReassignmentScopeFixture();

    fixture.SimulateCommittedReassignment(
        changeArea: false,
        changeManager: true);

    var result = await fixture.CreateScope()
        .AreaIdsAsync(CancellationToken.None);

    result.Should().BeEquivalentTo(
        new[] { fixture.OldAreaId });

    result.Should().NotContain(fixture.NewAreaId);

    fixture.Assignment.ManagerUserId
        .Should().Be(fixture.NewManagerId);

    fixture.Staff.TokenVersion.Should().Be(6);

    fixture.Staff.RefreshTokenVersion.Should().Be(8);
}


[Fact]
public async Task StaffReassignment_NoOpPreservesAreaScopeAndVersions()
{
    var fixture = new StaffReassignmentScopeFixture();

    fixture.SimulateCommittedReassignment(
        changeArea: false,
        changeManager: false);

    var result = await fixture.CreateScope()
        .AreaIdsAsync(CancellationToken.None);

    result.Should().BeEquivalentTo(
        new[] { fixture.OldAreaId });

    fixture.Assignment.ManagerUserId
        .Should().Be(fixture.OldManagerId);

    fixture.Staff.TokenVersion.Should().Be(5);

    fixture.Staff.RefreshTokenVersion.Should().Be(7);
}



[Theory]
[InlineData(false)]
[InlineData(true)]
public async Task StaffReassignment_RejectsOldAreaAccess(
    bool manage)
{
    var fixture = new StaffReassignmentScopeFixture();

    await fixture.CreateScope().EnsureAsync(
        fixture.OldAreaId,
        manage: false,
        CancellationToken.None);

    fixture.SimulateCommittedReassignment();

    var act = () => fixture.CreateScope().EnsureAsync(
        fixture.OldAreaId,
        manage,
        CancellationToken.None);

    (await act.Should().ThrowAsync<AppException>())
        .Which.StatusCode.Should().Be(403);
}



[Fact]
public async Task StaffReassignment_AllowsDestinationAreaAccess()
{
    var fixture = new StaffReassignmentScopeFixture();

    var before = () => fixture.CreateScope().EnsureAsync(
        fixture.NewAreaId,
        manage: false,
        CancellationToken.None);

    (await before.Should().ThrowAsync<AppException>())
        .Which.StatusCode.Should().Be(403);

    fixture.SimulateCommittedReassignment();

    var after = () => fixture.CreateScope().EnsureAsync(
        fixture.NewAreaId,
        manage: false,
        CancellationToken.None);

    await after.Should().NotThrowAsync();
}



[Fact]
public async Task StaffReassignment_DoesNotGrantAreaManagementPermission()
{
    var fixture = new StaffReassignmentScopeFixture();

    fixture.SimulateCommittedReassignment();

    var act = () => fixture.CreateScope().EnsureAsync(
        fixture.NewAreaId,
        manage: true,
        CancellationToken.None);

    (await act.Should().ThrowAsync<AppException>())
        .Which.StatusCode.Should().Be(403);

    fixture.Staff.Role.Should().Be(UserRole.FarmStaff);
}



[Fact]
public async Task StaffReassignment_RejectsOldAreaReadAccess()
{
    var fixture = new StaffReassignmentScopeFixture();

    fixture.SimulateCommittedReassignment();

    var scope = fixture.CreateScope();

    var oldAreaAccess = () => scope.EnsureReadAsync(
        fixture.OldAreaId,
        CancellationToken.None);

    (await oldAreaAccess.Should().ThrowAsync<AppException>())
        .Which.StatusCode.Should().Be(403);

    var newAreaAccess = () => scope.EnsureReadAsync(
        fixture.NewAreaId,
        CancellationToken.None);

    await newAreaAccess.Should().NotThrowAsync();
}



[Fact]
public async Task StaffReassignment_RejectsExplicitOldAreaSelection()
{
    var fixture = new StaffReassignmentScopeFixture();

    fixture.SimulateCommittedReassignment();

    var act = () => fixture.CreateScope().SelectionAsync(
        fixture.OldAreaId,
        CancellationToken.None);

    (await act.Should().ThrowAsync<AppException>())
        .Which.StatusCode.Should().Be(403);
}



[Fact]
public async Task StaffReassignment_AllowsExplicitDestinationSelection()
{
    var fixture = new StaffReassignmentScopeFixture();

    fixture.SimulateCommittedReassignment();

    var result = await fixture.CreateScope().SelectionAsync(
        fixture.NewAreaId,
        CancellationToken.None);

    result.Should().BeEquivalentTo(
        new[] { fixture.NewAreaId });
}



[Fact]
public async Task StaffReassignment_DefaultSelectionContainsOnlyDestination()
{
    var fixture = new StaffReassignmentScopeFixture();

    fixture.SimulateCommittedReassignment();

    var result = await fixture.CreateScope().SelectionAsync(
        requestedAreaId: null,
        ct: CancellationToken.None);

    result.Should().BeEquivalentTo(
        new[] { fixture.NewAreaId });

    result.Should().NotContain(fixture.OldAreaId);
}



[Fact]
public async Task StaffReassignment_ReportGateRejectsOldArea()
{
    var fixture = new StaffReassignmentScopeFixture();

    fixture.SimulateCommittedReassignment();

    var reportGate = fixture.CreateReportGate();

    var act = () => reportGate.AreasAsync(
        fixture.OldAreaId,
        CancellationToken.None);

    (await act.Should().ThrowAsync<AppException>())
        .Which.StatusCode.Should().Be(403);

    var result = await reportGate.AreasAsync(
        null,
        CancellationToken.None);

    result.Should().BeEquivalentTo(
        new[] { fixture.NewAreaId });
}



[Fact]
public async Task StaffReassignment_RejectsOldRowAccess()
{
    var fixture = new StaffReassignmentScopeFixture();

    await fixture.CreateScope().EnsureRowAsync(
        fixture.OldRow.Id,
        manage: false,
        CancellationToken.None);

    fixture.SimulateCommittedReassignment();

    var act = () => fixture.CreateScope().EnsureRowAsync(
        fixture.OldRow.Id,
        manage: false,
        CancellationToken.None);

    (await act.Should().ThrowAsync<AppException>())
        .Which.StatusCode.Should().Be(403);
}



[Fact]
public async Task StaffReassignment_AllowsDestinationRowAccess()
{
    var fixture = new StaffReassignmentScopeFixture();

    fixture.SimulateCommittedReassignment();

    var act = () => fixture.CreateScope().EnsureRowAsync(
        fixture.NewRow.Id,
        manage: false,
        CancellationToken.None);

    await act.Should().NotThrowAsync();
}



[Fact]
public async Task StaffReassignment_RejectsOldBoxAccess()
{
    var fixture = new StaffReassignmentScopeFixture();

    await fixture.CreateScope().EnsureBoxAsync(
        fixture.OldBox.Id,
        manage: false,
        CancellationToken.None);

    fixture.SimulateCommittedReassignment();

    var act = () => fixture.CreateScope().EnsureBoxAsync(
        fixture.OldBox.Id,
        manage: false,
        CancellationToken.None);

    (await act.Should().ThrowAsync<AppException>())
        .Which.StatusCode.Should().Be(403);
}



[Fact]
public async Task StaffReassignment_AllowsDestinationBoxAccess()
{
    var fixture = new StaffReassignmentScopeFixture();

    fixture.SimulateCommittedReassignment();

    var act = () => fixture.CreateScope().EnsureBoxAsync(
        fixture.NewBox.Id,
        manage: false,
        CancellationToken.None);

    await act.Should().NotThrowAsync();
}



[Fact]
public async Task StaffReassignment_RejectsFullScopeContainingOldArea()
{
    var fixture = new StaffReassignmentScopeFixture();

    fixture.SimulateCommittedReassignment();

    var requiredAreaIds = new[]
    {
        fixture.OldAreaId,
        fixture.NewAreaId
    };

    var act = () =>
        fixture.CreateScope().EnsureAllAssignedAsync(
            requiredAreaIds,
            CancellationToken.None);

    (await act.Should().ThrowAsync<AppException>())
        .Which.StatusCode.Should().Be(403);
}



[Fact]
public async Task StaffReassignment_AllowsFullScopeForDestinationOnly()
{
    var fixture = new StaffReassignmentScopeFixture();

    fixture.SimulateCommittedReassignment();

    var act = () =>
        fixture.CreateScope().EnsureAllAssignedAsync(
            new[] { fixture.NewAreaId },
            CancellationToken.None);

    await act.Should().NotThrowAsync();
}



[Fact]
public async Task StaffReassignment_InactiveStaffCannotAccessDestination()
{
    var fixture = new StaffReassignmentScopeFixture();

    fixture.Staff.IsActive = false;

    fixture.SimulateCommittedReassignment();

    var act = () => fixture.CreateScope().EnsureAsync(
        fixture.NewAreaId,
        manage: false,
        CancellationToken.None);

    (await act.Should().ThrowAsync<AppException>())
        .Which.StatusCode.Should().Be(401);

    fixture.Staff.IsActive.Should().BeFalse();
}



[Fact]
public async Task StaffReassignment_UnauthenticatedStaffCannotAccessDestination()
{
    var fixture = new StaffReassignmentScopeFixture();

    fixture.SimulateCommittedReassignment();

    fixture.CurrentUser
        .SetupGet(service => service.IsAuthenticated)
        .Returns(false);

    var act = () => fixture.CreateScope().EnsureAsync(
        fixture.NewAreaId,
        manage: false,
        CancellationToken.None);

    (await act.Should().ThrowAsync<AppException>())
        .Which.StatusCode.Should().Be(401);
}



[Fact]
public async Task StaffReassignment_MissingMembershipDoesNotRestoreOldAccess()
{
    var fixture = new StaffReassignmentScopeFixture();

    fixture.SimulateCommittedReassignment();

    fixture.HasAssignment = false;

    var scope = fixture.CreateScope();

    var allowedAreas = await scope.AreaIdsAsync(
        CancellationToken.None);

    allowedAreas.Should().BeEmpty();

    var oldAreaAccess = () => scope.EnsureAsync(
        fixture.OldAreaId,
        manage: false,
        CancellationToken.None);

    (await oldAreaAccess.Should().ThrowAsync<AppException>())
        .Which.StatusCode.Should().Be(403);

    var newAreaAccess = () => scope.EnsureAsync(
        fixture.NewAreaId,
        manage: false,
        CancellationToken.None);

    (await newAreaAccess.Should().ThrowAsync<AppException>())
        .Which.StatusCode.Should().Be(403);
}


}

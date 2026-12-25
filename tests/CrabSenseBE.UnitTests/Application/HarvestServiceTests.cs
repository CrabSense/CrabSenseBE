using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Harvest;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using FluentAssertions;
using Moq;
using CrabSenseBE.UnitTests;
using static CrabSenseBE.UnitTests.AuthorizationFixtureExtensions;

namespace CrabSenseBE.UnitTests.Application;

/// <summary>Unit test: HarvestService — Box ↔ Harvest link endpoints.</summary>
public class HarvestServiceTests
{
    private readonly Mock<IUnitOfWork> _uow = new();
    private readonly Mock<ICurrentUserService> _currentUser = new();

    private HarvestService Create(Guid? userId = null, INotificationService? notifications = null,
        HarvestSizeConfiguration? configuration = null)
    {
        _currentUser.Setup(c => c.UserId).Returns(userId ?? Guid.NewGuid());
        _currentUser.Setup(c => c.IsAuthenticated).Returns(true);
        return new HarvestService(
    _uow.Object,
    _currentUser.Object,
    new HarvestRecorder(_uow.Object, _currentUser.Object), notifications, configuration);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // GetBoxesByVoucherAsync
    // ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task GetBoxesByVoucher_VoucherNotFound_Throws()
    {
        var voucherRepo = new Mock<IRepository<HarvestVoucher>>();
        voucherRepo.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((HarvestVoucher?)null);

        _uow.Setup(u => u.HarvestVouchers).Returns(voucherRepo.Object);

        await Assert.ThrowsAsync<AppException>(() =>
            Create().GetBoxesByVoucherAsync(Guid.NewGuid()));
    }

    // ─────────────────────────────────────────────────────────────────────────
    // GetVouchersByBoxAsync
    // ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task GetVouchersByBox_BoxNotFound_Throws()
    {
        var boxRepo = new Mock<IRepository<Box>>();
        boxRepo.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Box?)null);

        _uow.Setup(u => u.Boxes).Returns(boxRepo.Object);

        await Assert.ThrowsAsync<AppException>(() =>
            Create().GetVouchersByBoxAsync(Guid.NewGuid()));
    }

    // ─────────────────────────────────────────────────────────────────────────
    // CreateAsync — existing tests validate the core CRUD
    // ─────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(false, 0, 0, false, false, false, false)]
    [InlineData(false, 0, -60, false, false, false, false)]
    [InlineData(false, 0, -8640, true, false, false, false)]
    [InlineData(false, 0, 6, true, false, false, false)]
    [InlineData(true, 1, 0, false, false, false, false)]
    [InlineData(true, 1, 0, false, false, true, false)]
    [InlineData(false, 0, 0, true, true, false, false)]
    [InlineData(false, 0, 0, false, false, true, true)]
    public async Task Create_VoucherWithLines_RecordsMoltOnlyWhenConfirmed(
        bool moltConfirmed,
        int expectedMoltingRecords,
        int harvestOffsetMinutes,
        bool expectFailure,
        bool omitMeasurements,
        bool asStaff,
        bool sizeChanged)
    {
        var now = DateTime.UtcNow;
        var currentUser = Guid.NewGuid();
        _currentUser.Setup(c => c.UserId).Returns(currentUser);
        _currentUser.Setup(c => c.IsAuthenticated).Returns(true);
        var areaId = Guid.NewGuid();
        var rowId = Guid.NewGuid();
        var boxId = Guid.NewGuid();
        var crabId = Guid.NewGuid();
        var crab = new Crab
        {
            Id = crabId,
            Code = "CRAB-1",
            Status = CrabStatus.Alive,
            StockedAt = now.AddDays(-5),
            MoltingStage = "hard",
            BoxId = boxId,
            BoxAllocations = new List<CrabBoxAllocation>()
        };

        var voucherRepo = new Mock<IRepository<HarvestVoucher>>();
        voucherRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<HarvestVoucher>());
        voucherRepo.Setup(r => r.AnyAsync(It.IsAny<System.Linq.Expressions.Expression<Func<HarvestVoucher, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        voucherRepo.Setup(r => r.AddAsync(It.IsAny<HarvestVoucher>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var lineRepo = new Mock<IRepository<HarvestLine>>();
        lineRepo.Setup(r => r.AddAsync(It.IsAny<HarvestLine>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        lineRepo.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<HarvestLine, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<HarvestLine>());

        var crabRepo = new Mock<IRepository<Crab>>();
        crabRepo.Setup(r => r.GetByIdAsync(crabId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(crab);
        crabRepo.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<Crab, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Crab>());
        crabRepo.Setup(r => r.Update(It.IsAny<Crab>()));

        var allocationRepo = new Mock<IRepository<CrabBoxAllocation>>();
        allocationRepo.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<CrabBoxAllocation, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Enumerable.Empty<CrabBoxAllocation>());

        var statusHistoryRepo = new Mock<IRepository<CrabStatusHistory>>();
        statusHistoryRepo.Setup(r => r.AddAsync(It.IsAny<CrabStatusHistory>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var harvestHistoryRepo = new Mock<IRepository<CrabHarvestHistory>>();
        harvestHistoryRepo.Setup(r => r.AddAsync(It.IsAny<CrabHarvestHistory>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var moltRecords = new List<MoltingRecord>();
        var moltRepo = new Mock<IRepository<MoltingRecord>>();
        moltRepo.Setup(r => r.AddAsync(It.IsAny<MoltingRecord>(), It.IsAny<CancellationToken>()))
            .Callback<MoltingRecord, CancellationToken>((record, _) => moltRecords.Add(record))
            .Returns(Task.CompletedTask);

        var openLot = new FrozenLot
        {
            Id = Guid.NewGuid(),
            FarmingAreaId = areaId,
            LotCode = "FROZEN-TEST-01",
            IsOpenForInbound = true,
            FrozenDate = DateTime.UtcNow.Date,
            ExpiryDate = DateTime.UtcNow.Date.AddMonths(6)
        };
        var frozenLotRepo = new Mock<IRepository<FrozenLot>>();
        frozenLotRepo.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<FrozenLot, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                System.Linq.Expressions.Expression<Func<FrozenLot, bool>> predicate,
                CancellationToken _) =>
                new[] { openLot }.Where(lot => predicate.Compile()(lot)).ToList());
        frozenLotRepo.Setup(r => r.Update(It.IsAny<FrozenLot>()));

        var frozenItems = new List<FrozenCrabItem>();
        var frozenItemRepo = new Mock<IRepository<FrozenCrabItem>>();
        frozenItemRepo.Setup(r => r.AddAsync(It.IsAny<FrozenCrabItem>(), It.IsAny<CancellationToken>()))
            .Callback<FrozenCrabItem, CancellationToken>((item, _) => frozenItems.Add(item))
            .Returns(Task.CompletedTask);

        var assignmentLineRepo = new Mock<IRepository<HarvestAssignmentLine>>();
        assignmentLineRepo.Setup(r => r.AnyAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<HarvestAssignmentLine, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var box = new Box
        {
            Id = boxId,
            FarmingRowId = rowId,
            Code = "BOX-1",
            Status = "active",
            IsOccupied = true
        };
        _uow.Setup(u => u.HarvestVouchers).Returns(voucherRepo.Object);
        _uow.Setup(u => u.HarvestLines).Returns(lineRepo.Object);
        _uow.Setup(u => u.Crabs).Returns(crabRepo.Object);
        _uow.Setup(u => u.CrabBoxAllocations).Returns(allocationRepo.Object);
        _uow.Setup(u => u.CrabStatusHistories).Returns(statusHistoryRepo.Object);
        _uow.Setup(u => u.OperationLogs).Returns(Mock.Of<IRepository<OperationLog>>());
        _uow.Setup(u => u.CrabHarvestHistories).Returns(harvestHistoryRepo.Object);
        _uow.Setup(u => u.MoltingRecords).Returns(moltRepo.Object);
        _uow.Setup(u => u.FrozenLots).Returns(frozenLotRepo.Object);
        _uow.Setup(u => u.FrozenCrabItems).Returns(frozenItemRepo.Object);
        _uow.Setup(u => u.HarvestAssignmentLines).Returns(assignmentLineRepo.Object);

        var boxes = new Mock<IRepository<Box>>();
        boxes.Setup(r => r.GetByIdAsync(boxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(box);
        var rows = new Mock<IRepository<FarmingRow>>();
        rows.Setup(r => r.GetByIdAsync(rowId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FarmingRow { Id = rowId, FarmingAreaId = areaId, Code = "ROW-1" });

        var boxStatusHistoryRepo = new Mock<IRepository<BoxStatusHistory>>();
        boxStatusHistoryRepo.Setup(r => r.AddAsync(
                It.IsAny<BoxStatusHistory>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var administrator = CreateAdministrator(Guid.NewGuid());

        var manager = CreateManager(currentUser, administrator.Id);

        manager.Username = "manager";

        var area = CreateOwnedArea(areaId, administrator);

        area.Code = "AREA-1";
        area.Name = "Khu 1";

        _uow.SetupAuthorizationGraph(
            users: new[] { administrator, manager },
            areas: new[] { area },
            managers: new[]
            {
                CreateManagerAssignment(manager.Id, area.Id, administrator.Id)
            },
            staff: Array.Empty<FarmStaffAssignment>());
        if (asStaff)
            _uow.SetupSingleAreaStaff(currentUser, areaId);

        _uow.Setup(u => u.OperationLogs).Returns(Mock.Of<IRepository<OperationLog>>());
        _uow.Setup(u => u.Boxes).Returns(boxes.Object);
        _uow.Setup(u => u.FarmingRows).Returns(rows.Object);
        _uow.Setup(u => u.BoxStatusHistories).Returns(boxStatusHistoryRepo.Object);
        _uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var request = new CreateHarvestVoucherRequest(
            now.AddMinutes(harvestOffsetMinutes),
            "test harvest",
            new List<HarvestLineRequest>
            {
                new(
                    crabId,
                    sizeChanged ? 125 : 250,
                    "M",
                    true,
                    MoltConfirmed: moltConfirmed,
                    CarapaceLengthMm: omitMeasurements ? null : 72m,
                    CarapaceWidthMm: omitMeasurements ? null : 61m, ExpectedBoxId: boxId)
            },
            FarmingAreaId: areaId, RequestId: Guid.NewGuid());

        HarvestVoucher? committed = null;
        voucherRepo.Setup(r => r.GetByIdAsync(request.RequestId.Value, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => committed);
        voucherRepo.Setup(r => r.AddAsync(It.IsAny<HarvestVoucher>(), It.IsAny<CancellationToken>()))
            .Callback<HarvestVoucher, CancellationToken>((v, _) => committed = v)
            .Returns(Task.CompletedTask);
        var notifications = new Mock<INotificationService>();
        HarvestSizeConfiguration? configuration = null;
        FarmHarvestSizeVersion? newVersion = null;
        if (sizeChanged)
        {
            newVersion = new FarmHarvestSizeVersion
            {
                FarmId = areaId, Version = 1, SmallMinGram = 70, SmallMaxGram = 100,
                MediumMaxGram = 130, LargeMaxGram = 150, ExtraLargeMaxGram = 200
            };
            var configurations = new Mock<IRepository<FarmHarvestSizeVersion>>();
            configurations.Setup(repo => repo.FindAsync(
                    It.IsAny<System.Linq.Expressions.Expression<Func<FarmHarvestSizeVersion, bool>>>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(new[] { newVersion });
            _uow.Setup(x => x.FarmHarvestSizeVersions).Returns(configurations.Object);
            configuration = new HarvestSizeConfiguration(_uow.Object);
        }
        var service = Create(currentUser, notifications.Object, configuration);
        var weightHistory = new Mock<IRepository<CrabWeightHistory>>();
        weightHistory.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<CrabWeightHistory, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { new CrabWeightHistory { CrabId = crabId,
                WeightGram = sizeChanged ? 125 : 200, MeasuredAt = now.AddMinutes(-1) } });
        _uow.Setup(x => x.CrabWeightHistories).Returns(weightHistory.Object);
        var weightReviews = new Mock<IRepository<HarvestWeightReview>>();
        weightReviews.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<HarvestWeightReview, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<HarvestWeightReview>());
        _uow.Setup(x => x.HarvestWeightReviews).Returns(weightReviews.Object);
        if (newVersion is not null)
        {
            var failure = await Assert.ThrowsAsync<AppException>(
                () => service.CreateAsync(request with { SizeConfigVersion = 0 }));
            Assert.Equal(409, failure.StatusCode);
            frozenItems.Should().BeEmpty();
            request = request with { SizeConfigVersion = newVersion.Version };
        }
        if (expectFailure)
        {
            await Assert.ThrowsAsync<AppException>(
                () => service.CreateAsync(request));
            return;
        }

        if (asStaff)
        {
            notifications.Setup(n => n.NotifyAsync(NotificationTypeCodes.DirectHarvestRecorded,
                It.IsAny<string>(), null, areaId, null, null, It.IsAny<CancellationToken>(), null))
                .ThrowsAsync(new InvalidOperationException("Notification offline"));
            var outlier = request with { Lines = request.Lines.Select(l => l with { WeightGram = 11 }).ToArray() };
            var error = await Assert.ThrowsAsync<AppException>(() => service.CreateAsync(outlier));
            Assert.Equal(409, error.StatusCode);
            Assert.Contains("Manager duyệt", error.Message);
            Assert.Null(committed);
            Assert.Empty(frozenItems);
        }
        var expires = openLot.ExpiryDate;
        openLot.ExpiryDate = now.Date.AddDays(-2);
        (await Assert.ThrowsAsync<AppException>(() => service.CreateAsync(request))).StatusCode.Should().Be(409);
        openLot.ExpiryDate = expires;
        var moved = request with { Lines = request.Lines!.Select(l => l with { ExpectedBoxId = Guid.NewGuid() }).ToList() };
        (await Assert.ThrowsAsync<AppException>(() => service.CreateAsync(moved))).StatusCode.Should().Be(409);

        var result = await service.CreateAsync(request);
        committed.Should().NotBeNull();
        lineRepo.Setup(r => r.FindAsync(
            It.IsAny<System.Linq.Expressions.Expression<Func<HarvestLine, bool>>>(),
            It.IsAny<CancellationToken>())).ReturnsAsync(committed!.Lines.ToList());
        var replay = await service.CreateAsync(request);
        replay.Data!.Id.Should().Be(request.RequestId.Value);
        (await Assert.ThrowsAsync<AppException>(() => service.CreateAsync(request with { Notes = "changed" })))
            .StatusCode.Should().Be(409);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        result.Success.Should().BeTrue();
        result.Data!.VoucherCode.Should().StartWith("HAR-");
        result.Data.Lines.Should().ContainSingle().Which.Grade.Should().Be(sizeChanged ? "M" : "XXL");
        crab.Status.Should().Be(CrabStatus.Harvested);
        notifications.Verify(n => n.NotifyAsync(
            NotificationTypeCodes.DirectHarvestRecorded,
            It.Is<string>(message => message.Contains(result.Data.VoucherCode)),
            null, areaId, null, null, It.IsAny<CancellationToken>(), null),
            asStaff ? Times.Once() : Times.Never());
        moltRecords.Should().HaveCount(expectedMoltingRecords);
        frozenItems.Should().ContainSingle()
            .Which.StockState.Should().Be("PendingInbound");

        if (moltConfirmed)
        {
            var record = moltRecords.Should().ContainSingle().Subject;
            record.CrabId.Should().Be(crabId);
            record.Result.Should().Be("success");
            record.Source.Should().Be("harvest-direct");
            record.WeightAfterGram.Should().Be(250m);
            record.ShellLengthAfterMm.Should().Be(72m);
            record.ShellWidthAfterMm.Should().Be(61m);
            crab.MoltedAt.Should().Be(record.MoltTime);
        }
    }

    [Fact]
    public async Task Workflow_enforces_two_area_scope_self_approval_transitions_and_immutability()
    {
        var areaA = Guid.NewGuid();
        var areaB = Guid.NewGuid();
        var managerA = Guid.NewGuid();
        var staffA = Guid.NewGuid();
        var activeUser = managerA;
        _currentUser.SetupGet(service => service.IsAuthenticated).Returns(true);
        _currentUser.SetupGet(service => service.UserId).Returns(() => activeUser);

        var foreign = Voucher(areaB, staffA, HarvestStatus.PendingApproval);
        var selfApproval = Voucher(areaA, managerA, HarvestStatus.PendingApproval);
        var workflow = Voucher(areaA, staffA, HarvestStatus.PendingApproval);
        var rejected = Voucher(areaA, staffA, HarvestStatus.PendingApproval);
        var vouchers = new List<HarvestVoucher> { foreign, selfApproval, workflow, rejected };
        var lines = new List<HarvestLine>
        {
            new()
            {
                Id = Guid.NewGuid(),
                HarvestVoucherId = workflow.Id,
                WeightGram = 0,
                IsSoftshell = true
            }
        };
        var approvedLines = new List<HarvestApprovedLine>();
        var crab = new Crab { Id = Guid.NewGuid(), Status = CrabStatus.Alive, Condition = CrabCondition.Normal };
        var saves = 0;

        var voucherRepo = new Mock<IRepository<HarvestVoucher>>();
        voucherRepo.Setup(repo => repo.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => vouchers.SingleOrDefault(item => item.Id == id));
        voucherRepo.Setup(repo => repo.Update(It.IsAny<HarvestVoucher>()));
        voucherRepo.Setup(repo => repo.Remove(It.IsAny<HarvestVoucher>()))
            .Callback<HarvestVoucher>(item => vouchers.Remove(item));
        var lineRepo = new Mock<IRepository<HarvestLine>>();
        lineRepo.Setup(repo => repo.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<HarvestLine, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                System.Linq.Expressions.Expression<Func<HarvestLine, bool>> predicate,
                CancellationToken _) => lines.Where(predicate.Compile()).ToList());
        lineRepo.Setup(repo => repo.Remove(It.IsAny<HarvestLine>()))
            .Callback<HarvestLine>(item => lines.Remove(item));
        lineRepo.Setup(repo => repo.AddAsync(It.IsAny<HarvestLine>(), It.IsAny<CancellationToken>()))
            .Callback<HarvestLine, CancellationToken>((item, _) => lines.Add(item))
            .Returns(Task.CompletedTask);
        var approvedLineRepo = new Mock<IRepository<HarvestApprovedLine>>();
        approvedLineRepo.Setup(repo => repo.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<HarvestApprovedLine, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                System.Linq.Expressions.Expression<Func<HarvestApprovedLine, bool>> predicate,
                CancellationToken _) => approvedLines.Where(predicate.Compile()).ToList());
        approvedLineRepo.Setup(repo => repo.AddAsync(
                It.IsAny<HarvestApprovedLine>(), It.IsAny<CancellationToken>()))
            .Callback<HarvestApprovedLine, CancellationToken>((item, _) => approvedLines.Add(item))
            .Returns(Task.CompletedTask);
        var harvestHistories = new Mock<IRepository<CrabHarvestHistory>>();
        harvestHistories.Setup(repo => repo.AnyAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<CrabHarvestHistory, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);


        var administrator =
            CreateAdministrator(Guid.NewGuid());

        var manager = CreateManager(
            managerA,
            administrator.Id);

        manager.Username = "manager-a";
        manager.FullName = "Manager A";

        var staff = new AppUser
        {
            Id = staffA,
            Username = "staff-a",
            FullName = "Staff A",
            Role = UserRole.FarmStaff,
            IsActive = true,
            OwningFarmAdministratorId = administrator.Id
        };

        var ownedAreaA = CreateOwnedArea(
            areaA,
            administrator);

        ownedAreaA.Code = "AREA-A";
        ownedAreaA.Name = "Khu A";

        var ownedAreaB = CreateOwnedArea(
            areaB,
            administrator);

        ownedAreaB.Code = "AREA-B";
        ownedAreaB.Name = "Khu B";

        var frozenLots = new Mock<IRepository<FrozenLot>>();
        frozenLots.Setup(repo => repo.AnyAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<FrozenLot, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        _uow.Setup(unit => unit.HarvestVouchers).Returns(voucherRepo.Object);
        _uow.Setup(unit => unit.HarvestLines).Returns(lineRepo.Object);
        _uow.Setup(unit => unit.HarvestApprovedLines).Returns(approvedLineRepo.Object);
        _uow.Setup(u => u.OperationLogs).Returns(Mock.Of<IRepository<OperationLog>>());
        _uow.Setup(unit => unit.CrabHarvestHistories).Returns(harvestHistories.Object);

_uow.SetupAuthorizationGraph(
    users: new[]
    {
        administrator,
        manager,
        staff
    },
    areas: new[]
    {
        ownedAreaA,
        ownedAreaB
    },
    managers: new[]
    {
        CreateManagerAssignment(
            managerA,
            areaA,
            administrator.Id)
    },
    staff: new[]
    {
        new FarmStaffAssignment
        {
            Id = Guid.NewGuid(),
            StaffUserId = staffA,
            ManagerUserId = managerA,
            FarmingAreaId = areaA,
            AssignedByUserId = administrator.Id
        }
    });

        _uow.Setup(unit => unit.FrozenLots).Returns(frozenLots.Object);
        _uow.Setup(unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => saves++)
            .ReturnsAsync(1);
        var service = new HarvestService(
    _uow.Object,
    _currentUser.Object,
    new HarvestRecorder(_uow.Object, _currentUser.Object));

        var foreignAct = () => service.ApproveAsync(foreign.Id, new ApproveHarvestRequest());
        (await foreignAct.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(403);
        foreign.Status.Should().Be(HarvestStatus.PendingApproval);
        saves.Should().Be(0);

        var selfAct = () => service.ApproveAsync(selfApproval.Id, new ApproveHarvestRequest());
        (await selfAct.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(403);
        selfApproval.Status.Should().Be(HarvestStatus.PendingApproval);
        saves.Should().Be(0);

        activeUser = staffA;
        var earlyExecute = () => service.ExecuteAsync(
            workflow.Id,
            new ExecuteHarvestRequest([new HarvestLineRequest(null, 250, "M", true)]));
        (await earlyExecute.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(409);
        workflow.Status.Should().Be(HarvestStatus.PendingApproval);
        saves.Should().Be(0);

        activeUser = managerA;
        await service.ApproveAsync(workflow.Id, new ApproveHarvestRequest());
        workflow.Status.Should().Be(HarvestStatus.Approved);
        var savesAfterApproval = saves;
        var approveTwice = () => service.ApproveAsync(workflow.Id, new ApproveHarvestRequest());
        (await approveTwice.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(409);
        saves.Should().Be(savesAfterApproval);

        activeUser = staffA;
        await service.ExecuteAsync(
            workflow.Id,
            new ExecuteHarvestRequest([new HarvestLineRequest(null, 250, "M", true)]));
        workflow.Status.Should().Be(HarvestStatus.InProgress);

        activeUser = managerA;
        await service.ConfirmAsync(workflow.Id, new ConfirmHarvestRequest());
        workflow.Status.Should().Be(HarvestStatus.Completed);
        var savesAfterCompletion = saves;
        var confirmTwice = () => service.ConfirmAsync(workflow.Id, new ConfirmHarvestRequest());
        (await confirmTwice.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(409);
        var deleteCompleted = () => service.DeleteAsync(workflow.Id);
        (await deleteCompleted.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(409);
        saves.Should().Be(savesAfterCompletion);
        vouchers.Should().Contain(workflow);

        await service.RejectAsync(rejected.Id, new RejectHarvestRequest("Không đạt yêu cầu"));
        rejected.Status.Should().Be(HarvestStatus.Rejected);
        crab.Status.Should().Be(CrabStatus.Alive);
        crab.Condition.Should().Be(CrabCondition.Normal);
    }

    private static HarvestVoucher Voucher(Guid areaId, Guid createdBy, HarvestStatus status) =>
        new()
        {
            Id = Guid.NewGuid(),
            VoucherCode = $"HAR-{Guid.NewGuid():N}"[..12],
            FarmingAreaId = areaId,
            CreatedBy = createdBy,
            HarvestDate = DateTime.UtcNow,
            Status = status
        };
}

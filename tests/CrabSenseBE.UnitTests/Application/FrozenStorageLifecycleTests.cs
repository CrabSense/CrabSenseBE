using System.Linq.Expressions;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.FrozenStorage;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using FluentAssertions;
using Moq;
using CrabSenseBE.UnitTests;

namespace CrabSenseBE.UnitTests.Application;

public sealed class FrozenStorageLifecycleTests
{
    [Theory]
    [InlineData(HarvestStatus.PendingApproval)]
    [InlineData(HarvestStatus.Approved)]
    [InlineData(HarvestStatus.InProgress)]
    public async Task CreateFrozenLot_rejects_harvest_before_final_confirmation(
        HarvestStatus status)
    {
        var (service, uow, request) = Fixture(status);

        var act = () => service.CreateAsync(request);

        (await act.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(409);
        uow.Verify(unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreateFrozenLot_accepts_completed_harvest_in_assigned_area()
    {
        var (service, uow, request) = Fixture(HarvestStatus.Completed);

        var result = await service.CreateAsync(request);

        result.Success.Should().BeTrue();
        result.Data!.HarvestVoucherId.Should().Be(request.HarvestVoucherId);
        uow.Verify(unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Public_crab_traceability_returns_frozen_and_source_lot_codes()
    {
        var crabId = Guid.NewGuid();
        var crabLotId = Guid.NewGuid();

        var item = new FrozenCrabItem
        {
            CrabId = crabId,
            BarcodeValue = "FC-ABC123",
            LotCode = "FROZEN-LOT-01",
            CrabCode = "CRAB-0001",
            HarvestVoucherCode = "HAR-001",
            HarvestDate = new DateTime(2026, 11, 10, 0, 0, 0, DateTimeKind.Utc),
            FrozenDate = new DateTime(2026, 11, 11, 0, 0, 0, DateTimeKind.Utc),
            ExpiryDate = new DateTime(2027, 5, 11, 0, 0, 0, DateTimeKind.Utc),
            WeightGram = 250m,
            Grade = "M"
        };

        var crab = new Crab
        {
            Id = crabId,
            CrabLotId = crabLotId
        };

        var sourceLot = new CrabLot
        {
            Id = crabLotId,
            LotCode = "IMPORTED-LOT-09"
        };

        var items = new Mock<IRepository<FrozenCrabItem>>();
        items.Setup(repo => repo.FirstOrDefaultAsync(
                It.IsAny<Expression<Func<FrozenCrabItem, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(item);

        var crabs = new Mock<IRepository<Crab>>();
        crabs.Setup(repo => repo.GetByIdAsync(
                crabId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(crab);

        var crabLots = new Mock<IRepository<CrabLot>>();
        crabLots.Setup(repo => repo.GetByIdAsync(
                crabLotId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(sourceLot);

        var uow = new Mock<IUnitOfWork>();
        uow.Setup(unit => unit.FrozenCrabItems).Returns(items.Object);
        uow.Setup(unit => unit.Crabs).Returns(crabs.Object);
        uow.Setup(unit => unit.CrabLots).Returns(crabLots.Object);

        var currentUser = new Mock<ICurrentUserService>();
        var service = new FrozenStorageService(uow.Object, currentUser.Object, new Mock<INotificationService>().Object);

        var result = await service.GetPublicCrabTraceabilityByBarcodeAsync("fc-abc123");

        result.Success.Should().BeTrue();
        result.Data!.CrabCode.Should().Be("CRAB-0001");
        result.Data.FrozenLotCode.Should().Be("FROZEN-LOT-01");
        result.Data.SourceCrabLotCode.Should().Be("IMPORTED-LOT-09");
        result.Data.HarvestVoucherCode.Should().Be("HAR-001");
        result.Data.WeightGram.Should().Be(250m);
        result.Data.Grade.Should().Be("M");
    }

    [Fact]
    public async Task Staff_lot_barcode_lookup_returns_lot_in_assigned_area()
    {
        var staffId = Guid.NewGuid();
        var areaId = Guid.NewGuid();
        var lot = new FrozenLot
        {
            LotCode = "FZ-FROZEN-LOT-02",
            FarmingAreaId = areaId,
            Quantity = 20,
            WeightKg = 5m,
            Status = FrozenLotStatus.Available
        };

        var lots = new Mock<IRepository<FrozenLot>>();
        lots.Setup(repo => repo.FirstOrDefaultAsync(
                It.IsAny<Expression<Func<FrozenLot, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<FrozenLot, bool>> predicate, CancellationToken _) =>
                predicate.Compile()(lot) ? lot : null);

        var uow = new Mock<IUnitOfWork>();
        uow.Setup(unit => unit.FrozenLots).Returns(lots.Object);
        uow.SetupSingleAreaStaff(staffId, areaId);

        var currentUser = new Mock<ICurrentUserService>();
        currentUser.SetupGet(user => user.IsAuthenticated).Returns(true);
        currentUser.SetupGet(user => user.UserId).Returns(staffId);
        

        var service = new FrozenStorageService(uow.Object, currentUser.Object, new Mock<INotificationService>().Object);

        var result = await service.GetLotByBarcodeAsync("fz-frozen-lot-02");

        result.Success.Should().BeTrue();
        result.Data!.LotCode.Should().Be("FZ-FROZEN-LOT-02");
        result.Data.Quantity.Should().Be(20);
    }

    private static (
        FrozenStorageService Service,
        Mock<IUnitOfWork> Uow,
        CreateFrozenLotRequest Request) Fixture(HarvestStatus status)
    {
        var areaId = Guid.NewGuid();
        var voucherId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var harvestDate = DateTime.UtcNow.Date;
        var vouchers = new Mock<IRepository<HarvestVoucher>>();
        vouchers.Setup(repo => repo.GetByIdAsync(
                voucherId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HarvestVoucher
            {
                Id = voucherId,
                VoucherCode = "HAR-FROZEN",
                FarmingAreaId = areaId,
                HarvestDate = harvestDate,
                Status = status
            });
        var lots = new Mock<IRepository<FrozenLot>>();
        lots.Setup(repo => repo.AnyAsync(
                It.IsAny<Expression<Func<FrozenLot, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        lots.Setup(repo => repo.AddAsync(
                It.IsAny<FrozenLot>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var current = new Mock<ICurrentUserService>();
        current.SetupGet(service => service.IsAuthenticated).Returns(true);
        current.SetupGet(service => service.UserId).Returns(userId);
        var uow = new Mock<IUnitOfWork>();
        uow.Setup(unit => unit.HarvestVouchers).Returns(vouchers.Object);
        uow.Setup(unit => unit.FrozenLots).Returns(lots.Object);
        uow.SetupSingleAreaStaff(userId, areaId);
        uow.Setup(unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        var request = new CreateFrozenLotRequest(
            "FZ-COMPLETED",
            voucherId,
            harvestDate,
            harvestDate.AddMonths(6),
            0,
            "M",
            0,
            "Kho A",
            areaId);
        return (
            new FrozenStorageService(uow.Object, current.Object, new Mock<INotificationService>().Object),
            uow,
            request);
    }
}

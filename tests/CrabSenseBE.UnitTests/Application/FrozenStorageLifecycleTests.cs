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
    [Fact]
    public void Monthly_lot_rejects_new_inbound_at_Vietnam_month_boundary()
    {
        var lot = new FrozenLot
        {
            LotCode = "FZM-202612-TEST",
            FrozenDate = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
            IsOpenForInbound = true
        };
        var cutoff = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.FromHours(7));

        FrozenMonthPolicy.EnsureNewInbound(lot, cutoff.AddTicks(-1));
        var failure = Assert.Throws<AppException>(() => FrozenMonthPolicy.EnsureNewInbound(lot, cutoff));
        Assert.Equal(409, failure.StatusCode);

        lot.IsOpenForInbound = false;
        Assert.Throws<AppException>(() => FrozenMonthPolicy.EnsureNewInbound(lot, cutoff.AddTicks(-1)));
    }

    [Fact]
    public async Task CreateFrozenLot_generates_code_dates_and_empty_unlinked_inventory()
    {
        var areaId = Guid.NewGuid();
        FrozenLot? addedLot = null;

        var lots = new Mock<IRepository<FrozenLot>>();
        lots.Setup(repo => repo.AnyAsync(
                It.IsAny<Expression<Func<FrozenLot, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        lots.Setup(repo => repo.AddAsync(
                It.IsAny<FrozenLot>(),
                It.IsAny<CancellationToken>()))
            .Callback<FrozenLot, CancellationToken>((lot, _) => addedLot = lot)
            .Returns(Task.CompletedTask);

        var uow = new Mock<IUnitOfWork>();
        uow.Setup(unit => unit.FrozenLots).Returns(lots.Object);
        var cabinets = new Mock<IRepository<FrozenCabinet>>();
        cabinets.Setup(repo => repo.FindAsync(It.IsAny<Expression<Func<FrozenCabinet, bool>>>(),
            It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FrozenCabinet>());
        uow.Setup(unit => unit.FrozenCabinets).Returns(cabinets.Object);
        var bins = new Mock<IRepository<FrozenBin>>();
        bins.Setup(repo => repo.FindAsync(It.IsAny<Expression<Func<FrozenBin, bool>>>(),
            It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FrozenBin>());
        uow.Setup(unit => unit.FrozenBins).Returns(bins.Object);
        var items = new Mock<IRepository<FrozenCrabItem>>();
        items.Setup(repo => repo.FindAsync(It.IsAny<Expression<Func<FrozenCrabItem, bool>>>(),
            It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FrozenCrabItem>());
        uow.Setup(unit => unit.FrozenCrabItems).Returns(items.Object);
        var areas = new Mock<IRepository<FarmingArea>>();
        areas.Setup(repo => repo.Query()).Returns(Array.Empty<FarmingArea>().AsQueryable());
        uow.Setup(unit => unit.FarmingAreas).Returns(areas.Object);
        uow.Setup(unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        var request = new CreateFrozenLotRequest(
            FarmingAreaId: areaId,
            StorageLocation: "  Kho A  ",
            IsOpenForInbound: true,
            CapacityKg: 10.5m);

        // Dùng unscoped test mode để tập trung kiểm tra logic tạo lô,
        // không kiểm tra phân quyền khu trong test này.
        var service = new FrozenStorageService(
            uow.Object,
            null!,
            Mock.Of<INotificationService>());

        var beforeCreate = DateTime.UtcNow;
        var result = await service.CreateAsync(request);
        var afterCreate = DateTime.UtcNow;

        result.Success.Should().BeTrue();
        result.Data.Should().NotBeNull();

        addedLot.Should().NotBeNull();
        var lot = addedLot!;
        lot.LotCode.Should().MatchRegex(@"^FZM-\d{6}-[A-F0-9]{28}$");
        lot.FarmingAreaId.Should().Be(areaId);
        lot.HarvestVoucherId.Should().BeNull();
        lot.Grade.Should().BeNull();
        lot.Quantity.Should().Be(0);
        lot.WeightKg.Should().Be(0);
        lot.CapacityKg.Should().BeNull();
        result.Data!.CapacityKg.Should().BeNull();
        lot.Status.Should().Be(FrozenLotStatus.Available);
        lot.StorageLocation.Should().BeNull();
        lot.IsOpenForInbound.Should().BeTrue();

        lot.FrozenDate.Should().BeOneOf(
            FrozenMonthPolicy.StartOfMonth(FrozenLotExpiry.BusinessDate(beforeCreate)),
            FrozenMonthPolicy.StartOfMonth(FrozenLotExpiry.BusinessDate(afterCreate)));
        lot.ExpiryDate.Should().Be(lot.FrozenDate.AddMonths(6));

        result.Data!.LotCode.Should().Be(lot.LotCode);
        result.Data.FrozenDate.Should().Be(lot.FrozenDate);
        result.Data.ExpiryDate.Should().Be(lot.ExpiryDate);

        uow.Verify(
            unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Once);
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

        foreach (var state in new[] { "PendingInbound", "Legacy" })
        {
            item.StockState = state;
            var denied = await Assert.ThrowsAsync<AppException>(
                () => service.GetPublicCrabTraceabilityByBarcodeAsync("fc-abc123"));
            Assert.Equal(404, denied.StatusCode);
        }
        item.StockState = "Available";
        var result = await service.GetPublicCrabTraceabilityByBarcodeAsync("fc-abc123");
        Assert.Equal(item.ExpiryDate, result.Data!.ExpiryDate);
        item.StockState = "Dispatched";
        Assert.True((await service.GetPublicCrabTraceabilityByBarcodeAsync("fc-abc123")).Success);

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
}

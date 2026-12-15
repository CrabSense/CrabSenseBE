using System.Linq.Expressions;
using CrabSenseBE.Application.DTOs.Reports;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using FluentAssertions;
using Moq;

namespace CrabSenseBE.UnitTests.Application;

public class InventoryReportCrabLotFilterTests
{
    [Fact]
    public async Task Report_WithCrabLotFilter_CountsOnlyMatchingItemsInMixedFrozenLot()
    {
        var selectedCrabLotId = Guid.NewGuid();
        var otherCrabLotId = Guid.NewGuid();
        var frozenLotId = Guid.NewGuid();
        var asOfDate = new DateTime(2026, 10, 15);
        var expiryDate = asOfDate.AddDays(10);

        var selectedCrab1 = new Crab
        {
            Id = Guid.NewGuid(),
            CrabLotId = selectedCrabLotId,
            Code = "CRAB-A1"
        };

        var selectedCrab2 = new Crab
        {
            Id = Guid.NewGuid(),
            CrabLotId = selectedCrabLotId,
            Code = "CRAB-A2"
        };

        var otherLotCrab = new Crab
        {
            Id = Guid.NewGuid(),
            CrabLotId = otherCrabLotId,
            Code = "CRAB-B1"
        };

        var frozenLot = new FrozenLot
        {
            Id = frozenLotId,
            LotCode = "FROZEN-MIXED-01",
            FrozenDate = asOfDate,
            ExpiryDate = expiryDate,
            WeightKg = 6m,
            Quantity = 3,
            Grade = "L",
            Status = FrozenLotStatus.Available
        };

        var frozenItems = new List<FrozenCrabItem>
        {
            new()
            {
                Id = Guid.NewGuid(),
                FrozenLotId = frozenLotId,
                CrabId = selectedCrab1.Id,
                LotCode = frozenLot.LotCode,
                FrozenDate = asOfDate,
                ExpiryDate = expiryDate,
                WeightGram = 1700m,
                Grade = "M"
            },
            new()
            {
                Id = Guid.NewGuid(),
                FrozenLotId = frozenLotId,
                CrabId = selectedCrab2.Id,
                LotCode = frozenLot.LotCode,
                FrozenDate = asOfDate,
                ExpiryDate = expiryDate,
                WeightGram = 2100m,
                Grade = "S"
            },
            new()
            {
                Id = Guid.NewGuid(),
                FrozenLotId = frozenLotId,
                CrabId = otherLotCrab.Id,
                LotCode = frozenLot.LotCode,
                FrozenDate = asOfDate,
                ExpiryDate = expiryDate,
                WeightGram = 2200m,
                Grade = "L"
            }
        };

        var uow = CreateUnitOfWork(
            frozenLots: new[] { frozenLot },
            crabs: new[] { selectedCrab1, selectedCrab2 },
            frozenItems,
            crabLotExists: true);

        var service = new InventoryReportService(uow.Object);

        var result = await service.GetInventoryReportAsync(
            new InventoryReportFilterDto(
                AsOfDate: asOfDate,
                ExpiryWarningDays: 30,
                CrabLotId: selectedCrabLotId));

        // Chỉ 2 cua thuộc lô nhập đã chọn được tính,
        // dù cả 3 cua nằm chung trong một lô cấp đông.
        result.TotalInventoryLots.Should().Be(1);
        result.TotalInventoryQuantity.Should().Be(2);
        result.TotalInventoryWeightKg.Should().Be(3.8m);

        result.AvailableLots.Should().BeNull();
        result.ReservedLots.Should().BeNull();
        result.ShippedLots.Should().BeNull();
        result.HistoricalStatusDataStatus.Should().StartWith("NeedsReview");
        result.ExpiredLots.Should().Be(0);

        // Grade và khối lượng được lấy từ các item phù hợp,
        // không lấy grade/tổng khối lượng của toàn lô đông.
        result.ByGrade.Should().HaveCount(2);
        result.ByGrade.Should().ContainSingle(x => x.Grade == "M")
            .Which.WeightKg.Should().Be(1.7m);
        result.ByGrade.Should().ContainSingle(x => x.Grade == "S")
            .Which.WeightKg.Should().Be(2.1m);
        result.ByGrade.Should().NotContain(x => x.Grade == "L");

        // Cảnh báo và xu hướng cũng chỉ tính hai cua thuộc lô đã chọn.
        result.ExpiryAlerts.Sum(x => x.Quantity).Should().Be(2);
        result.ExpiryAlerts.Sum(x => x.WeightKg).Should().Be(3.8m);

        result.Trend.Should().ContainSingle();
        result.Trend.Single().Quantity.Should().Be(2);
        result.Trend.Single().WeightKg.Should().Be(3.8m);
        result.Trend.Single().LotCount.Should().Be(1);
    }

    [Fact]
    public async Task CurrentReport_WithSourceLotFilter_CountsOnlyAvailableBarcodes()
    {
        var selectedLotId = Guid.NewGuid();
        var today = DateTime.UtcNow.Date;
        var mixed = new FrozenLot
        {
            LotCode = "FZ-MIXED", FrozenDate = today.AddDays(-7),
            ExpiryDate = today.AddDays(10), Status = FrozenLotStatus.Available,
            Quantity = 1, WeightKg = 1.7m
        };
        var reserved = new FrozenLot
        {
            LotCode = "FZ-RESERVED", FrozenDate = today.AddDays(-5),
            ExpiryDate = today.AddDays(10), Status = FrozenLotStatus.Reserved,
            Quantity = 1, WeightKg = 2.2m
        };
        var expired = new FrozenLot
        {
            LotCode = "FZ-EXPIRED", FrozenDate = today.AddDays(-20),
            ExpiryDate = today.AddDays(-2), Status = FrozenLotStatus.Expired,
            Quantity = 1, WeightKg = 0.9m
        };
        var sourceCrabs = Enumerable.Range(0, 6)
            .Select(_ => new Crab { CrabLotId = selectedLotId })
            .ToArray();

        // Lô Reserved có tồn thật từ nguồn khác; barcode của nguồn đang lọc đã xuất.
        var items = new[]
        {
            Item(mixed, sourceCrabs[0].Id, "Available", 1700m, "M"),
            Item(mixed, sourceCrabs[1].Id, "PendingInbound", 2100m, "S"),
            Item(mixed, sourceCrabs[2].Id, "Dispatched", 1800m, "S"),
            Item(mixed, sourceCrabs[3].Id, "Unverified", 1500m, "S"),
            Item(reserved, sourceCrabs[4].Id, "Dispatched", 1900m, "S"),
            Item(reserved, Guid.NewGuid(), "Available", 2200m, "L"),
            Item(expired, sourceCrabs[5].Id, "Available", 900m, "L")
        };
        var uow = CreateUnitOfWork([mixed, reserved, expired], sourceCrabs, items, crabLotExists: true);
        var result = await new InventoryReportService(uow.Object)
            .GetInventoryReportAsync(new InventoryReportFilterDto(null, 30, CrabLotId: selectedLotId));

        result.TotalInventoryLots.Should().Be(1);
        result.TotalInventoryQuantity.Should().Be(1);
        result.TotalInventoryWeightKg.Should().Be(1.7m);
        result.AvailableLots.Should().Be(1);
        result.ReservedLots.Should().Be(0);
        result.ExpiredLots.Should().Be(1);
        result.ByGrade.Should().ContainSingle().Which.WeightKg.Should().Be(1.7m);
        result.Trend.Should().ContainSingle().Which.Quantity.Should().Be(1);
        result.ExpiryAlerts.Should().HaveCount(2);
        result.ExpiryAlerts.Sum(alert => alert.Quantity).Should().Be(2);
        result.ExpiryAlerts.Sum(alert => alert.WeightKg).Should().Be(2.6m);
        result.ExpiryAlerts.Should().Contain(alert => alert.LotCode == expired.LotCode);

        static FrozenCrabItem Item(FrozenLot lot, Guid crabId, string status, decimal weight, string grade) =>
            new()
            {
                FrozenLotId = lot.Id, CrabId = crabId, LotCode = lot.LotCode,
                FrozenDate = lot.FrozenDate, ExpiryDate = lot.ExpiryDate,
                StockState = status, WeightGram = weight, Grade = grade
            };
    }

    [Fact]
    public async Task Report_WithoutCrabLotFilter_PreservesFrozenLotTotals()
    {
        var frozenLot = new FrozenLot
        {
            Id = Guid.NewGuid(),
            LotCode = "FROZEN-MIXED-01",
            FrozenDate = new DateTime(2026, 10, 15),
            ExpiryDate = new DateTime(2026, 12, 15),
            WeightKg = 6m,
            Quantity = 3,
            Grade = "L",
            Status = FrozenLotStatus.Available
        };

        var uow = CreateUnitOfWork(
            frozenLots: new[] { frozenLot });

        var service = new InventoryReportService(uow.Object);

        var result = await service.GetInventoryReportAsync(
            new InventoryReportFilterDto(
                AsOfDate: new DateTime(2026, 10, 15),
                ExpiryWarningDays: 30));

        // Không chọn lô nhập thì giữ cách tính cũ từ FrozenLot.
        result.TotalInventoryLots.Should().Be(1);
        result.TotalInventoryQuantity.Should().Be(3);
        result.TotalInventoryWeightKg.Should().Be(6m);

        result.ByGrade.Should().ContainSingle();
        result.ByGrade.Single().Grade.Should().Be("L");
        result.ByGrade.Single().Quantity.Should().Be(3);
        result.ByGrade.Single().WeightKg.Should().Be(6m);

        result.Trend.Should().ContainSingle();
        result.Trend.Single().Quantity.Should().Be(3);
        result.Trend.Single().WeightKg.Should().Be(6m);
    }

    [Theory]
    [InlineData(FrozenLotStatus.Available)]
    [InlineData(FrozenLotStatus.Expired)]
    public async Task HistoricalReport_UsesVerifiedOpeningAndOnlyMovementsBeforeCutoff(
        FrozenLotStatus currentStatus)
    {
        var asOf = new DateTime(2026, 10, 15);
        var lot = new FrozenLot
        {
            Id = Guid.NewGuid(),
            LotCode = "FROZEN-HISTORY",
            FrozenDate = asOf.AddDays(-10),
            ExpiryDate = asOf.AddMonths(2),
            Quantity = 7,
            WeightKg = 7m,
            Grade = "L",
            Status = currentStatus
        };
        var uow = CreateUnitOfWork(new[] { lot });
        var openingRepo = new Mock<IRepository<FrozenInventoryOpeningBalance>>();
        openingRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new FrozenInventoryOpeningBalance
                {
                    FrozenLotId = lot.Id,
                    OpeningDate = asOf.AddDays(-5),
                    OpeningQuantity = 10,
                    OpeningWeightKg = 10m,
                    VerificationStatus = FrozenOpeningBalanceVerificationStatus.Verified
                }
            });
        var adjustmentRepo = new Mock<IRepository<FrozenInventoryAdjustment>>();
        adjustmentRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new FrozenInventoryAdjustment
                {
                    FrozenLotId = lot.Id,
                    QuantityDelta = -3,
                    WeightDeltaKg = -3m,
                    CreatedAt = asOf.AddDays(1)
                }
            });
        uow.Setup(x => x.FrozenInventoryOpeningBalances).Returns(openingRepo.Object);
        uow.Setup(x => x.FrozenInventoryAdjustments).Returns(adjustmentRepo.Object);

        var result = await new InventoryReportService(uow.Object)
            .GetInventoryReportAsync(new InventoryReportFilterDto(asOf, 30));

        result.TotalInventoryQuantity.Should().Be(10);
        result.TotalInventoryWeightKg.Should().Be(10m);
        result.DataStatus.Should().Be("NeedsReview");
        result.AvailableLots.Should().BeNull();
        result.ReservedLots.Should().BeNull();
        result.ShippedLots.Should().BeNull();
    }

    [Fact]
    public async Task HistoricalCrabLotFilter_UsesLedgerTotal_NotCurrentItemSnapshots()
    {
        var asOf = new DateTime(2026, 10, 15);
        var sourceLotId = Guid.NewGuid();
        var frozenLot = new FrozenLot
        {
            Id = Guid.NewGuid(),
            LotCode = "FROZEN-SOURCE-A",
            FrozenDate = asOf.AddDays(-10),
            ExpiryDate = asOf.AddMonths(1),
            Quantity = 1,
            WeightKg = 2m,
            Status = FrozenLotStatus.Available
        };
        var crabs = Enumerable.Range(0, 3)
            .Select(_ => new Crab
            {
                Id = Guid.NewGuid(),
                CrabLotId = sourceLotId
            })
            .ToArray();
        var items = crabs.Select(crab => new FrozenCrabItem
        {
            Id = Guid.NewGuid(),
            FrozenLotId = frozenLot.Id,
            CrabId = crab.Id,
            FrozenDate = asOf.AddDays(-10),
            ExpiryDate = frozenLot.ExpiryDate,
            WeightGram = 2000m,
            Grade = "L",
            LotCode = frozenLot.LotCode
        }).ToArray();
        var uow = CreateUnitOfWork(
            new[] { frozenLot }, crabs, items, crabLotExists: true);
        var opening = new Mock<IRepository<FrozenInventoryOpeningBalance>>();
        opening.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new FrozenInventoryOpeningBalance
                {
                    FrozenLotId = frozenLot.Id,
                    OpeningDate = asOf.AddDays(-5),
                    OpeningQuantity = 2,
                    OpeningWeightKg = 4m,
                    VerificationStatus = FrozenOpeningBalanceVerificationStatus.Verified
                }
            });
        var adjustments = new Mock<IRepository<FrozenInventoryAdjustment>>();
        adjustments.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FrozenInventoryAdjustment>());
        uow.Setup(x => x.FrozenInventoryOpeningBalances).Returns(opening.Object);
        uow.Setup(x => x.FrozenInventoryAdjustments).Returns(adjustments.Object);

        var result = await new InventoryReportService(uow.Object)
            .GetInventoryReportAsync(new InventoryReportFilterDto(
                asOf, 30, sourceLotId));

        result.TotalInventoryQuantity.Should().Be(2);
        result.TotalInventoryWeightKg.Should().Be(4m);
        result.AvailableLots.Should().BeNull();
        result.ReservedLots.Should().BeNull();
        result.ShippedLots.Should().BeNull();
        result.DataStatus.Should().Be("NeedsReview");
        result.ByGrade.Should().ContainSingle(x => x.Grade == "NeedsReview");
    }

    private static Mock<IUnitOfWork> CreateUnitOfWork(
        IEnumerable<FrozenLot> frozenLots,
        IEnumerable<Crab>? crabs = null,
        IEnumerable<FrozenCrabItem>? frozenItems = null,
        bool crabLotExists = false)
    {
        var uow = new Mock<IUnitOfWork>();

        var frozenLotRepository = new Mock<IRepository<FrozenLot>>();
        frozenLotRepository
            .Setup(repository =>
                repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(frozenLots);

        uow.Setup(unit => unit.FrozenLots)
            .Returns(frozenLotRepository.Object);

        if (crabs is not null)
        {
            var crabRepository = new Mock<IRepository<Crab>>();
            crabRepository
                .Setup(repository => repository.FindAsync(
                    It.IsAny<Expression<Func<Crab, bool>>>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(crabs);

            uow.Setup(unit => unit.Crabs)
                .Returns(crabRepository.Object);
        }

        if (frozenItems is not null)
        {
            var frozenItemRepository =
                new Mock<IRepository<FrozenCrabItem>>();

            frozenItemRepository
                .Setup(repository => repository.FindAsync(
                    It.IsAny<Expression<Func<FrozenCrabItem, bool>>>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(frozenItems);

            uow.Setup(unit => unit.FrozenCrabItems)
                .Returns(frozenItemRepository.Object);
        }

        if (crabs is not null)
        {
            var crabLotRepository = new Mock<IRepository<CrabLot>>();
            crabLotRepository
                .Setup(repository => repository.AnyAsync(
                    It.IsAny<Expression<Func<CrabLot, bool>>>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(crabLotExists);

            uow.Setup(unit => unit.CrabLots)
                .Returns(crabLotRepository.Object);
        }

        return uow;
    }
}

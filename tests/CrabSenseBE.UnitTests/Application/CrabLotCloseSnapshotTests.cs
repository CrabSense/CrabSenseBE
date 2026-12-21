using System.Linq.Expressions;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.DTOs.Reports;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using FluentAssertions;
using Moq;

namespace CrabSenseBE.UnitTests.Application;

public sealed class CrabLotCloseSnapshotTests
{
    [Fact]
    public async Task Close_empty_lot_succeeds_with_zero_snapshot_and_expected_unstocked_count()
    {
        var stockedAt = DateTime.UtcNow.AddDays(-2);
        var lot = Lot(stockedAt, quantity: 10, deadOnArrival: 2);

        lot.Status = CrabLotStatuses.Allocating;

        var fixture = Fixture(lot);

        var result = await fixture.Service.CloseLotAsync(
            lot.Id, new CloseCrabLotRequest(ClosedAt: stockedAt.AddDays(1)));

        lot.Status.Should().Be(CrabLotStatuses.Allocating);
        lot.ClosedAt.Should().Be(stockedAt.AddDays(1));

        result.Data!.Status.Should().Be("Closed");

        result.Data.WorkflowStatus.Should()
            .Be(CrabLotStatuses.Allocating);

        result.Data!.RegisteredCountAtClose.Should().Be(0);
        result.Data.AliveCountAtClose.Should().Be(0);
        result.Data.UnmoltedCountAtClose.Should().Be(0);
        result.Data.MoltedCountAtClose.Should().Be(0);
        result.Data.HarvestedCountAtClose.Should().Be(0);
        result.Data.DeadCountAtClose.Should().Be(0);
        result.Data.MissingCountAtClose.Should().Be(0);
        result.Data.UnstockedCountAtClose.Should().Be(8);
        lot.CloseDisposition.Should().BeNull();
        fixture.Uow.Verify(
            unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Close_separates_missing_from_dead_and_preserves_snapshot()
    {
        var stockedAt = DateTime.UtcNow.AddDays(-2);
        var lot = Lot(stockedAt, quantity: 3);
        var missing = Crab(lot.Id, CrabStatus.Missing);
        var fixture = Fixture(lot, [missing, Crab(lot.Id, CrabStatus.Dead)]);
        var result = await fixture.Service.CloseLotAsync(lot.Id,
            new CloseCrabLotRequest(ClosedAt: stockedAt.AddDays(1)));
        result.Data!.MissingCountAtClose.Should().Be(1);
        result.Data.DeadCountAtClose.Should().Be(1);
        result.Data.RegisteredCountAtClose.Should().Be(2);
        result.Data.UnstockedCountAtClose.Should().Be(1);
        missing.Status = CrabStatus.Alive;
        lot.MissingCountAtClose.Should().Be(1);
    }

    [Fact]
    public async Task Living_unmolted_requires_disposition_but_dead_unmolted_does_not_count()
    {
        var stockedAt = DateTime.UtcNow.AddDays(-2);
        var lot = Lot(stockedAt, quantity: 6);
        var aliveWithMoltingHistory = Crab(lot.Id, CrabStatus.Alive);
        var crabs = new List<Crab>
        {
            aliveWithMoltingHistory,
            Crab(lot.Id, CrabStatus.Molting),
            Crab(lot.Id, CrabStatus.Quarantined),
            Crab(lot.Id, CrabStatus.Dead),
            Crab(lot.Id, CrabStatus.Harvested, stockedAt.AddHours(2)),
            Crab(lot.Id, CrabStatus.Sold, stockedAt.AddHours(3))
        };
        var fixture = Fixture(lot, crabs,
        [
            new MoltingRecord
            {
                CrabId = aliveWithMoltingHistory.Id,
                Result = "success",
                MoltTime = stockedAt.AddHours(4)
            }
        ]);

        var rejected = () => fixture.Service.CloseLotAsync(
            lot.Id, new CloseCrabLotRequest(ClosedAt: stockedAt.AddDays(1)));

        var error = await rejected.Should().ThrowAsync<AppException>();
        error.Which.StatusCode.Should().Be(400);
        lot.ClosedAt.Should().BeNull();
        lot.RegisteredCountAtClose.Should().BeNull();
        fixture.Uow.Verify(
            unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);

        var result = await fixture.Service.CloseLotAsync(
            lot.Id,
            new CloseCrabLotRequest(
                "Theo dõi hai con còn sống chưa lột",
                stockedAt.AddDays(1)));

        result.Data!.RegisteredCountAtClose.Should().Be(6);
        result.Data.AliveCountAtClose.Should().Be(3);
        result.Data.UnmoltedCountAtClose.Should().Be(2);
        result.Data.MoltedCountAtClose.Should().Be(3);
        result.Data.HarvestedCountAtClose.Should().Be(2);
        result.Data.DeadCountAtClose.Should().Be(1);
        result.Data.UnstockedCountAtClose.Should().Be(0);
        crabs.Single(crab => crab.Status == CrabStatus.Dead).Status.Should().Be(CrabStatus.Dead);
    }

    [Fact]
    public async Task Close_before_stocked_date_and_second_close_are_rejected_without_changes()
    {
        var stockedAt = DateTime.UtcNow.AddDays(-2);
        var missingStockedAtLot = Lot(stockedAt, quantity: 1);
        missingStockedAtLot.StockedAt = null;
        var missingStockedAtFixture = Fixture(missingStockedAtLot);

        var missingStart = () => missingStockedAtFixture.Service.CloseLotAsync(
            missingStockedAtLot.Id, new CloseCrabLotRequest());

        var missingStartError = await missingStart.Should().ThrowAsync<AppException>();
        missingStartError.Which.StatusCode.Should().Be(400);
        missingStockedAtLot.ClosedAt.Should().BeNull();
        missingStockedAtFixture.Uow.Verify(
            unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);

        var lot = Lot(stockedAt, quantity: 1);
        var fixture = Fixture(lot);

        var invalidDate = () => fixture.Service.CloseLotAsync(
            lot.Id, new CloseCrabLotRequest(ClosedAt: stockedAt.AddTicks(-1)));

        var dateError = await invalidDate.Should().ThrowAsync<AppException>();
        dateError.Which.StatusCode.Should().Be(400);
        lot.ClosedAt.Should().BeNull();
        fixture.Uow.Verify(
            unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);

        var closedAt = stockedAt.AddDays(1);
        await fixture.Service.CloseLotAsync(
            lot.Id, new CloseCrabLotRequest(ClosedAt: closedAt));
        var savesAfterClose = fixture.SaveCount;

        var secondClose = () => fixture.Service.CloseLotAsync(
            lot.Id, new CloseCrabLotRequest(ClosedAt: closedAt.AddDays(1)));

        var closeError = await secondClose.Should().ThrowAsync<AppException>();
        closeError.Which.StatusCode.Should().Be(409);
        lot.ClosedAt.Should().Be(closedAt);
        fixture.SaveCount.Should().Be(savesAfterClose);
    }

    [Fact]
    public async Task Close_snapshot_and_closed_at_do_not_change_with_later_crab_updates()
    {
        var stockedAt = DateTime.UtcNow.AddDays(-2);
        var closedAt = stockedAt.AddDays(1);
        var lot = Lot(stockedAt, quantity: 3);
        var living = Crab(lot.Id, CrabStatus.Alive, stockedAt.AddHours(1));
        var dead = Crab(lot.Id, CrabStatus.Dead);
        var crabs = new List<Crab> { living, dead };
        var fixture = Fixture(lot, crabs);

        await fixture.Service.CloseLotAsync(
            lot.Id, new CloseCrabLotRequest(ClosedAt: closedAt));
        living.Status = CrabStatus.Dead;
        living.MoltedAt = null;
        crabs.Add(Crab(lot.Id, CrabStatus.Alive));

        var read = await fixture.Service.GetLotByIdAsync(lot.Id);

        read.Data!.ClosedAt.Should().Be(closedAt);
        read.Data.PlacedCount.Should().Be(2);
        read.Data.RegisteredCountAtClose.Should().Be(2);
        read.Data.AliveCountAtClose.Should().Be(1);
        read.Data.UnmoltedCountAtClose.Should().Be(0);
        read.Data.MoltedCountAtClose.Should().Be(1);
        read.Data.DeadCountAtClose.Should().Be(1);
        read.Data.UnstockedCountAtClose.Should().Be(1);

        var report = await new SurvivalRateReportService(fixture.Uow.Object, currentUser: null)
            .GetSurvivalRateReportAsync(
                new SurvivalRateFilterDto(null, null, null, lot.Id));
        report.TotalCrabs.Should().Be(2);
        report.AliveCrabs.Should().Be(1);
        report.DeadCrabs.Should().Be(1);
        report.HarvestedCrabs.Should().Be(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Close_rejects_open_harvest_reservation(bool assignment)
    {
        var lot = Lot(DateTime.UtcNow.AddDays(-2), 1);
        var crab = Crab(lot.Id, CrabStatus.Alive);
        var fixture = Fixture(lot, [crab]);
        var voucher = new HarvestVoucher { Id = Guid.NewGuid(), Status = HarvestStatus.InProgress };
        if (assignment)
        {
            var repo = new Mock<IRepository<HarvestAssignmentLine>>();
            repo.Setup(r => r.AnyAsync(It.IsAny<Expression<Func<HarvestAssignmentLine, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Expression<Func<HarvestAssignmentLine, bool>> predicate, CancellationToken _) =>
                    predicate.Compile()(new HarvestAssignmentLine { CrabId = crab.Id, Status = HarvestAssignmentLineStatus.InProgress }));
            fixture.Uow.Setup(u => u.HarvestAssignmentLines).Returns(repo.Object);
        }
        else
        {
            var lines = new Mock<IRepository<HarvestLine>>();
            lines.Setup(r => r.FindAsync(It.IsAny<Expression<Func<HarvestLine, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Expression<Func<HarvestLine, bool>> predicate, CancellationToken _) =>
                    new[] { new HarvestLine { CrabId = crab.Id, HarvestVoucherId = voucher.Id } }.Where(predicate.Compile()));
            fixture.Uow.Setup(u => u.HarvestLines).Returns(lines.Object);
            var vouchers = new Mock<IRepository<HarvestVoucher>>();
            vouchers.Setup(r => r.AnyAsync(It.IsAny<Expression<Func<HarvestVoucher, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Expression<Func<HarvestVoucher, bool>> predicate, CancellationToken _) => predicate.Compile()(voucher));
            fixture.Uow.Setup(u => u.HarvestVouchers).Returns(vouchers.Object);
        }
        var action = () => fixture.Service.CloseLotAsync(lot.Id, new CloseCrabLotRequest("Tiếp tục theo dõi"));
        (await action.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(409);
        lot.ClosedAt.Should().BeNull();
        fixture.SaveCount.Should().Be(0);
    }

    private static CrabLot Lot(DateTime stockedAt, int quantity, int deadOnArrival = 0) =>
        new()
        {
            Id = Guid.NewGuid(),
            LotCode = "LOT-CLOSE",
            Name = "Lô đóng",
            Quantity = quantity,
            DeadOnArrival = deadOnArrival,
            StockedAt = stockedAt,
            ImportDate = stockedAt.AddDays(-1)
        };

    private static Crab Crab(Guid lotId, CrabStatus status, DateTime? moltedAt = null) =>
        new()
        {
            Id = Guid.NewGuid(),
            CrabLotId = lotId,
            Code = Guid.NewGuid().ToString("N"),
            Status = status,
            MoltedAt = moltedAt
        };

    private static CloseFixture Fixture(
        CrabLot lot,
        List<Crab>? crabs = null,
        IReadOnlyList<MoltingRecord>? moltingRecords = null)
    {
        crabs ??= new List<Crab>();
        moltingRecords ??= Array.Empty<MoltingRecord>();
        var uow = new Mock<IUnitOfWork>();
        uow.Setup(x => x.CrabLotAreaInspections)
            .Returns(AuthorizationFixtureExtensions.AuthorizationRepository(() => Array.Empty<CrabLotAreaInspection>()).Object);
        uow.SetupSerializableExecution<
    ApiResponse<CrabLotDto>>();

        // Existing closure snapshot scenarios operate on
        // legacy lots without canonical inspection assignments.
        var inspectionAssignments =
            new Mock<IRepository<CrabLotInspectionAssignment>>();

        inspectionAssignments
            .Setup(repository => repository.AnyAsync(
                It.IsAny<Expression<
                    Func<CrabLotInspectionAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        uow.Setup(unit => unit.CrabLotInspectionAssignments)
            .Returns(inspectionAssignments.Object);

        // Legacy closure scenarios do not contain
        // canonical stocking assignments.
        var stockingAssignments =
            new Mock<IRepository<CrabLotStockingAssignment>>();

        stockingAssignments
            .Setup(repository => repository.FindAsync(
                It.IsAny<Expression<
                    Func<CrabLotStockingAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                Array.Empty<CrabLotStockingAssignment>());

        uow.Setup(unit => unit.CrabLotStockingAssignments)
            .Returns(stockingAssignments.Object);

// Legacy closure fixtures contain no canonical stocking summaries.
var stockingSummaries =
    new Mock<IRepository<CrabLotStockingSummary>>();

stockingSummaries
    .Setup(repository => repository.AnyAsync(
        It.IsAny<System.Linq.Expressions.Expression<
            Func<CrabLotStockingSummary, bool>>>(),
        It.IsAny<CancellationToken>()))
    .ReturnsAsync(false);

uow.Setup(unit => unit.CrabLotStockingSummaries)
    .Returns(stockingSummaries.Object);

        var lots = new Mock<IRepository<CrabLot>>();
        lots.Setup(repo => repo.GetByIdAsync(lot.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(lot);
        lots.Setup(repo => repo.Update(It.IsAny<CrabLot>()));
        var crabRepo = new Mock<IRepository<Crab>>();
        crabRepo.Setup(repo => repo.FindAsync(
                It.IsAny<Expression<Func<Crab, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<Crab, bool>> predicate, CancellationToken _) =>
                crabs.Where(predicate.Compile()).ToList());
        crabRepo.Setup(repo => repo.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => crabs.ToList());
        crabRepo
    .Setup(repo => repo.CountAsync(
        It.IsAny<Expression<Func<Crab, bool>>>(),
        It.IsAny<CancellationToken>()))
    .ReturnsAsync((
        Expression<Func<Crab, bool>> predicate,
        CancellationToken _) =>
            crabs.Count(predicate.Compile()));
        uow.Setup(unit => unit.CrabLots).Returns(lots.Object);
        uow.Setup(unit => unit.CrabLotAreas).Returns(Repo<CrabLotArea>().Object);
        uow.Setup(unit => unit.Crabs).Returns(crabRepo.Object);
        uow.Setup(unit => unit.HarvestAssignmentLines).Returns(Mock.Of<IRepository<HarvestAssignmentLine>>());
        var harvestLines = new Mock<IRepository<HarvestLine>>();
        harvestLines.Setup(r => r.FindAsync(It.IsAny<Expression<Func<HarvestLine, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<HarvestLine>());
        uow.Setup(unit => unit.HarvestLines).Returns(harvestLines.Object);
        uow.Setup(unit => unit.MoltingRecords).Returns(Repo(moltingRecords.ToArray()).Object);
        uow.Setup(unit => unit.CrabStatusHistories)
    .Returns(Repo<CrabStatusHistory>().Object);
        uow.Setup(unit => unit.CrabMortalityRecords)
            .Returns(Repo<CrabMortalityRecord>().Object);
        uow.Setup(unit => unit.CrabHarvestHistories)
            .Returns(Repo<CrabHarvestHistory>().Object);
        var saves = 0;
        uow.Setup(unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => saves++)
            .ReturnsAsync(1);
        var service = new FarmLotService(
            uow.Object, Mock.Of<IPublicImageStorage>(), currentUser: null);
        return new CloseFixture(uow, service, () => saves);
    }

    private static Mock<IRepository<T>> Repo<T>(params T[] items)
        where T : BaseEntity
    {
        var repository = new Mock<IRepository<T>>();
        repository.Setup(repo => repo.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(items);
        return repository;
    }

    private sealed record CloseFixture(
        Mock<IUnitOfWork> Uow,
        FarmLotService Service,
        Func<int> Saves)
    {
        public int SaveCount => Saves();
    }
}

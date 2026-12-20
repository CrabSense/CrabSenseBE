using CrabSenseBE.Application.Common;
using Xunit;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Moq;

namespace CrabSenseBE.UnitTests.Application;

public class CrabLotImportCapacityTests
{
    [Fact]
    public async Task Read_ExcludesUnusableBoxesAndExistingLotReservations()
    {
        var area = Guid.NewGuid();
        var row = new FarmingRow { Id = Guid.NewGuid(), FarmingAreaId = area,
            IsActive = true, Status = FarmStatus.Active };
        var lot = new CrabLot { Id = Guid.NewGuid(), Quantity = 2, Status = CrabLotStatuses.Pending };
        var boxes = Enumerable.Range(0, 6).Select(_ => new Box {
            Id = Guid.NewGuid(), FarmingRowId = row.Id, Status = BoxStatuses.Empty }).ToArray();
        boxes[4].Status = "Maintenance";
        boxes[5].IsOccupied = true;
        var link = new CrabLotArea { Id = Guid.NewGuid(), CrabLotId = lot.Id,
            FarmingAreaId = area, PlannedQuantity = 2 };
        var uow = new Mock<IUnitOfWork>();
        uow.Setup(x => x.CrabLots).Returns(AuthorizationFixtureExtensions.AuthorizationRepository(() => new[] { lot }).Object);
        uow.Setup(x => x.CrabLotAreas).Returns(AuthorizationFixtureExtensions.AuthorizationRepository(() => new[] { link }).Object);
        uow.Setup(x => x.FarmingRows).Returns(AuthorizationFixtureExtensions.AuthorizationRepository(() => new[] { row }).Object);
        uow.Setup(x => x.Boxes).Returns(AuthorizationFixtureExtensions.AuthorizationRepository(() => boxes).Object);
        uow.Setup(x => x.Crabs).Returns(AuthorizationFixtureExtensions.AuthorizationRepository(() => Array.Empty<Crab>()).Object);
        uow.Setup(x => x.CrabBoxAllocations).Returns(AuthorizationFixtureExtensions.AuthorizationRepository(() => Array.Empty<CrabBoxAllocation>()).Object);
        uow.Setup(x => x.CrabLotStockingAssignments).Returns(AuthorizationFixtureExtensions.AuthorizationRepository(() => Array.Empty<CrabLotStockingAssignment>()).Object);
        var capacity = await CrabLotImportCapacity.ReadAsync(uow.Object, new[] { area }, null, default);
        Assert.Equal(2, Assert.Single(capacity).AvailableQuantity);
        var excluding = await CrabLotImportCapacity.ReadAsync(uow.Object, new[] { area }, lot.Id, default);
        Assert.Equal(4, Assert.Single(excluding).AvailableQuantity);
    }

    [Fact]
    public void Allocate_UsesAnAreaWithEnoughCapacity_AboveOldLimit()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var plan = CrabLotImportCapacity.Allocate(
            [new(a, 500), new(b, 1500)], 1200);
        Assert.Single(plan);
        Assert.Equal(b, plan[0].FarmingAreaId);
        Assert.Equal(1200, plan[0].Quantity);
    }

    [Fact]
    public void Allocate_RejectsInsufficientCapacity()
    {
        Assert.Throws<AppException>(() => CrabLotImportCapacity.Allocate(
            [new(Guid.NewGuid(), 20)], 21));
    }

    [Fact]
    public void Allocate_DoesNotCreateAnUnexecutableMultiAreaPlan()
    {
        Assert.Throws<AppException>(() => CrabLotImportCapacity.Allocate(
            [new(Guid.NewGuid(), 60), new(Guid.NewGuid(), 40)], 100));
    }

    [Fact]
    public void AllocateMultiArea_UsesAllRequiredCapacity()
    {
        var a = Guid.NewGuid(); var b = Guid.NewGuid(); var c = Guid.NewGuid();
        var plan = CrabLotImportCapacity.AllocateMultiArea(
            [new(a, 40), new(b, 35), new(c, 25)], 100);
        Assert.Equal(40, plan.Single(p => p.FarmingAreaId == a).Quantity);
        Assert.Equal(35, plan.Single(p => p.FarmingAreaId == b).Quantity);
        Assert.Equal(25, plan.Single(p => p.FarmingAreaId == c).Quantity);
    }

    [Fact]
    public void AllocateMultiArea_RoundsWithoutExceedingCapacity()
    {
        var capacity = new CrabLotAreaCapacityDto[] {
            new(Guid.NewGuid(), 3), new(Guid.NewGuid(), 4), new(Guid.NewGuid(), 5) };
        var plan = CrabLotImportCapacity.AllocateMultiArea(capacity, 7);
        Assert.Equal(7, plan.Sum(p => p.Quantity));
        Assert.All(plan, p => Assert.InRange(p.Quantity, 1,
            capacity.Single(c => c.FarmingAreaId == p.FarmingAreaId).AvailableQuantity));
    }

    [Fact]
    public void ValidatePlan_RejectsDuplicateUnknownAndOverCapacityAreas()
    {
        var a = Guid.NewGuid(); var b = Guid.NewGuid();
        var capacity = new CrabLotAreaCapacityDto[] { new(a, 4), new(b, 3) };
        Assert.Throws<AppException>(() => CrabLotImportCapacity.ValidatePlan(
            capacity, 4, [new(a, 2), new(a, 2)]));
        Assert.Throws<AppException>(() => CrabLotImportCapacity.ValidatePlan(
            capacity, 5, [new(a, 5)]));
        Assert.Throws<AppException>(() => CrabLotImportCapacity.ValidatePlan(
            capacity, 1, [new(Guid.NewGuid(), 1)]));
    }
}

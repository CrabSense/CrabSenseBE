using System.Linq.Expressions;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Moq;
using static CrabSenseBE.UnitTests.AuthorizationFixtureExtensions;

namespace CrabSenseBE.UnitTests.Application;

public sealed class HarvestWeightReviewTests
{
    [Theory]
    [InlineData(139, true)]
    [InlineData(140, false)]
    [InlineData(300, false)]
    [InlineData(301, true)]
    public void ExactThresholdsAreAccepted(int measured, bool outside) =>
        Assert.Equal(outside, HarvestWeightReviewService.IsOutsideRange(200, measured));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StaffCannotFinalizeUntilManagerApprovesExactReweigh(bool assignment)
    {
        var admin = CreateAdministrator(Guid.NewGuid());
        var manager = CreateManager(Guid.NewGuid(), admin.Id);
        var staff = new AppUser { Role = UserRole.FarmStaff, IsActive = true, OwningFarmAdministratorId = admin.Id };
        var area = CreateOwnedArea(Guid.NewGuid(), admin);
        var row = new FarmingRow { FarmingAreaId = area.Id };
        var box = new Box { FarmingRowId = row.Id };
        var crab = new Crab { Code = "CRAB-TEST", BoxId = box.Id,
            Status = CrabStatus.Alive, StockedAt = DateTime.UtcNow.AddDays(-3), InitialWeightGram = 180 };
        var task = new HarvestAssignment { AssignedToUserId = staff.Id, FarmingAreaId = area.Id,
            Status = HarvestAssignmentStatus.InProgress };
        var line = new HarvestAssignmentLine { HarvestAssignmentId = task.Id, CrabId = crab.Id,
            Status = HarvestAssignmentLineStatus.InProgress };
        var lineId = assignment ? line.Id : (Guid?)null;
        var reviews = new List<HarvestWeightReview>();
        var uow = new Mock<IUnitOfWork>();
        uow.SetupAuthorizationGraph(
            [admin, manager, staff], [area], [CreateManagerAssignment(manager.Id, area.Id, admin.Id)],
            [new FarmStaffAssignment { StaffUserId = staff.Id, ManagerUserId = manager.Id,
                FarmingAreaId = area.Id, AssignedByUserId = admin.Id }]);
        uow.Setup(x => x.Crabs).Returns(Repo(new List<Crab> { crab }));
        uow.Setup(x => x.Boxes).Returns(Repo(new List<Box> { box }));
        uow.Setup(x => x.FarmingRows).Returns(Repo(new List<FarmingRow> { row }));
        uow.Setup(x => x.HarvestAssignments).Returns(Repo(new List<HarvestAssignment> { task }));
        uow.Setup(x => x.HarvestAssignmentLines).Returns(Repo(new List<HarvestAssignmentLine> { line }));
        uow.Setup(x => x.HarvestWeightReviews).Returns(Repo(reviews));
        uow.Setup(x => x.CrabWeightHistories).Returns(Repo(new List<CrabWeightHistory>
        {
            new() { CrabId = crab.Id, WeightGram = 200, MeasuredAt = DateTime.UtcNow.AddDays(-1) }
        }));
        var actor = staff.Id;
        var session = new Mock<ICurrentUserService>();
        session.SetupGet(x => x.UserId).Returns(() => actor);
        session.SetupGet(x => x.IsAuthenticated).Returns(true);
        var service = new HarvestWeightReviewService(uow.Object, session.Object);
        var request = new CheckHarvestWeightRequest(crab.Id, area.Id, 11, lineId);

        var first = await service.CheckAsync(request, default);
        Assert.Equal("Reweigh", first.Status);
        Assert.Equal(200, first.ReferenceWeightGram);
        Assert.Equal("Ready", (await service.CheckAsync(request with { ReweighedGram = 140 }, default)).Status);
        Assert.Empty(reviews);
        await Assert.ThrowsAsync<AppException>(() => service.CheckAsync(request with { ReweighedGram = 130 }, default));
        Assert.Equal("Pending", (await service.CheckAsync(request with { ReweighedGram = 130, Note = "Mất càng" }, default)).Status);
        Assert.Equal("Pending", (await service.CheckAsync(request with { WeightGram = 130 }, default)).Status);
        var pending = Assert.Single(reviews);
        await Assert.ThrowsAsync<AppException>(() => service.RequireApprovedAsync(area.Id, crab, lineId, staff.Id, 130, default));
        await Assert.ThrowsAsync<AppException>(() => service.DecideAsync(pending.Id, new(true), default));

        actor = manager.Id;
        Assert.Single(await service.ListAsync(area.Id, default));
        await service.DecideAsync(pending.Id, new(false, "Cân lại sau khi trừ bì"), default);
        Assert.Empty(await service.ListAsync(area.Id, default));
        actor = staff.Id;
        Assert.Equal("Cân lại sau khi trừ bì", (await service.CheckAsync(request, default)).ReviewNote);
        Assert.Equal("Pending", (await service.CheckAsync(request with { ReweighedGram = 129, Note = "Đã trừ bì" }, default)).Status);
        actor = manager.Id;
        await service.DecideAsync(reviews.Last().Id, new(true), default);

        actor = staff.Id;
        await service.RequireApprovedAsync(area.Id, crab, lineId, staff.Id, 129, default);
        await Assert.ThrowsAsync<AppException>(() => service.RequireApprovedAsync(area.Id, crab, lineId, staff.Id, 128, default));
        await Assert.ThrowsAsync<AppException>(() => service.RequireApprovedAsync(area.Id, crab, assignment ? null : line.Id, staff.Id, 129, default));
        await Assert.ThrowsAsync<AppException>(() => service.RequireApprovedAsync(area.Id, crab, lineId, Guid.NewGuid(), 129, default));
        Assert.Equal(CrabStatus.Alive, crab.Status);
    }

    private static IRepository<T> Repo<T>(List<T> rows) where T : CrabSenseBE.Domain.Common.BaseEntity
    {
        var repository = new Mock<IRepository<T>>();
        repository.Setup(x => x.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => rows.SingleOrDefault(x => x.Id == id));
        repository.Setup(x => x.FindAsync(It.IsAny<Expression<Func<T, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<T, bool>> predicate, CancellationToken _) => rows.Where(predicate.Compile()).ToArray());
        repository.Setup(x => x.AddAsync(It.IsAny<T>(), It.IsAny<CancellationToken>()))
            .Callback((T row, CancellationToken _) => rows.Add(row)).Returns(Task.CompletedTask);
        return repository.Object;
    }
}

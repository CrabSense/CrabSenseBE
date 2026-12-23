using System.Linq.Expressions;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Moq;
using Xunit;

namespace CrabSenseBE.UnitTests.Application;

public sealed class HarvestRearingLimitWorkerTests
{
    private static readonly DateTime DueAt = new(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Scan_NotifiesAssignedManagerAtExactly45Days()
    {
        var fixture = new Fixture();

        // Trước hạn một tick, hệ thống chưa tạo thông báo.
        await fixture.ScanAsync(DueAt.AddTicks(-1));
        Assert.Empty(fixture.Notifications);

        await fixture.ScanAsync(DueAt);
        var notice = Assert.Single(fixture.Notifications);
        Assert.Equal(fixture.ManagerId, notice.UserId);
        Assert.Equal(fixture.AreaId, notice.TargetAreaId);
        Assert.Equal("harvest_rearing_limit", notice.TargetType);
        Assert.Equal("in_app", notice.Channel);
        Assert.Contains("1 cua", notice.Title);
        Assert.Equal(DueAt, notice.CreatedAt);
    }

    [Fact]
    public async Task Scan_DoesNotDuplicateReadNotificationInSameVietnameseDay()
    {
        var fixture = new Fixture();
        await fixture.ScanAsync(DueAt);
        Assert.Single(fixture.Notifications).IsRead = true;

        // 16:59 UTC vẫn thuộc cùng ngày Việt Nam dù thông báo đã đọc.
        var beforeMidnight = DueAt.Date.AddHours(17).AddTicks(-1);
        await fixture.ScanAsync(beforeMidnight);
        Assert.Single(fixture.Notifications);

        // Nếu cua còn cần giao, hệ thống có thể nhắc lại vào ngày mới.
        await fixture.ScanAsync(beforeMidnight.AddTicks(1));
        Assert.Equal(2, fixture.Notifications.Count);
    }

    [Fact]
    public async Task Scan_SkipsCrabThatAlreadyHasAnOpenAssignment()
    {
        var fixture = new Fixture();
        fixture.Lines.Add(new HarvestAssignmentLine
        {
            CrabId = fixture.CrabId,
            Status = HarvestAssignmentLineStatus.Assigned
        });

        await fixture.ScanAsync(DueAt);
        Assert.Empty(fixture.Notifications);
    }

    private sealed class Fixture
    {
        internal Guid ManagerId { get; } = Guid.NewGuid();
        internal Guid AreaId { get; } = Guid.NewGuid();
        internal Guid CrabId { get; } = Guid.NewGuid();
        internal List<Notification> Notifications { get; } = [];
        internal List<HarvestAssignmentLine> Lines { get; } = [];
        private readonly Mock<IUnitOfWork> _uow = new();

        internal Fixture()
        {
            var rowId = Guid.NewGuid();
            var boxId = Guid.NewGuid();
            _uow.SetupGet(u => u.FarmingAreas).Returns(Repo<FarmingArea>([
                new() { Id = AreaId, Name = "Khu kiểm thử" }
            ]));
            _uow.SetupGet(u => u.FarmingRows).Returns(Repo<FarmingRow>([
                new() { Id = rowId, FarmingAreaId = AreaId, IsActive = true }
            ]));
            _uow.SetupGet(u => u.Boxes).Returns(Repo<Box>([
                new() { Id = boxId, FarmingRowId = rowId, Code = "BOX-TEST" }
            ]));
            _uow.SetupGet(u => u.Crabs).Returns(Repo<Crab>([
                new()
                {
                    Id = CrabId, BoxId = boxId, Code = "CRAB-TEST",
                    Status = CrabStatus.Alive,
                    StockedAt = DueAt.AddDays(-45),
                    MoltedAt = DueAt.AddDays(-15)
                }
            ]));
            _uow.SetupGet(u => u.Users).Returns(Repo<AppUser>([
                new() { Id = ManagerId, Role = UserRole.FarmManager, IsActive = true }
            ]));
            _uow.SetupGet(u => u.FarmManagerAssignments)
                .Returns(Repo<FarmManagerAssignment>([
                    new() { FarmingAreaId = AreaId, ManagerUserId = ManagerId }
                ]));
            _uow.SetupGet(u => u.HarvestAssignmentLines).Returns(Repo(Lines));
            _uow.SetupGet(u => u.Notifications).Returns(Repo(Notifications));
            _uow.Setup(u => u.ExecuteSerializableAsync(
                    It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
                .Returns((Func<CancellationToken, Task<bool>> operation, CancellationToken ct) =>
                    operation(ct));
        }

        internal Task ScanAsync(DateTime now) =>
            HarvestRearingLimitWorker.ScanAsync(_uow.Object, now, CancellationToken.None);

        private static IRepository<T> Repo<T>(List<T> rows) where T : BaseEntity
        {
            var repo = new Mock<IRepository<T>>();
            repo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => rows.ToArray());
            repo.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid id, CancellationToken _) => rows.FirstOrDefault(r => r.Id == id));
            repo.Setup(r => r.FindAsync(It.IsAny<Expression<Func<T, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Expression<Func<T, bool>> match, CancellationToken _) =>
                    rows.Where(match.Compile()).ToArray());
            repo.Setup(r => r.AddAsync(It.IsAny<T>(), It.IsAny<CancellationToken>()))
                .Callback<T, CancellationToken>((item, _) => rows.Add(item))
                .Returns(Task.CompletedTask);
            return repo.Object;
        }
    }
}

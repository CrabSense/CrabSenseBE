using System.Linq.Expressions;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Moq;

namespace CrabSenseBE.UnitTests.Application;

public sealed class FrozenInboundReminderWorkerTests
{
    [Fact]
    public async Task DailyReminderGroupsPendingInboundAndDoesNotResendAfterRead()
    {
        var admin = new AppUser { Role = UserRole.FarmAdministrator, IsActive = true };
        var manager = new AppUser
        {
            Role = UserRole.FarmManager, IsActive = true, OwningFarmAdministratorId = admin.Id
        };
        var area = new FarmingArea();
        area.Administrators.Add(admin);
        var pending = new List<FrozenStorageTransaction>
        {
            new() { FarmingAreaId = area.Id, Type = FrozenStorageTransactionType.Inbound },
            new() { FarmingAreaId = area.Id, Type = FrozenStorageTransactionType.Inbound },
            new() { FarmingAreaId = area.Id, Type = FrozenStorageTransactionType.Outbound },
            new() { FarmingAreaId = area.Id, Type = FrozenStorageTransactionType.Inbound,
                Status = FrozenStorageTransactionStatus.Approved },
            new() { FarmingAreaId = Guid.NewGuid(), Type = FrozenStorageTransactionType.Inbound },
        };
        var notifications = new List<Notification>();
        var uow = new Mock<IUnitOfWork>();
        uow.SetupGet(u => u.Users).Returns(Repo<AppUser>([admin, manager]));
        uow.SetupGet(u => u.FarmingAreas).Returns(Repo<FarmingArea>([area]));
        uow.SetupGet(u => u.FarmManagerAssignments).Returns(Repo<FarmManagerAssignment>([
            new() { FarmingAreaId = area.Id, ManagerUserId = manager.Id }
        ]));
        uow.SetupGet(u => u.FarmStaffAssignments).Returns(Repo<FarmStaffAssignment>([]));
        uow.SetupGet(u => u.FrozenStorageTransactions).Returns(Repo(pending));
        uow.SetupGet(u => u.Notifications).Returns(Repo(notifications));
        uow.Setup(u => u.ExecuteSerializableAsync(
                It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<bool>> action, CancellationToken ct) => action(ct));

        var morning = new DateTimeOffset(2026, 12, 29, 8, 0, 0, TimeSpan.FromHours(7));
        await FrozenInboundReminderWorker.ScanAsync(uow.Object, morning.AddTicks(-1), default);
        Assert.Empty(notifications);
        await FrozenInboundReminderWorker.ScanAsync(uow.Object, morning, default);
        var first = Assert.Single(notifications);
        Assert.Equal(manager.Id, first.UserId);
        Assert.Equal(area.Id, first.TargetAreaId);
        Assert.Equal(FrozenInboundReminderWorker.ReminderCode, first.TargetType);
        Assert.Contains("2 phiếu", first.Body);
        first.IsRead = true;
        await FrozenInboundReminderWorker.ScanAsync(uow.Object, morning.AddHours(6), default);
        Assert.Single(notifications);

        await FrozenInboundReminderWorker.ScanAsync(uow.Object, morning.AddDays(1), default);
        Assert.Equal(2, notifications.Count);
        pending[0].Status = FrozenStorageTransactionStatus.Completed;
        pending[1].Status = FrozenStorageTransactionStatus.Rejected;
        await FrozenInboundReminderWorker.ScanAsync(uow.Object, morning.AddDays(2), default);
        Assert.Equal(2, notifications.Count);
    }

    private static IRepository<T> Repo<T>(List<T> rows) where T : BaseEntity
    {
        var repo = new Mock<IRepository<T>>();
        repo.Setup(r => r.Query()).Returns(() => rows.AsQueryable());
        repo.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => rows.FirstOrDefault(row => row.Id == id));
        repo.Setup(r => r.FindAsync(It.IsAny<Expression<Func<T, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<T, bool>> match, CancellationToken _) => rows.Where(match.Compile()).ToArray());
        repo.Setup(r => r.AnyAsync(It.IsAny<Expression<Func<T, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<T, bool>> match, CancellationToken _) => rows.Any(match.Compile()));
        repo.Setup(r => r.AddAsync(It.IsAny<T>(), It.IsAny<CancellationToken>()))
            .Callback<T, CancellationToken>((row, _) => rows.Add(row)).Returns(Task.CompletedTask);
        return repo.Object;
    }
}

using System.Linq.Expressions;
using System.Text.Json;
using CrabSenseBE.Application.DTOs.FrozenStorage;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Moq;

namespace CrabSenseBE.UnitTests.Application;

public sealed class FrozenDispatchReminderWorkerTests
{
    [Fact]
    public async Task Reschedule_restarts_reminders_and_closed_requests_stop_reminding()
    {
        var now = new DateTimeOffset(2026, 12, 30, 8, 0, 0, TimeSpan.Zero);
        var line = new FrozenStorageTransaction
        {
            DispatchRequestId = Guid.NewGuid(),
            AssignedStaffId = Guid.NewGuid(),
            CreatedByUserId = Guid.NewGuid(),
            CreatedAt = now.AddDays(-1).UtcDateTime,
            Status = FrozenStorageTransactionStatus.Approved,
            DispatchScheduledAt = now.AddMinutes(30)
        };
        var notifications = new List<Notification>();
        var transactions = new Mock<IRepository<FrozenStorageTransaction>>();
        transactions.Setup(repo => repo.FindAsync(
                It.IsAny<Expression<Func<FrozenStorageTransaction, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<FrozenStorageTransaction, bool>> match, CancellationToken _) =>
                new[] { line, line }.Where(match.Compile()).ToArray());
        var repository = new Mock<IRepository<Notification>>();
        repository.Setup(repo => repo.AnyAsync(
                It.IsAny<Expression<Func<Notification, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<Notification, bool>> match, CancellationToken _) =>
                notifications.Any(match.Compile()));
        repository.Setup(repo => repo.AddAsync(It.IsAny<Notification>(), It.IsAny<CancellationToken>()))
            .Callback<Notification, CancellationToken>((note, _) => notifications.Add(note))
            .Returns(Task.CompletedTask);
        var uow = new Mock<IUnitOfWork>();
        uow.SetupGet(unit => unit.FrozenStorageTransactions).Returns(transactions.Object);
        uow.SetupGet(unit => unit.Notifications).Returns(repository.Object);
        uow.Setup(unit => unit.ExecuteSerializableAsync(
                It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<bool>> action, CancellationToken ct) => action(ct));

        Task Scan(DateTimeOffset at) => FrozenDispatchReminderWorker.ScanAsync(uow.Object, at, default);

        await Scan(now);
        await Scan(now.AddMinutes(5));
        Assert.Equal(FrozenDispatchReminderWorker.Upcoming, Assert.Single(notifications).TypeCode);

        var newAppointment = now.AddHours(3);
        line.DispatchScheduleHistory = JsonSerializer.Serialize(new[]
        {
            new FrozenDispatchScheduleChange(line.DispatchScheduledAt, newAppointment,
                line.CreatedByUserId, now.AddMinutes(10))
        });
        line.DispatchScheduledAt = newAppointment;
        await Scan(now.AddMinutes(45));
        Assert.Single(notifications);
        await Scan(now.AddHours(2));
        await Scan(now.AddHours(2).AddMinutes(5));
        Assert.Equal(2, notifications.Count);

        await Scan(newAppointment);
        await Scan(newAppointment.AddMinutes(5));
        await Scan(newAppointment.AddDays(1));
        Assert.Single(notifications, n => n.TypeCode == FrozenDispatchReminderWorker.Overdue &&
            n.UserId == line.AssignedStaffId);
        Assert.Equal(2, notifications.Count(n => n.TypeCode == FrozenDispatchReminderWorker.Overdue &&
            n.UserId == line.CreatedByUserId));

        line.Status = FrozenStorageTransactionStatus.Completed;
        await Scan(newAppointment.AddDays(2));
        Assert.Equal(5, notifications.Count);
    }
}

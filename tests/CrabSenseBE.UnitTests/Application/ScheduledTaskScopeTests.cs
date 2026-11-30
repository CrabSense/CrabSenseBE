using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Ops;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using System.Linq.Expressions;
using Moq;
using CrabSenseBE.UnitTests;
using static CrabSenseBE.UnitTests.AuthorizationFixtureExtensions;

namespace CrabSenseBE.UnitTests.Application;

public sealed class ScheduledTaskScopeTests
{


private sealed class ScheduledTaskFixture
{
    public Guid OldAreaId { get; } = Guid.NewGuid();

    public Guid OldManagerId { get; } = Guid.NewGuid();

    public Guid NewManagerId { get; } = Guid.NewGuid();

    public Guid NewAreaId { get; } = Guid.NewGuid();

    public Guid AdministratorId { get; } = Guid.NewGuid();

    public Guid OtherOwnerId { get; } = Guid.NewGuid();

    public AppUser Staff { get; }

    public FarmStaffAssignment Membership { get; }

    public ScheduledFarmTask OldAreaTask { get; }

    public ScheduledFarmTask NewAreaTask { get; }

    public ScheduledFarmTask PersonalTask { get; }

    public ScheduledFarmTask OtherOwnerTask { get; }

    public List<ScheduledFarmTask> Tasks { get; } = new();

    public Mock<ICurrentUserService> CurrentUser { get; }
        = new();

    public Mock<IUnitOfWork> UnitOfWork { get; }
        = new();

    public Mock<IRepository<AppUser>> Users { get; }
        = new();

    public Mock<IRepository<ScheduledFarmTask>>
        TaskRepository { get; } = new();

    public ScheduledTaskService Service { get; }

    public ScheduledTaskFixture()
    {
        Staff = new AppUser
        {
            Id = Guid.NewGuid(),
            Role = UserRole.FarmStaff,
            IsActive = true,
            OwningFarmAdministratorId = AdministratorId,
            TokenVersion = 5,
            RefreshTokenVersion = 7
        };

        Membership = new FarmStaffAssignment
        {
            StaffUserId = Staff.Id,
            FarmingAreaId = OldAreaId,
            ManagerUserId = OldManagerId,
            AssignedByUserId = AdministratorId
        };

        OldAreaTask = CreateTask(
            Staff.Id, OldAreaId, "Old area reminder");

        NewAreaTask = CreateTask(
            Staff.Id, NewAreaId, "New area reminder");

        PersonalTask = CreateTask(
            Staff.Id, null, "Personal reminder");

        OtherOwnerTask = CreateTask(
            OtherOwnerId, NewAreaId, "Other owner reminder");

        Tasks.AddRange(
        [
            OldAreaTask,
            NewAreaTask,
            PersonalTask,
            OtherOwnerTask
        ]);

        CurrentUser
            .SetupGet(x => x.IsAuthenticated)
            .Returns(true);

        CurrentUser
            .SetupGet(x => x.UserId)
            .Returns(Staff.Id);


var administrator =
    CreateAdministrator(AdministratorId);

var oldManager =
    CreateManager(OldManagerId, AdministratorId);

var newManager =
    CreateManager(NewManagerId, AdministratorId);

var userRows = new List<AppUser>
{
    Staff,
    administrator,
    oldManager,
    newManager
};

Users.SetupAuthorizationReads(() => userRows);

var areaRows = new List<FarmingArea>
{
    CreateOwnedArea(OldAreaId, administrator),
    CreateOwnedArea(NewAreaId, administrator)
};

var managerRows = new List<FarmManagerAssignment>
{
    CreateManagerAssignment(
        OldManagerId, OldAreaId, AdministratorId),

    CreateManagerAssignment(
        OldManagerId, NewAreaId, AdministratorId),

    CreateManagerAssignment(
        NewManagerId, OldAreaId, AdministratorId),

    CreateManagerAssignment(
        NewManagerId, NewAreaId, AdministratorId)
};

var memberships =
    AuthorizationRepository(
        () => new[] { Membership });

UnitOfWork.Setup(x => x.FarmingAreas)
    .Returns(AuthorizationRepository(() => areaRows).Object);

UnitOfWork.Setup(x => x.FarmManagerAssignments)
    .Returns(AuthorizationRepository(() => managerRows).Object);


        TaskRepository.Setup(x => x.FindAsync(
                It.IsAny<Expression<
                    Func<ScheduledFarmTask, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                Expression<Func<ScheduledFarmTask, bool>> predicate,
                CancellationToken _) =>
                Tasks.Where(predicate.Compile()).ToList());

        TaskRepository.Setup(x => x.FirstOrDefaultAsync(
                It.IsAny<Expression<
                    Func<ScheduledFarmTask, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                Expression<Func<ScheduledFarmTask, bool>> predicate,
                CancellationToken _) =>
                Tasks.FirstOrDefault(predicate.Compile()));

        UnitOfWork.Setup(x => x.Users)
            .Returns(Users.Object);

        UnitOfWork.Setup(x => x.FarmStaffAssignments)
            .Returns(memberships.Object);

        UnitOfWork.Setup(x => x.ScheduledFarmTasks)
            .Returns(TaskRepository.Object);

        Service = new ScheduledTaskService(
            UnitOfWork.Object,
            currentUser: CurrentUser.Object);
    }

    private static ScheduledFarmTask CreateTask(
        Guid ownerId,
        Guid? areaId,
        string title)
    {
        return new ScheduledFarmTask
        {
            Id = Guid.NewGuid(),
            OwnerId = ownerId,
            FarmingAreaId = areaId,
            Title = title,
            Description = "Original description",
            RecurrenceType = "daily",
            DaysOfWeekJson = "[]",
            StartDate = new DateTime(
                2026, 1, 1, 0, 0, 0,
                DateTimeKind.Utc),
            EndDate = null,
            ReminderMinuteOfDay = 420,
            IsEnabled = true,
            NextRunAt = new DateTime(
                2026, 12, 1, 0, 0, 0,
                DateTimeKind.Utc),
            CreatedAt = new DateTime(
                2026, 1, 1, 0, 0, 0,
                DateTimeKind.Utc),
            UpdatedAt = null
        };
    }


public void SimulateStaffReassignment(
    bool changeArea = true)
{
    var changedAt = DateTime.UtcNow;

    Membership.Reassign(
        changeArea
            ? NewAreaId
            : Membership.FarmingAreaId,
        NewManagerId,
        AdministratorId,
        changedAt);

    Staff.InvalidateSessionsForStaffReassignment(
        changedAt);
}


    public void VerifyNoWrites()
    {
        UnitOfWork.Verify(x => x.SaveChangesAsync(
            It.IsAny<CancellationToken>()),
            Times.Never);

        TaskRepository.Verify(x => x.AddAsync(
            It.IsAny<ScheduledFarmTask>(),
            It.IsAny<CancellationToken>()),
            Times.Never);

        TaskRepository.Verify(x => x.Update(
            It.IsAny<ScheduledFarmTask>()),
            Times.Never);

        TaskRepository.Verify(x => x.Remove(
            It.IsAny<ScheduledFarmTask>()),
            Times.Never);
    }

    public static string Snapshot(ScheduledFarmTask task)
    {
        return System.Text.Json.JsonSerializer.Serialize(task);
    }
}

    [Fact]
    public async Task Staff_CannotCreateOutsideArea_AndDisabledHasNoNextRun()
    {
        var staff = Guid.NewGuid();
        var area = Guid.NewGuid();
        var current = new Mock<ICurrentUserService>();
        current.SetupGet(c => c.IsAuthenticated).Returns(true);
        current.SetupGet(c => c.UserId).Returns(staff);

    var administrator =
        CreateAdministrator(Guid.NewGuid());

    var manager = CreateManager(
        Guid.NewGuid(),
        administrator.Id);

    var staffAccount = new AppUser
    {
        Id = staff,
        Role = UserRole.FarmStaff,
        IsActive = true,
        OwningFarmAdministratorId = administrator.Id
    };

    var tasks = new Mock<IRepository<ScheduledFarmTask>>();
    var uow = new Mock<IUnitOfWork>();

    uow.SetupAuthorizationGraph(
        users: new[]
        {
            administrator,
            manager,
            staffAccount
        },

        areas: new[]
        {
            CreateOwnedArea(area, administrator)
        },

        managers: new[]
        {
            CreateManagerAssignment(
                manager.Id,
                area,
                administrator.Id)
        },

        staff: new[]
        {
            new FarmStaffAssignment
            {
                Id = Guid.NewGuid(),
                StaffUserId = staff,
                ManagerUserId = manager.Id,
                FarmingAreaId = area,
                AssignedByUserId = administrator.Id
            }
        });

    uow.Setup(x => x.ScheduledFarmTasks)
        .Returns(tasks.Object);

        var service = new ScheduledTaskService(uow.Object, currentUser: current.Object);
        var denied = await Assert.ThrowsAsync<AppException>(() => service.CreateAsync(staff,
            new CreateScheduledTaskRequest("other", FarmingAreaId: Guid.NewGuid())));
        Assert.Equal(403, denied.StatusCode);
        var result = await service.CreateAsync(staff, new CreateScheduledTaskRequest("disabled",
            FarmingAreaId: area, IsEnabled: false));
        Assert.Null(result.Data!.NextRunAt);
        tasks.Verify(r => r.AddAsync(It.IsAny<ScheduledFarmTask>(), It.IsAny<CancellationToken>()), Times.Once);
    }


[Theory]
[InlineData(false)]
[InlineData(true)]
public async Task StaffReassignment_ListsOnlyCurrentAreaAndPersonalTasks(
    bool todayOnly)
{
    var fixture = new ScheduledTaskFixture();

    var before = todayOnly
        ? await fixture.Service.TodayAsync(
            fixture.Staff.Id, null)
        : await fixture.Service.ListAsync(
            fixture.Staff.Id, null);

    Assert.Contains(
        before.Data!,
        task => task.Id == fixture.OldAreaTask.Id);

    Assert.Contains(
        before.Data!,
        task => task.Id == fixture.PersonalTask.Id);

    Assert.DoesNotContain(
        before.Data!,
        task => task.Id == fixture.NewAreaTask.Id);

    fixture.SimulateStaffReassignment();

    var after = todayOnly
        ? await fixture.Service.TodayAsync(
            fixture.Staff.Id, null)
        : await fixture.Service.ListAsync(
            fixture.Staff.Id, null);

    var ids = after.Data!
        .Select(task => task.Id)
        .ToHashSet();

    Assert.Equal(2, ids.Count);

    Assert.Contains(fixture.NewAreaTask.Id, ids);
    Assert.Contains(fixture.PersonalTask.Id, ids);

    Assert.DoesNotContain(fixture.OldAreaTask.Id, ids);
    Assert.DoesNotContain(fixture.OtherOwnerTask.Id, ids);

    fixture.VerifyNoWrites();
}



[Theory]
[InlineData(false)]
[InlineData(true)]
public async Task StaffReassignment_RejectsOldAreaFilter(
    bool todayOnly)
{
    var fixture = new ScheduledTaskFixture();

    fixture.SimulateStaffReassignment();

    var exception = await Assert.ThrowsAsync<AppException>(
        async () =>
        {
            if (todayOnly)
            {
                await fixture.Service.TodayAsync(
                    fixture.Staff.Id,
                    fixture.OldAreaId);
            }
            else
            {
                await fixture.Service.ListAsync(
                    fixture.Staff.Id,
                    fixture.OldAreaId);
            }
        });

    Assert.Equal(403, exception.StatusCode);

    fixture.VerifyNoWrites();
}



[Fact]
public async Task StaffReassignment_ManagerOnlyPreservesTaskVisibility()
{
    var fixture = new ScheduledTaskFixture();

    fixture.SimulateStaffReassignment(
        changeArea: false);

    var result = await fixture.Service.ListAsync(
        fixture.Staff.Id, null);

    Assert.Contains(
        result.Data!,
        task => task.Id == fixture.OldAreaTask.Id);

    Assert.Contains(
        result.Data!,
        task => task.Id == fixture.PersonalTask.Id);

    Assert.DoesNotContain(
        result.Data!,
        task => task.Id == fixture.NewAreaTask.Id);

    Assert.Equal(6, fixture.Staff.TokenVersion);

    fixture.VerifyNoWrites();
}



[Theory]
[InlineData("Update")]
[InlineData("Delete")]
[InlineData("Toggle")]
[InlineData("MoveToDestination")]
public async Task StaffReassignment_RejectsOldAreaTaskMutation(
    string operation)
{
    var fixture = new ScheduledTaskFixture();

    var task = fixture.OldAreaTask;

    var original =
        ScheduledTaskFixture.Snapshot(task);

    fixture.SimulateStaffReassignment();

    var exception = await Assert.ThrowsAsync<AppException>(
        async () =>
        {
            switch (operation)
            {
                case "Update":
                    await fixture.Service.UpdateAsync(
                        fixture.Staff.Id,
                        task.Id,
                        new UpdateScheduledTaskRequest(
                            Title: "Unauthorized update"));
                    break;

                case "Delete":
                    await fixture.Service.DeleteAsync(
                        fixture.Staff.Id,
                        task.Id);
                    break;

                case "Toggle":
                    await fixture.Service.ToggleAsync(
                        fixture.Staff.Id,
                        task.Id,
                        false);
                    break;

                case "MoveToDestination":
                    await fixture.Service.UpdateAsync(
                        fixture.Staff.Id,
                        task.Id,
                        new UpdateScheduledTaskRequest(
                            FarmingAreaId: fixture.NewAreaId));
                    break;

                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(operation));
            }
        });

    Assert.Equal(403, exception.StatusCode);

    Assert.Equal(
        original,
        ScheduledTaskFixture.Snapshot(task));

    fixture.VerifyNoWrites();
}



[Fact]
public async Task StaffReassignment_RejectsCreatingOldAreaReminder()
{
    var fixture = new ScheduledTaskFixture();

    fixture.SimulateStaffReassignment();

    var exception = await Assert.ThrowsAsync<AppException>(
        () => fixture.Service.CreateAsync(
            fixture.Staff.Id,
            new CreateScheduledTaskRequest(
                "Unauthorized reminder",
                FarmingAreaId: fixture.OldAreaId)));

    Assert.Equal(403, exception.StatusCode);

    fixture.VerifyNoWrites();
}



private static async Task ExecuteOwnerOperationAsync(
    ScheduledTaskFixture fixture,
    ScheduledTaskService service,
    Guid ownerId,
    string operation)
{
    switch (operation)
    {
        case "List":
            await service.ListAsync(ownerId, null);
            break;

        case "Today":
            await service.TodayAsync(ownerId, null);
            break;

        case "Create":
            await service.CreateAsync(
                ownerId,
                new CreateScheduledTaskRequest(
                    "Personal reminder"));
            break;

        case "Update":
            await service.UpdateAsync(
                ownerId,
                fixture.PersonalTask.Id,
                new UpdateScheduledTaskRequest(
                    Title: "Updated reminder"));
            break;

        case "Delete":
            await service.DeleteAsync(
                ownerId,
                fixture.PersonalTask.Id);
            break;

        case "Toggle":
            await service.ToggleAsync(
                ownerId,
                fixture.PersonalTask.Id,
                false);
            break;

        default:
            throw new ArgumentOutOfRangeException(
                nameof(operation));
    }
}



[Theory]
[InlineData("List")]
[InlineData("Today")]
[InlineData("Create")]
[InlineData("Update")]
[InlineData("Delete")]
[InlineData("Toggle")]
public async Task OwnerBinding_RejectsDifferentRequestedOwner(
    string operation)
{
    var fixture = new ScheduledTaskFixture();

    var exception = await Assert.ThrowsAsync<AppException>(
        () => ExecuteOwnerOperationAsync(
            fixture,
            fixture.Service,
            fixture.OtherOwnerId,
            operation));

    Assert.Equal(403, exception.StatusCode);

    fixture.VerifyNoWrites();

    fixture.TaskRepository.Verify(x => x.FindAsync(
        It.IsAny<Expression<Func<ScheduledFarmTask, bool>>>(),
        It.IsAny<CancellationToken>()),
        Times.Never);

    fixture.TaskRepository.Verify(x => x.FirstOrDefaultAsync(
        It.IsAny<Expression<Func<ScheduledFarmTask, bool>>>(),
        It.IsAny<CancellationToken>()),
        Times.Never);
}



[Theory]
[InlineData("List")]
[InlineData("Today")]
[InlineData("Create")]
[InlineData("Update")]
[InlineData("Delete")]
[InlineData("Toggle")]
public async Task OwnerBinding_RejectsUnauthenticatedCaller(
    string operation)
{
    var fixture = new ScheduledTaskFixture();

    fixture.CurrentUser
        .SetupGet(x => x.IsAuthenticated)
        .Returns(false);

    var exception = await Assert.ThrowsAsync<AppException>(
        () => ExecuteOwnerOperationAsync(
            fixture,
            fixture.Service,
            fixture.Staff.Id,
            operation));

    Assert.Equal(401, exception.StatusCode);

    fixture.VerifyNoWrites();

    fixture.Users.Verify(x => x.GetByIdAsync(
        It.IsAny<Guid>(),
        It.IsAny<CancellationToken>()),
        Times.Never);
}



[Theory]
[InlineData("List")]
[InlineData("Today")]
[InlineData("Create")]
[InlineData("Update")]
[InlineData("Delete")]
[InlineData("Toggle")]
public async Task OwnerBinding_RejectsInactiveAccount(
    string operation)
{
    var fixture = new ScheduledTaskFixture();

    fixture.Staff.IsActive = false;

    fixture.SimulateStaffReassignment();

    var original = ScheduledTaskFixture.Snapshot(
        fixture.PersonalTask);

    var exception = await Assert.ThrowsAsync<AppException>(
        () => ExecuteOwnerOperationAsync(
            fixture,
            fixture.Service,
            fixture.Staff.Id,
            operation));

    Assert.Equal(401, exception.StatusCode);

    Assert.Equal(
        original,
        ScheduledTaskFixture.Snapshot(
            fixture.PersonalTask));

    fixture.VerifyNoWrites();
}



[Theory]
[InlineData("MissingContext")]
[InlineData("EmptyUserId")]
[InlineData("MissingAccount")]
[InlineData("EmptyOwnerId")]
public async Task OwnerBinding_RejectsInvalidIdentity(
    string failure)
{
    var fixture = new ScheduledTaskFixture();

    var service = fixture.Service;
    var ownerId = fixture.Staff.Id;
    var expectedStatusCode = 401;

    switch (failure)
    {
        case "MissingContext":
            service = new ScheduledTaskService(
                fixture.UnitOfWork.Object);
            break;

        case "EmptyUserId":
            fixture.CurrentUser
                .SetupGet(x => x.UserId)
                .Returns(Guid.Empty);
            break;

        case "MissingAccount":
            fixture.Users.Setup(x => x.GetByIdAsync(
                    fixture.Staff.Id,
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((AppUser?)null);
            break;

        case "EmptyOwnerId":
            ownerId = Guid.Empty;
            expectedStatusCode = 403;
            break;

        default:
            throw new ArgumentOutOfRangeException(
                nameof(failure));
    }

    var exception = await Assert.ThrowsAsync<AppException>(
        () => service.CreateAsync(
            ownerId,
            new CreateScheduledTaskRequest(
                "Personal reminder")));

    Assert.Equal(
        expectedStatusCode,
        exception.StatusCode);

    fixture.VerifyNoWrites();
}



[Theory]
[InlineData("Update")]
[InlineData("Delete")]
[InlineData("Toggle")]
public async Task OwnerBinding_RejectsAnotherOwnersTask(
    string operation)
{
    var fixture = new ScheduledTaskFixture();

    fixture.SimulateStaffReassignment();

    var task = fixture.OtherOwnerTask;

    var original = ScheduledTaskFixture.Snapshot(task);

    var exception = await Assert.ThrowsAsync<AppException>(
        async () =>
        {
            switch (operation)
            {
                case "Update":
                    await fixture.Service.UpdateAsync(
                        fixture.Staff.Id,
                        task.Id,
                        new UpdateScheduledTaskRequest(
                            Title: "Unauthorized"));
                    break;

                case "Delete":
                    await fixture.Service.DeleteAsync(
                        fixture.Staff.Id,
                        task.Id);
                    break;

                case "Toggle":
                    await fixture.Service.ToggleAsync(
                        fixture.Staff.Id,
                        task.Id,
                        false);
                    break;
            }
        });

    Assert.Equal(404, exception.StatusCode);

    Assert.Equal(
        original,
        ScheduledTaskFixture.Snapshot(task));

    fixture.VerifyNoWrites();
}



[Theory]
[InlineData("ForbiddenArea", 403)]
[InlineData("InvalidTitle", 400)]
[InlineData("InvalidRecurrence", 400)]
[InlineData("InvalidMinute", 400)]
[InlineData("InvalidDateRange", 400)]
[InlineData("WeeklyWithoutDays", 400)]
public async Task MutationOrdering_RejectedUpdatePreservesEntireTask(
    string failure,
    int expectedStatusCode)
{
    var fixture = new ScheduledTaskFixture();

    fixture.SimulateStaffReassignment();

    var task = fixture.NewAreaTask;

    var original =
        ScheduledTaskFixture.Snapshot(task);

    var request = failure switch
    {
        "ForbiddenArea" =>
            new UpdateScheduledTaskRequest(
                Title: "Modified title",
                Description: "Modified description",
                FarmingAreaId: fixture.OldAreaId),

        "InvalidTitle" =>
            new UpdateScheduledTaskRequest(
                Title: "   ",
                Description: "Modified description"),

        "InvalidRecurrence" =>
            new UpdateScheduledTaskRequest(
                Title: "Modified title",
                RecurrenceType: "invalid"),

        "InvalidMinute" =>
            new UpdateScheduledTaskRequest(
                Title: "Modified title",
                ReminderMinuteOfDay: 1440),

        "InvalidDateRange" =>
            new UpdateScheduledTaskRequest(
                Title: "Modified title",
                StartDate: new DateTime(2027, 2, 1),
                EndDate: new DateTime(2027, 1, 1)),

        "WeeklyWithoutDays" =>
            new UpdateScheduledTaskRequest(
                Title: "Modified title",
                RecurrenceType: "weekly",
                DaysOfWeek: Array.Empty<int>()),

        _ => throw new ArgumentOutOfRangeException(
            nameof(failure))
    };

    var exception = await Assert.ThrowsAsync<AppException>(
        () => fixture.Service.UpdateAsync(
            fixture.Staff.Id,
            task.Id,
            request));

    Assert.Equal(
        expectedStatusCode,
        exception.StatusCode);

    Assert.Equal(
        original,
        ScheduledTaskFixture.Snapshot(task));

    fixture.VerifyNoWrites();
}



[Theory]
[InlineData(true)]
[InlineData(false)]
public async Task StaffReassignment_AllowsValidReminderCreation(
    bool personalReminder)
{
    var fixture = new ScheduledTaskFixture();

    fixture.SimulateStaffReassignment();

    Guid? targetArea = personalReminder
        ? null
        : fixture.NewAreaId;

    var result = await fixture.Service.CreateAsync(
        fixture.Staff.Id,
        new CreateScheduledTaskRequest(
            "Valid reminder",
            FarmingAreaId: targetArea,
            IsEnabled: false));

    Assert.True(result.Success);
    Assert.NotNull(result.Data);

    Assert.Equal(
        fixture.Staff.Id,
        result.Data!.OwnerId);

    Assert.Equal(
        targetArea,
        result.Data.FarmingAreaId);

    Assert.Null(result.Data.NextRunAt);

    fixture.TaskRepository.Verify(x => x.AddAsync(
        It.Is<ScheduledFarmTask>(task =>
            task.OwnerId == fixture.Staff.Id
            && task.FarmingAreaId == targetArea),
        It.IsAny<CancellationToken>()),
        Times.Once);

    fixture.UnitOfWork.Verify(x => x.SaveChangesAsync(
        It.IsAny<CancellationToken>()),
        Times.Once);
}



[Theory]
[InlineData(true)]
[InlineData(false)]
public async Task StaffReassignment_AllowsValidReminderUpdate(
    bool personalReminder)
{
    var fixture = new ScheduledTaskFixture();

    fixture.SimulateStaffReassignment();

    var task = personalReminder
        ? fixture.PersonalTask
        : fixture.NewAreaTask;

    var originalId = task.Id;
    var originalOwner = task.OwnerId;
    var originalArea = task.FarmingAreaId;
    var originalCreatedAt = task.CreatedAt;

    var result = await fixture.Service.UpdateAsync(
        fixture.Staff.Id,
        task.Id,
        new UpdateScheduledTaskRequest(
            Title: "Updated reminder",
            IsEnabled: false));

    Assert.True(result.Success);

    Assert.Equal(originalId, task.Id);
    Assert.Equal(originalOwner, task.OwnerId);
    Assert.Equal(originalArea, task.FarmingAreaId);
    Assert.Equal(originalCreatedAt, task.CreatedAt);

    Assert.Equal("Updated reminder", task.Title);
    Assert.False(task.IsEnabled);
    Assert.Null(task.NextRunAt);
    Assert.NotNull(task.UpdatedAt);

    fixture.TaskRepository.Verify(x => x.Update(task),
        Times.Once);

    fixture.UnitOfWork.Verify(x => x.SaveChangesAsync(
        It.IsAny<CancellationToken>()),
        Times.Once);
}



[Fact]
public async Task StaffReassignment_AllowsPersonalReminderToggle()
{
    var fixture = new ScheduledTaskFixture();

    fixture.SimulateStaffReassignment();

    var result = await fixture.Service.ToggleAsync(
        fixture.Staff.Id,
        fixture.PersonalTask.Id,
        false);

    Assert.True(result.Success);

    Assert.False(fixture.PersonalTask.IsEnabled);
    Assert.Null(fixture.PersonalTask.NextRunAt);
    Assert.Null(fixture.PersonalTask.FarmingAreaId);

    fixture.UnitOfWork.Verify(x => x.SaveChangesAsync(
        It.IsAny<CancellationToken>()),
        Times.Once);
}



[Fact]
public async Task StaffReassignment_AllowsPersonalReminderDeletion()
{
    var fixture = new ScheduledTaskFixture();

    fixture.SimulateStaffReassignment();

    var result = await fixture.Service.DeleteAsync(
        fixture.Staff.Id,
        fixture.PersonalTask.Id);

    Assert.True(result.Success);

    fixture.TaskRepository.Verify(x => x.Remove(
        fixture.PersonalTask),
        Times.Once);

    fixture.UnitOfWork.Verify(x => x.SaveChangesAsync(
        It.IsAny<CancellationToken>()),
        Times.Once);
}

}

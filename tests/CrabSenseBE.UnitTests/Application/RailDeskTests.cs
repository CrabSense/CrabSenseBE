using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.UnitTests.Application;

public class RailDeskTests
{
    [Fact]
    public async Task Limits_and_capture_round_trip_and_staff_is_rejected()
    {
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var area = new FarmingArea { Code = "AREA-A01", Name = "Nha 1" };
        var row = new FarmingRow { FarmingAreaId = area.Id, Code = "DAY-A01", Name = "Day 1" };
        var box = new Box { FarmingRowId = row.Id, Code = "B-01" };
        var device = new Device { DeviceCode = "RailCam-01", FarmingAreaId = area.Id, DeviceType = "esp32" };
        var admin = Person(UserRole.SystemAdministrator, "qtht");
        var farmAdmin = Person(UserRole.FarmAdministrator, "qtvt");
        area.Administrators.Add(farmAdmin);
        var manager = Person(UserRole.FarmManager, "qlt");
        var staff = Person(UserRole.FarmStaff, "nv");
        db.AddRange(area, row, box, device, admin, farmAdmin, manager, staff);
        db.FarmManagerAssignments.Add(new FarmManagerAssignment
        {
            ManagerUserId = manager.Id,
            FarmingAreaId = area.Id,
            AssignedByUserId = farmAdmin.Id
        });
        db.FarmStaffAssignments.Add(new FarmStaffAssignment
        {
            StaffUserId = staff.Id,
            ManagerUserId = manager.Id,
            FarmingAreaId = area.Id,
            AssignedByUserId = farmAdmin.Id
        });
        await db.SaveChangesAsync();

        var railId = await Desk(db, admin.Id).RegisterAsync(area.Id, device.Id, "RAY-01", row.Id, null);
        await Desk(db, admin.Id).SetLimitsAsync(railId, 800, 600);
        await Desk(db, farmAdmin.Id).AssignSlotAsync(railId, box.Id, 0, 0);
        await Desk(db, admin.Id).ConfirmStopAsync(railId, box.Id, 100, 100);
        await Desk(db, manager.Id).RequestCaptureAsync(railId, box.Id);

        var status = await Desk(db, manager.Id).StatusAsync(railId);
        status.SchedulePaused.Should().BeTrue();
        status.MaxX.Should().Be(800);
        status.Waiting.Should().Be(1);
        (await db.RailBoxSlots.SingleAsync()).StopStatus.Should().Be("valid");
        (await db.OperationLogs.CountAsync(x => x.EntityId == railId)).Should().BeGreaterThan(0);

        var act = () => Desk(db, staff.Id).RequestCaptureAsync(railId, box.Id);
        var error = await act.Should().ThrowAsync<AppException>();
        error.Which.Message.Should().Be("BR-83");
    }

    private static RailDesk Desk(AppDbContext db, Guid userId)
        => new(new UnitOfWork(db), new FixedUser(userId));

    private static AppUser Person(UserRole role, string name) => new()
    {
        Username = name,
        Email = name + "@trang.local",
        PasswordHash = "x",
        FullName = name,
        Role = role,
        IsActive = true
    };

    private sealed class FixedUser(Guid userId) : ICurrentUserService
    {
        public Guid UserId => userId;
        public bool IsAuthenticated => true;
    }
}

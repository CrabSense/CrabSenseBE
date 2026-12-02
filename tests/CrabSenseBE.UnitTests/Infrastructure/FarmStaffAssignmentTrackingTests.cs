
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CrabSenseBE.UnitTests.Infrastructure;

public class FarmStaffAssignmentTrackingTests
{
    private static AppDbContext CreateContext()
    {
        var options =
            new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(
                    "Host=127.0.0.1;" +
                    "Port=1;" +
                    "Database=wf01_tracking_only;" +
                    "Username=unused;" +
                    "Password=unused")
                .Options;

        return new AppDbContext(options);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Reassign_TrackedEntityUpdatesForeignKeysAndNavigations(
        bool changeArea,
        bool changeManager)
    {
        using var context = CreateContext();

        var administrator = new AppUser
        {
            Id = Guid.NewGuid(),
            Role = UserRole.FarmAdministrator,
            IsActive = true
        };

        var currentManager = new AppUser
        {
            Id = Guid.NewGuid(),
            Role = UserRole.FarmManager,
            IsActive = true,
            OwningFarmAdministratorId = administrator.Id
        };

        var otherManager = new AppUser
        {
            Id = Guid.NewGuid(),
            Role = UserRole.FarmManager,
            IsActive = true,
            OwningFarmAdministratorId = administrator.Id
        };

        var staff = new AppUser
        {
            Id = Guid.NewGuid(),
            Role = UserRole.FarmStaff,
            IsActive = true,
            OwningFarmAdministratorId = administrator.Id
        };

        var currentArea = new FarmingArea
        {
            Id = Guid.NewGuid(),
            Code = "TRACKING-AREA-1",
            Name = "Current Area"
        };

        var otherArea = new FarmingArea
        {
            Id = Guid.NewGuid(),
            Code = "TRACKING-AREA-2",
            Name = "Other Area"
        };

        var targetManager = changeManager
            ? otherManager
            : currentManager;

        var targetArea = changeArea
            ? otherArea
            : currentArea;

        var currentMembership = new FarmManagerAssignment
        {
            ManagerUserId = currentManager.Id,
            Manager = currentManager,
            FarmingAreaId = currentArea.Id,
            FarmingArea = currentArea,
            AssignedByUserId = administrator.Id,
            AssignedBy = administrator
        };

        var targetMembership = new FarmManagerAssignment
        {
            ManagerUserId = targetManager.Id,
            Manager = targetManager,
            FarmingAreaId = targetArea.Id,
            FarmingArea = targetArea,
            AssignedByUserId = administrator.Id,
            AssignedBy = administrator
        };

        var assignment = new FarmStaffAssignment
        {
            StaffUserId = staff.Id,
            Staff = staff,
            ManagerUserId = currentManager.Id,
            Manager = currentManager,
            FarmingAreaId = currentArea.Id,
            FarmingArea = currentArea,
            AssignedByUserId = administrator.Id,
            AssignedBy = administrator,
            UpdatedAt = new DateTime(
                2026, 1, 1, 8, 0, 0,
                DateTimeKind.Utc)
        };

        context.AttachRange(
            administrator,
            currentManager,
            otherManager,
            staff,
            currentArea,
            otherArea,
            currentMembership,
            targetMembership,
            assignment);

        context.ChangeTracker.DetectChanges();

        context.ChangeTracker.HasChanges()
            .Should().BeFalse();

        var originalAssignmentId = assignment.Id;
        var originalCreatedAt = assignment.CreatedAt;
        var originalOwnerId = staff.OwningFarmAdministratorId;

        var changedAt = new DateTime(
            2026, 1, 2, 8, 0, 0,
            DateTimeKind.Utc);

        assignment.Reassign(
            targetArea.Id,
            targetManager.Id,
            administrator.Id,
            changedAt);

        context.ChangeTracker.DetectChanges();

        var entry = context.Entry(assignment);

        entry.State.Should().Be(EntityState.Modified);

        assignment.Id.Should().Be(originalAssignmentId);
        assignment.CreatedAt.Should().Be(originalCreatedAt);

        assignment.StaffUserId.Should().Be(staff.Id);
        assignment.Staff.Should().BeSameAs(staff);

        assignment.FarmingAreaId.Should().Be(targetArea.Id);
        assignment.FarmingArea.Should().BeSameAs(targetArea);

        assignment.ManagerUserId.Should().Be(targetManager.Id);
        assignment.Manager.Should().BeSameAs(targetManager);

        assignment.AssignedByUserId
            .Should().Be(administrator.Id);

        assignment.AssignedBy
            .Should().BeSameAs(administrator);

        assignment.UpdatedAt.Should().Be(changedAt);

        entry.Property(x => x.Id)
            .IsModified.Should().BeFalse();

        entry.Property(x => x.StaffUserId)
            .IsModified.Should().BeFalse();

        entry.Property(x => x.CreatedAt)
            .IsModified.Should().BeFalse();

        entry.Property(x => x.FarmingAreaId)
            .IsModified.Should().Be(changeArea);

        entry.Property(x => x.ManagerUserId)
            .IsModified.Should().Be(changeManager);

        entry.Property(x => x.AssignedByUserId)
            .IsModified.Should().BeFalse();

        entry.Property(x => x.UpdatedAt)
            .IsModified.Should().BeTrue();

        staff.OwningFarmAdministratorId
            .Should().Be(originalOwnerId);

        staff.Role.Should().Be(UserRole.FarmStaff);
        staff.IsActive.Should().BeTrue();

        context.ChangeTracker
            .Entries<AppUser>()
            .Should().OnlyContain(
                item => item.State == EntityState.Unchanged);

        context.ChangeTracker
            .Entries<FarmingArea>()
            .Should().OnlyContain(
                item => item.State == EntityState.Unchanged);

        context.ChangeTracker
            .Entries<FarmManagerAssignment>()
            .Should().OnlyContain(
                item => item.State == EntityState.Unchanged);

        context.ChangeTracker
            .Entries<FarmStaffAssignment>()
            .Should().ContainSingle();

        context.ChangeTracker.Entries()
            .Where(item =>
                item.State == EntityState.Added
                || item.State == EntityState.Deleted)
            .Should().BeEmpty();
    }

    [Fact]
    public void Reassign_ChangesPreviousAssignmentActor()
    {
        using var context = CreateContext();

        var administrator = new AppUser
        {
            Role = UserRole.FarmAdministrator,
            IsActive = true
        };

        var previousActor = new AppUser
        {
            Role = UserRole.SystemAdministrator,
            IsActive = true
        };

        var currentManager = new AppUser
        {
            Role = UserRole.FarmManager,
            OwningFarmAdministratorId = administrator.Id
        };

        var targetManager = new AppUser
        {
            Role = UserRole.FarmManager,
            OwningFarmAdministratorId = administrator.Id
        };

        var staff = new AppUser
        {
            Role = UserRole.FarmStaff,
            OwningFarmAdministratorId = administrator.Id
        };

        var area = new FarmingArea
        {
            Code = "TRACKING-ACTOR",
            Name = "Tracking Actor Area"
        };

        var currentMembership = new FarmManagerAssignment
        {
            ManagerUserId = currentManager.Id,
            Manager = currentManager,
            FarmingAreaId = area.Id,
            FarmingArea = area,
            AssignedByUserId = administrator.Id,
            AssignedBy = administrator
        };

        var targetMembership = new FarmManagerAssignment
        {
            ManagerUserId = targetManager.Id,
            Manager = targetManager,
            FarmingAreaId = area.Id,
            FarmingArea = area,
            AssignedByUserId = administrator.Id,
            AssignedBy = administrator
        };

        var assignment = new FarmStaffAssignment
        {
            StaffUserId = staff.Id,
            Staff = staff,
            ManagerUserId = currentManager.Id,
            Manager = currentManager,
            FarmingAreaId = area.Id,
            FarmingArea = area,
            AssignedByUserId = previousActor.Id,
            AssignedBy = previousActor
        };

        context.AttachRange(
            administrator,
            previousActor,
            currentManager,
            targetManager,
            staff,
            area,
            currentMembership,
            targetMembership,
            assignment);

        context.ChangeTracker.DetectChanges();

        assignment.Reassign(
            area.Id,
            targetManager.Id,
            administrator.Id,
            DateTime.UtcNow);

        context.ChangeTracker.DetectChanges();

        assignment.AssignedByUserId
            .Should().Be(administrator.Id);

        assignment.AssignedBy
            .Should().BeSameAs(administrator);

        context.Entry(assignment)
            .Property(x => x.AssignedByUserId)
            .IsModified.Should().BeTrue();

        context.Entry(previousActor)
            .State.Should().Be(EntityState.Unchanged);

        context.Entry(administrator)
            .State.Should().Be(EntityState.Unchanged);
    }

    [Fact]
    public void Reassign_NoOpDoesNotProduceTrackedChanges()
    {
        using var context = CreateContext();

        var assignment = new FarmStaffAssignment
        {
            StaffUserId = Guid.NewGuid(),
            ManagerUserId = Guid.NewGuid(),
            FarmingAreaId = Guid.NewGuid(),
            AssignedByUserId = Guid.NewGuid()
        };

        context.Attach(assignment);

        assignment.Reassign(
            assignment.FarmingAreaId,
            assignment.ManagerUserId,
            Guid.NewGuid(),
            DateTime.UtcNow);

        context.ChangeTracker.DetectChanges();

        context.Entry(assignment)
            .State.Should().Be(EntityState.Unchanged);

        context.ChangeTracker.HasChanges()
            .Should().BeFalse();
    }
}

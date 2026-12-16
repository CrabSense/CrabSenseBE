using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Application.DTOs.Auth;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using FluentAssertions;
using Moq;
using CrabSenseBE.UnitTests;

namespace CrabSenseBE.UnitTests.Application;

/// <summary>
/// Ma trận quản trị tài khoản: SystemAdministrator quản lý tất cả,
/// FarmAdministrator chỉ Manager/Staff trong khu được giao, chặn tự vô hiệu hoá.
/// </summary>
public class UserAdminServiceTests
{
    private readonly Mock<IUnitOfWork> _uow = new();
    private readonly Mock<IRepository<AppUser>> _users = new();
    private readonly Mock<IRepository<FarmingArea>> _areas = new();
    private readonly List<AppUser> _store = new();
    private readonly List<FarmingArea> _areaStore = new();
    private readonly List<FarmManagerAssignment> _managerAssignments = new();
    private readonly List<FarmStaffAssignment> _staffAssignments = new();

    public UserAdminServiceTests()
    {
        _users.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _store.ToList());
        _users.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => _store.FirstOrDefault(u => u.Id == id));
        _users.Setup(r => r.Update(It.IsAny<AppUser>()));
        _areas.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<FarmingArea, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<FarmingArea, bool>> predicate, CancellationToken _) =>
                _areaStore.AsQueryable().Where(predicate).ToList());
        _areas.Setup(r => r.Query())
            .Returns(() => _areaStore.AsQueryable());
        var managers = new Mock<IRepository<FarmManagerAssignment>>();
        managers.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _managerAssignments.ToList());
        managers.Setup(r => r.FirstOrDefaultAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<FarmManagerAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<FarmManagerAssignment, bool>> predicate, CancellationToken _) =>
                _managerAssignments.AsQueryable().FirstOrDefault(predicate));
        managers.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<FarmManagerAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                System.Linq.Expressions.Expression<Func<FarmManagerAssignment, bool>> predicate,
                CancellationToken _) => _managerAssignments.Where(predicate.Compile()).ToList());
        managers.Setup(r => r.AnyAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<FarmManagerAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                System.Linq.Expressions.Expression<Func<FarmManagerAssignment, bool>> predicate,
                CancellationToken _) => _managerAssignments.Any(predicate.Compile()));
        managers.Setup(r => r.AddAsync(
                It.IsAny<FarmManagerAssignment>(), It.IsAny<CancellationToken>()))
            .Callback<FarmManagerAssignment, CancellationToken>((item, _) =>
                _managerAssignments.Add(item))
            .Returns(Task.CompletedTask);
        managers.Setup(r => r.Remove(It.IsAny<FarmManagerAssignment>()))
            .Callback<FarmManagerAssignment>(item => _managerAssignments.Remove(item));
        var staff = new Mock<IRepository<FarmStaffAssignment>>();
        staff.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _staffAssignments.ToList());
        staff.Setup(r => r.FirstOrDefaultAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<FarmStaffAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<FarmStaffAssignment, bool>> predicate, CancellationToken _) =>
                _staffAssignments.AsQueryable().FirstOrDefault(predicate));
        staff.Setup(r => r.AnyAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<FarmStaffAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                System.Linq.Expressions.Expression<Func<FarmStaffAssignment, bool>> predicate,
                CancellationToken _) => _staffAssignments.Any(predicate.Compile()));

                staff.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<
                    Func<FarmStaffAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                System.Linq.Expressions.Expression<
                    Func<FarmStaffAssignment, bool>> predicate,
                CancellationToken _) =>
                _staffAssignments
                    .Where(predicate.Compile())
                    .ToList());

        staff.Setup(r => r.AddAsync(
                It.IsAny<FarmStaffAssignment>(),
                It.IsAny<CancellationToken>()))
            .Callback<FarmStaffAssignment, CancellationToken>(
                (assignment, _) =>
                    _staffAssignments.Add(assignment))
            .Returns(Task.CompletedTask);

        staff.Setup(r => r.Remove(
                It.IsAny<FarmStaffAssignment>()))
            .Callback<FarmStaffAssignment>(
                assignment =>
                    _staffAssignments.Remove(assignment));
        _uow.Setup(u => u.Users).Returns(_users.Object);
        _uow.Setup(u => u.FarmingAreas).Returns(_areas.Object);
        _uow.Setup(u => u.FarmManagerAssignments).Returns(managers.Object);
        _uow.Setup(u => u.FarmStaffAssignments).Returns(staff.Object);
        _uow.Setup(u => u.CrabLots).Returns(EmptyRepo<CrabLot>().Object);
        _uow.Setup(u => u.CrabLotAreas).Returns(EmptyRepo<CrabLotArea>().Object);
        _uow.Setup(u => u.OperationLogs).Returns(EmptyRepo<OperationLog>().Object);
        _uow.Setup(u => u.GetFarmAdministratorAreaAssignmentsAsync(
                It.IsAny<IReadOnlyCollection<Guid>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> userIds, CancellationToken _) =>
                (IReadOnlyDictionary<Guid, IReadOnlyCollection<Guid>>)_areaStore
                    .SelectMany(area => area.Administrators
                        .Where(admin => userIds.Contains(admin.Id))
                        .Select(admin => new { UserId = admin.Id, FarmingAreaId = area.Id }))
                    .GroupBy(row => row.UserId)
                    .ToDictionary(
                        group => group.Key,
                        group => (IReadOnlyCollection<Guid>)group.Select(row => row.FarmingAreaId).ToList()));
        _uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        _uow.SetupSerializableExecution<ApiResponse<UserDto>>();

        _uow.SetupSerializableExecution<ApiResponse>();
    }

    private UserAdminService Create() => new(_uow.Object);

    private AppUser Add(UserRole role, bool isActive = true)
    {
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            Username = $"{role}_{Guid.NewGuid():N}"[..18],
            Email = $"{Guid.NewGuid():N}@example.com",
            FullName = "Test",
            PasswordHash = "hash",
            Role = role,
            IsActive = isActive,

            OwningFarmAdministratorId =
                role is UserRole.FarmManager or UserRole.FarmStaff
                    ? AreaOne.Administrators
                        .SingleOrDefault()?.Id
                    : null,

            RefreshToken = "refresh",
            RefreshTokenExpiry = DateTime.UtcNow.AddDays(10)
        };
        _store.Add(user);
        if (role == UserRole.FarmManager)
            _managerAssignments.Add(new FarmManagerAssignment
            {
                ManagerUserId = user.Id,
                FarmingAreaId = AreaOne.Id,
                AssignedByUserId = Guid.NewGuid()
            });
        if (role == UserRole.FarmStaff)
            _staffAssignments.Add(new FarmStaffAssignment
            {
                StaffUserId = user.Id,
                ManagerUserId = Guid.NewGuid(),
                FarmingAreaId = AreaOne.Id,
                AssignedByUserId = Guid.NewGuid()
            });
        return user;
    }

    private FarmingArea AreaOne
    {
        get
        {
            if (_areaStore.Count == 0)
                _areaStore.Add(new FarmingArea
                {
                    Id = Guid.NewGuid(),
                    Code = "AREA-1",
                    Name = "Area 1"
                });
            return _areaStore[0];
        }
    }

    private AppUser AddFarmAdministrator()
    {
        var administrator = Add(UserRole.FarmAdministrator);
        AreaOne.Administrators.Add(administrator);
        return administrator;
    }


[Fact]
public async Task SystemAdministrator_SeesEveryRole()
{
    var systemAdministrator =
        Add(UserRole.SystemAdministrator);

    var farmAdministrator =
        AddFarmAdministrator();

    Add(UserRole.FarmManager);
    Add(UserRole.FarmStaff);

    var result = await Create().ListAsync(
        UserRole.SystemAdministrator,
        systemAdministrator.Id);

    var users = result.Data!;

    users.Should().HaveCount(4);

    users.Single(
            user => user.Id == farmAdministrator.Id)
        .FarmingAreaIds
        .Should().Contain(AreaOne.Id);
}


    [Fact]
    public async Task FarmAdministrator_SeesOnlyManagerAndStaff()
    {
        var admin = AddFarmAdministrator();
        Add(UserRole.FarmManager);
        Add(UserRole.FarmStaff);
        var otherArea = new FarmingArea
        {
            Id = Guid.NewGuid(),
            Code = "AREA-2",
            Name = "Area 2"
        };
        _areaStore.Add(otherArea);
        _store.Add(new AppUser
        {
            Id = Guid.NewGuid(),
            Username = "other_farm_staff",
            Email = "other@example.com",
            FullName = "Other",
            Role = UserRole.FarmStaff
        });
        _staffAssignments.Add(new FarmStaffAssignment
        {
            StaffUserId = _store[^1].Id,
            ManagerUserId = Guid.NewGuid(),
            FarmingAreaId = otherArea.Id,
            AssignedByUserId = Guid.NewGuid()
        });

        var result = await Create().ListAsync(UserRole.FarmAdministrator, admin.Id);

        result.Data!.Select(u => u.Role).Should().BeEquivalentTo(
            new[] { nameof(UserRole.FarmManager), nameof(UserRole.FarmStaff) });
    }


[Fact]
public async Task FarmAdministrator_CannotDisableSystemAdministrator()
{
    var administrator = AddFarmAdministrator();

    var target = Add(
        UserRole.SystemAdministrator);

    var act = () => Create().SetActiveAsync(
        target.Id,
        false,
        UserRole.FarmAdministrator,
        administrator.Id);

    (await act.Should().ThrowAsync<AppException>())
        .Which.StatusCode.Should().Be(403);

    target.IsActive.Should().BeTrue();

    _uow.Verify(
        unit => unit.SaveChangesAsync(
            It.IsAny<CancellationToken>()),
        Times.Never);
}


    [Fact]
    public async Task DisablingAUser_RevokesRefreshTokenSessions()
    {
        var admin = AddFarmAdministrator();
        var target = Add(UserRole.FarmStaff);

        var result = await Create().SetActiveAsync(
            target.Id, false, UserRole.FarmAdministrator, admin.Id);

        result.Success.Should().BeTrue();
        target.IsActive.Should().BeFalse();
        target.RefreshToken.Should().BeNull();
        target.RefreshTokenExpiry.Should().BeNull();
        target.TokenVersion.Should().Be(1);
    }

    [Fact]
    public async Task CannotDisableSelf()
    {
        var me = Add(UserRole.FarmAdministrator);

        var act = () => Create().SetActiveAsync(
            me.Id, false, UserRole.FarmAdministrator, me.Id);

        await act.Should().ThrowAsync<AppException>();
        me.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task ResetPassword_RejectsShortPassword()
    {
        var target = Add(UserRole.FarmStaff);

        var act = () => Create().ResetPasswordAsync(
            target.Id, "1234", UserRole.FarmAdministrator, Guid.NewGuid());

        await act.Should().ThrowAsync<AppException>();
    }

    [Fact]
    public async Task AdministratorResetCannotReplaceSystemAdministratorCredentials()
    {
        var admin = Add(UserRole.SystemAdministrator);
        var target = Add(UserRole.SystemAdministrator);
        var before = target.PasswordHash;
        var act = () => Create().ResetPasswordAsync(
            target.Id, "NewSecret!123", UserRole.SystemAdministrator, admin.Id);
        await act.Should().ThrowAsync<AppException>();
        target.PasswordHash.Should().Be(before);
        _users.Verify(r => r.Update(It.IsAny<AppUser>()), Times.Never);
    }

    [Fact]
    public async Task ResetPassword_HashesAndRevokesSessions()
    {
        var admin = AddFarmAdministrator();
        var target = Add(UserRole.FarmStaff);

        var result = await Create().ResetPasswordAsync(
            target.Id, "NewSecret!123", UserRole.FarmAdministrator, admin.Id);

        result.Success.Should().BeTrue();
        target.PasswordHash.Should().NotBe("hash");
        BCrypt.Net.BCrypt.Verify("NewSecret!123", target.PasswordHash).Should().BeTrue();
        target.RefreshToken.Should().BeNull();
        target.TokenVersion.Should().Be(1);
    }

    [Fact]
    public async Task ChangingRole_revokes_existing_access_and_refresh_tokens()
    {
        var admin = AddFarmAdministrator();

        var responsibleManager = Add(UserRole.FarmManager);
        var staff = Add(UserRole.FarmStaff);

        // Configure a valid existing Staff assignment.
        var existingAssignment = _staffAssignments.Single(
            item => item.StaffUserId == staff.Id);

        existingAssignment.ManagerUserId =
            responsibleManager.Id;

        existingAssignment.AssignedByUserId =
            admin.Id;

        var originalUserId = staff.Id;
        var originalOwnerId = staff.OwningFarmAdministratorId;

        staff.RefreshTokenHash = "existing-token-hash";

        var originalTokenVersion = staff.TokenVersion;
        var originalRefreshTokenVersion =
            staff.RefreshTokenVersion;

        var result = await Create().ChangeRoleAsync(
            staff.Id,
            new CrabSenseBE.Application.DTOs.Auth.ChangeUserRoleRequest(
                nameof(UserRole.FarmManager),
                null),
            UserRole.FarmAdministrator,
            admin.Id);

        result.Success.Should().BeTrue();

        staff.Id.Should().Be(originalUserId);
        staff.Role.Should().Be(UserRole.FarmManager);

        staff.OwningFarmAdministratorId
            .Should().Be(originalOwnerId);

        staff.OwningFarmAdministratorId
            .Should().Be(admin.Id);

        staff.TokenVersion.Should()
            .Be(originalTokenVersion + 1);

        staff.RefreshTokenVersion.Should()
            .Be(originalRefreshTokenVersion + 1);

        staff.RefreshToken.Should().BeNull();
        staff.RefreshTokenHash.Should().BeNull();
        staff.RefreshTokenExpiry.Should().BeNull();

        _staffAssignments.Should().NotContain(
            item => item.StaffUserId == staff.Id);

        _managerAssignments.Should().ContainSingle(
            item => item.ManagerUserId == staff.Id
                && item.FarmingAreaId == AreaOne.Id
                && item.AssignedByUserId == admin.Id);

        result.Data!.FarmingAreaIds
            .Should().Equal(AreaOne.Id);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Administrator_updates_manager_to_two_areas_without_duplicates()
    {
        var admin = AddFarmAdministrator();
        var areaB = AddArea("AREA-2", admin);
        var manager = Add(UserRole.FarmManager);

        var result = await Create().UpdateManagerFarmingAreasAsync(
            manager.Id,
            new CrabSenseBE.Application.DTOs.Auth.UpdateManagerFarmingAreasRequest(
                [AreaOne.Id, areaB.Id, areaB.Id]),
            UserRole.FarmAdministrator,
            admin.Id);

        result.Data!.FarmingAreaId.Should().BeNull();
        result.Data.FarmingAreaIds.Should().BeEquivalentTo([AreaOne.Id, areaB.Id]);
        _managerAssignments
            .Where(item => item.ManagerUserId == manager.Id)
            .Select(item => item.FarmingAreaId)
            .Should().BeEquivalentTo([AreaOne.Id, areaB.Id]);

        manager.OwningFarmAdministratorId
            .Should().Be(admin.Id);

        _managerAssignments.Should().ContainSingle(item =>
            item.ManagerUserId == manager.Id
            && item.FarmingAreaId == areaB.Id
            && item.AssignedByUserId == admin.Id);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Administrator_cannot_manage_whole_manager_account_with_foreign_area()
    {
        var adminA = AddFarmAdministrator();
        var adminB = Add(UserRole.FarmAdministrator);
        var areaB = AddArea("AREA-B", adminB);
        var manager = Add(UserRole.FarmManager);
        _managerAssignments.Add(new FarmManagerAssignment
        {
            ManagerUserId = manager.Id,
            FarmingAreaId = areaB.Id,
            AssignedByUserId = adminB.Id
        });

        var act = () => Create().SetActiveAsync(
            manager.Id, false, UserRole.FarmAdministrator, adminA.Id);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(403);
        manager.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task Administrator_cannot_add_own_area_to_foreign_manager()
    {
        var adminA = AddFarmAdministrator();

        var adminB = Add(UserRole.FarmAdministrator);
        var areaB = AddArea("AREA-B", adminB);

        var manager = Add(UserRole.FarmManager);

        manager.OwningFarmAdministratorId = adminB.Id;

        _managerAssignments.RemoveAll(item =>
            item.ManagerUserId == manager.Id);

        _managerAssignments.Add(new FarmManagerAssignment
        {
            ManagerUserId = manager.Id,
            FarmingAreaId = areaB.Id,
            AssignedByUserId = adminB.Id
        });

        var act = () => Create().UpdateManagerFarmingAreasAsync(
            manager.Id,
            new CrabSenseBE.Application.DTOs.Auth
                .UpdateManagerFarmingAreasRequest(
                    [areaB.Id, AreaOne.Id]),
            UserRole.FarmAdministrator,
            adminA.Id);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(404);

        manager.OwningFarmAdministratorId
            .Should().Be(adminB.Id);

        _managerAssignments
            .Where(item => item.ManagerUserId == manager.Id)
            .Select(item => item.FarmingAreaId)
            .Should().Equal(areaB.Id);

        _managerAssignments.Should().ContainSingle(item =>
            item.ManagerUserId == manager.Id
            && item.FarmingAreaId == areaB.Id
            && item.AssignedByUserId == adminB.Id);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Cannot_remove_manager_area_while_staff_is_still_assigned()
    {
        var admin = AddFarmAdministrator();
        var areaB = AddArea("AREA-2", admin);
        var manager = Add(UserRole.FarmManager);
        _managerAssignments.Add(new FarmManagerAssignment
        {
            ManagerUserId = manager.Id,
            FarmingAreaId = areaB.Id,
            AssignedByUserId = admin.Id
        });
        _staffAssignments.Add(new FarmStaffAssignment
        {
            StaffUserId = Guid.NewGuid(),
            ManagerUserId = manager.Id,
            FarmingAreaId = areaB.Id,
            AssignedByUserId = admin.Id
        });

        var act = () => Create().UpdateManagerFarmingAreasAsync(
            manager.Id,
            new CrabSenseBE.Application.DTOs.Auth.UpdateManagerFarmingAreasRequest(
                [AreaOne.Id]),
            UserRole.FarmAdministrator,
            admin.Id);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(409);
        _managerAssignments.Should().Contain(item =>
            item.ManagerUserId == manager.Id && item.FarmingAreaId == areaB.Id);
    }

    [Theory]
    [InlineData("None", false)]
    [InlineData("Legacy", false)]
    [InlineData("Inactive", false)]
    [InlineData("ForeignOwner", false)]
    [InlineData("Valid", true)]
    public async Task Manager_area_removal_requires_valid_active_lot_coverage(
        string replacementType,
        bool shouldSucceed)
    {
        var admin = AddFarmAdministrator();
        var areaB = AddArea("AREA-2", admin);
        var manager = Add(UserRole.FarmManager);
        _managerAssignments.Add(new FarmManagerAssignment
        {
            ManagerUserId = manager.Id,
            FarmingAreaId = areaB.Id,
            AssignedByUserId = admin.Id
        });

        if (replacementType != "None")
        {
            var replacementManager = Add(UserRole.FarmManager);

            if (replacementType == "Legacy")
            {
                replacementManager.OwningFarmAdministratorId = null;
            }
            else if (replacementType == "Inactive")
            {
                replacementManager.IsActive = false;
            }
            else if (replacementType == "ForeignOwner")
            {
                var foreignAdmin = Add(UserRole.FarmAdministrator);

                replacementManager.OwningFarmAdministratorId =
                    foreignAdmin.Id;
            }

            _managerAssignments.Add(new FarmManagerAssignment
            {
                ManagerUserId = replacementManager.Id,
                FarmingAreaId = areaB.Id,
                AssignedByUserId = admin.Id
            });
        }

        var lotId = Guid.NewGuid();
        var lots = new Mock<IRepository<CrabLot>>();
        lots.Setup(item => item.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new CrabLot
                {
                    Id = lotId,
                    LotCode = "LOT-AB",
                    Status = "Allocating",
                    ClosedAt = null
                }
            });
        var links = new Mock<IRepository<CrabLotArea>>();
        links.Setup(item => item.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new CrabLotArea { CrabLotId = lotId, FarmingAreaId = AreaOne.Id },
                new CrabLotArea { CrabLotId = lotId, FarmingAreaId = areaB.Id }
            });
        _uow.Setup(unit => unit.CrabLots).Returns(lots.Object);
        _uow.Setup(unit => unit.CrabLotAreas).Returns(links.Object);

        var act = () => Create().UpdateManagerFarmingAreasAsync(
            manager.Id,
            new CrabSenseBE.Application.DTOs.Auth.UpdateManagerFarmingAreasRequest(
                [AreaOne.Id]),
            UserRole.FarmAdministrator,
            admin.Id);

        if (shouldSucceed)
        {
            var result = await act();

            result.Success.Should().BeTrue();

            _managerAssignments
                .Where(item => item.ManagerUserId == manager.Id)
                .Select(item => item.FarmingAreaId)
                .Should().Equal(AreaOne.Id);

            _uow.Verify(
                unit => unit.SaveChangesAsync(
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }
        else
        {
            (await act.Should().ThrowAsync<AppException>())
                .Which.StatusCode.Should().Be(409);

            _managerAssignments
                .Where(item => item.ManagerUserId == manager.Id)
                .Select(item => item.FarmingAreaId)
                .Should().BeEquivalentTo([AreaOne.Id, areaB.Id]);

            _uow.Verify(
                unit => unit.SaveChangesAsync(
                    It.IsAny<CancellationToken>()),
                Times.Never);
        }

        manager.OwningFarmAdministratorId
            .Should().Be(admin.Id);
    }

    [Fact]
    public async Task Multi_area_manager_cannot_change_to_staff_and_leave_assignments()
    {
        var admin = AddFarmAdministrator();
        var areaB = AddArea("AREA-2", admin);
        var manager = Add(UserRole.FarmManager);
        _managerAssignments.Add(new FarmManagerAssignment
        {
            ManagerUserId = manager.Id,
            FarmingAreaId = areaB.Id,
            AssignedByUserId = admin.Id
        });

        var act = () => Create().ChangeRoleAsync(
            manager.Id,
            new CrabSenseBE.Application.DTOs.Auth.ChangeUserRoleRequest(
                nameof(UserRole.FarmStaff), Guid.NewGuid()),
            UserRole.FarmAdministrator,
            admin.Id);

        await act.Should().ThrowAsync<AppException>();
        manager.Role.Should().Be(UserRole.FarmManager);
        _managerAssignments.Count(item => item.ManagerUserId == manager.Id)
            .Should().Be(2);
    }

    [Fact]
    public async Task Unsupported_FarmAdministrator_transition_IsBlockedWithoutStaleAssignments()
    {
        var administrator = AddFarmAdministrator();
        var systemId = Add(UserRole.SystemAdministrator).Id;

        var act = () => Create().ChangeRoleAsync(
            administrator.Id,
            new CrabSenseBE.Application.DTOs.Auth.ChangeUserRoleRequest(
                nameof(UserRole.FarmManager), null),
            UserRole.SystemAdministrator,
            systemId);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(400);
        administrator.Role.Should().Be(UserRole.FarmAdministrator);
        administrator.TokenVersion.Should().Be(0);
    }


[Fact]
public async Task Legacy_single_area_manager_keeps_singular_compatibility_field()
{
    var systemAdministrator =
        Add(UserRole.SystemAdministrator);

    var manager = Add(UserRole.FarmManager);

    var result = await Create().GetByIdAsync(
        manager.Id,
        UserRole.SystemAdministrator,
        systemAdministrator.Id);

    result.Data!.FarmingAreaId
        .Should().Be(AreaOne.Id);

    result.Data.FarmingAreaIds
        .Should().Equal(AreaOne.Id);
}


    [Fact]
    public async Task Administrator_cannot_assign_owned_manager_to_foreign_area()
    {
        var adminA = AddFarmAdministrator();

        var adminB = Add(UserRole.FarmAdministrator);
        var areaB = AddArea("AREA-B", adminB);

        var manager = Add(UserRole.FarmManager);

        var act = () => Create().UpdateManagerFarmingAreasAsync(
            manager.Id,
            new CrabSenseBE.Application.DTOs.Auth
                .UpdateManagerFarmingAreasRequest(
                    [AreaOne.Id, areaB.Id]),
            UserRole.FarmAdministrator,
            adminA.Id);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(403);

        manager.OwningFarmAdministratorId
            .Should().Be(adminA.Id);

        _managerAssignments
            .Where(item => item.ManagerUserId == manager.Id)
            .Select(item => item.FarmingAreaId)
            .Should().Equal(AreaOne.Id);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData(UserRole.SystemAdministrator)]
    [InlineData(UserRole.FarmManager)]
    [InlineData(UserRole.FarmStaff)]
    public async Task Non_farm_administrator_cannot_update_manager_areas(
        UserRole callerRole)
    {
        var admin = AddFarmAdministrator();
        var manager = Add(UserRole.FarmManager);

        var caller = callerRole == UserRole.FarmManager
            ? manager
            : Add(callerRole);

        var act = () => Create().UpdateManagerFarmingAreasAsync(
            manager.Id,
            new CrabSenseBE.Application.DTOs.Auth
                .UpdateManagerFarmingAreasRequest(
                    [AreaOne.Id]),
            callerRole,
            caller.Id);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(403);

        manager.OwningFarmAdministratorId
            .Should().Be(admin.Id);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Administrator_cannot_remove_all_manager_areas()
    {
        var admin = AddFarmAdministrator();
        var manager = Add(UserRole.FarmManager);

        var act = () => Create().UpdateManagerFarmingAreasAsync(
            manager.Id,
            new CrabSenseBE.Application.DTOs.Auth
                .UpdateManagerFarmingAreasRequest(
                    Array.Empty<Guid>()),
            UserRole.FarmAdministrator,
            admin.Id);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(400);

        _managerAssignments
            .Where(item => item.ManagerUserId == manager.Id)
            .Select(item => item.FarmingAreaId)
            .Should().Equal(AreaOne.Id);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Administrator_can_remove_owned_manager_area_without_dependencies()
    {
        var admin = AddFarmAdministrator();
        var areaB = AddArea("AREA-2", admin);

        var manager = Add(UserRole.FarmManager);

        _managerAssignments.Add(new FarmManagerAssignment
        {
            ManagerUserId = manager.Id,
            FarmingAreaId = areaB.Id,
            AssignedByUserId = admin.Id
        });

        var result = await Create().UpdateManagerFarmingAreasAsync(
            manager.Id,
            new CrabSenseBE.Application.DTOs.Auth
                .UpdateManagerFarmingAreasRequest(
                    [AreaOne.Id]),
            UserRole.FarmAdministrator,
            admin.Id);

        result.Success.Should().BeTrue();

        result.Data!.FarmingAreaId
            .Should().Be(AreaOne.Id);

        result.Data.FarmingAreaIds
            .Should().Equal(AreaOne.Id);

        manager.OwningFarmAdministratorId
            .Should().Be(admin.Id);

        _managerAssignments
            .Where(item => item.ManagerUserId == manager.Id)
            .Select(item => item.FarmingAreaId)
            .Should().Equal(AreaOne.Id);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Administrator_cannot_adopt_legacy_manager_through_area_update()
    {
        var admin = AddFarmAdministrator();
        var areaB = AddArea("AREA-2", admin);

        var manager = Add(UserRole.FarmManager);

        manager.OwningFarmAdministratorId = null;

        var act = () => Create().UpdateManagerFarmingAreasAsync(
            manager.Id,
            new CrabSenseBE.Application.DTOs.Auth
                .UpdateManagerFarmingAreasRequest(
                    [AreaOne.Id, areaB.Id]),
            UserRole.FarmAdministrator,
            admin.Id);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(404);

        manager.OwningFarmAdministratorId
            .Should().BeNull();

        _managerAssignments
            .Where(item => item.ManagerUserId == manager.Id)
            .Select(item => item.FarmingAreaId)
            .Should().Equal(AreaOne.Id);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Administrator_cannot_automatically_repair_invalid_manager_assignments()
    {
        var adminA = AddFarmAdministrator();

        var adminB = Add(UserRole.FarmAdministrator);
        var areaB = AddArea("AREA-B", adminB);

        var manager = Add(UserRole.FarmManager);

        _managerAssignments.Add(new FarmManagerAssignment
        {
            ManagerUserId = manager.Id,
            FarmingAreaId = areaB.Id,
            AssignedByUserId = adminB.Id
        });

        var act = () => Create().UpdateManagerFarmingAreasAsync(
            manager.Id,
            new CrabSenseBE.Application.DTOs.Auth
                .UpdateManagerFarmingAreasRequest(
                    [AreaOne.Id]),
            UserRole.FarmAdministrator,
            adminA.Id);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(403);

        manager.OwningFarmAdministratorId
            .Should().Be(adminA.Id);

        _managerAssignments
            .Where(item => item.ManagerUserId == manager.Id)
            .Select(item => item.FarmingAreaId)
            .Should().BeEquivalentTo([AreaOne.Id, areaB.Id]);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    private FarmingArea AddArea(string code, AppUser administrator)
    {
        var area = new FarmingArea
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = code
        };
        area.Administrators.Add(administrator);
        _areaStore.Add(area);
        return area;
    }

    private static Mock<IRepository<T>> EmptyRepo<T>() where T : class
    {
        var repo = new Mock<IRepository<T>>();
        repo.Setup(item => item.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<T>());
        repo.Setup(item => item.AddAsync(
                It.IsAny<T>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        return repo;
    }

    [Fact]
    public async Task Manager_can_become_staff_without_changing_ownership()
    {
        var admin = AddFarmAdministrator();

        var manager = Add(UserRole.FarmManager);
        var replacementManager = Add(UserRole.FarmManager);

        var originalOwnerId =
            manager.OwningFarmAdministratorId;

        var originalUserId = manager.Id;

        var result = await Create().ChangeRoleAsync(
            manager.Id,
            new CrabSenseBE.Application.DTOs.Auth.ChangeUserRoleRequest(
                nameof(UserRole.FarmStaff),
                replacementManager.Id),
            UserRole.FarmAdministrator,
            admin.Id);

        result.Success.Should().BeTrue();

        manager.Id.Should().Be(originalUserId);

        manager.Role.Should().Be(UserRole.FarmStaff);

        manager.OwningFarmAdministratorId
            .Should().Be(originalOwnerId);

        manager.OwningFarmAdministratorId
            .Should().Be(admin.Id);

        _managerAssignments.Should().NotContain(
            item => item.ManagerUserId == manager.Id);

        _staffAssignments.Should().ContainSingle(
            item => item.StaffUserId == manager.Id
                && item.ManagerUserId == replacementManager.Id
                && item.FarmingAreaId == AreaOne.Id
                && item.AssignedByUserId == admin.Id);

        result.Data!.FarmingAreaId
            .Should().Be(AreaOne.Id);

        result.Data.ManagerUserId
            .Should().Be(replacementManager.Id);

        manager.TokenVersion.Should().Be(1);
        manager.RefreshToken.Should().BeNull();

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Administrator_cannot_change_role_of_foreign_employee()
    {
        var adminA = AddFarmAdministrator();

        var adminB = Add(UserRole.FarmAdministrator);

        var manager = Add(UserRole.FarmManager);
        var replacementManager = Add(UserRole.FarmManager);

        // The target has a matching Area assignment,
        // but its explicit ownership belongs to another Admin.
        manager.OwningFarmAdministratorId = adminB.Id;

        var act = () => Create().ChangeRoleAsync(
            manager.Id,
            new CrabSenseBE.Application.DTOs.Auth.ChangeUserRoleRequest(
                nameof(UserRole.FarmStaff),
                replacementManager.Id),
            UserRole.FarmAdministrator,
            adminA.Id);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(403);

        manager.Role.Should().Be(UserRole.FarmManager);

        manager.OwningFarmAdministratorId
            .Should().Be(adminB.Id);

        manager.TokenVersion.Should().Be(0);

        _managerAssignments.Should().ContainSingle(
            item => item.ManagerUserId == manager.Id
                && item.FarmingAreaId == AreaOne.Id);

        _staffAssignments.Should().NotContain(
            item => item.StaffUserId == manager.Id);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData("ForeignOwner", 404)]
    [InlineData("Inactive", 400)]
    [InlineData("Legacy", 404)]
    [InlineData("MissingArea", 400)]
    public async Task Manager_to_staff_requires_valid_responsible_manager(
        string invalidCondition,
        int expectedStatusCode)
    {
        var admin = AddFarmAdministrator();

        var manager = Add(UserRole.FarmManager);
        var replacementManager = Add(UserRole.FarmManager);

        switch (invalidCondition)
        {
            case "ForeignOwner":
                var foreignAdmin =
                    Add(UserRole.FarmAdministrator);

                replacementManager.OwningFarmAdministratorId =
                    foreignAdmin.Id;
                break;

            case "Inactive":
                replacementManager.IsActive = false;
                break;

            case "Legacy":
                replacementManager.OwningFarmAdministratorId =
                    null;
                break;

            case "MissingArea":
                var anotherArea =
                    AddArea("AREA-2", admin);

                _managerAssignments.RemoveAll(
                    item => item.ManagerUserId
                        == replacementManager.Id);

                _managerAssignments.Add(
                    new FarmManagerAssignment
                    {
                        ManagerUserId = replacementManager.Id,
                        FarmingAreaId = anotherArea.Id,
                        AssignedByUserId = admin.Id
                    });
                break;
        }

        var act = () => Create().ChangeRoleAsync(
            manager.Id,
            new CrabSenseBE.Application.DTOs.Auth.ChangeUserRoleRequest(
                nameof(UserRole.FarmStaff),
                replacementManager.Id),
            UserRole.FarmAdministrator,
            admin.Id);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(expectedStatusCode);

        manager.Role.Should().Be(UserRole.FarmManager);

        manager.OwningFarmAdministratorId
            .Should().Be(admin.Id);

        manager.TokenVersion.Should().Be(0);

        _managerAssignments.Should().ContainSingle(
            item => item.ManagerUserId == manager.Id);

        _staffAssignments.Should().NotContain(
            item => item.StaffUserId == manager.Id);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Manager_cannot_become_staff_while_having_subordinates()
    {
        var admin = AddFarmAdministrator();

        var manager = Add(UserRole.FarmManager);
        var replacementManager = Add(UserRole.FarmManager);

        var subordinate = Add(UserRole.FarmStaff);

        var subordinateAssignment =
            _staffAssignments.Single(
                item => item.StaffUserId == subordinate.Id);

        subordinateAssignment.ManagerUserId = manager.Id;

        var act = () => Create().ChangeRoleAsync(
            manager.Id,
            new CrabSenseBE.Application.DTOs.Auth.ChangeUserRoleRequest(
                nameof(UserRole.FarmStaff),
                replacementManager.Id),
            UserRole.FarmAdministrator,
            admin.Id);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(400);

        manager.Role.Should().Be(UserRole.FarmManager);

        subordinateAssignment.ManagerUserId
            .Should().Be(manager.Id);

        manager.OwningFarmAdministratorId
            .Should().Be(admin.Id);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData("MissingAssignment", 403)]
    [InlineData("ForeignManager", 404)]
    [InlineData("StaleManagerAssignment", 409)]
    public async Task Staff_promotion_requires_consistent_existing_assignments(
        string invalidCondition,
        int expectedStatusCode)
    {
        var admin = AddFarmAdministrator();

        var manager = Add(UserRole.FarmManager);
        var staff = Add(UserRole.FarmStaff);

        var assignment = _staffAssignments.Single(
            item => item.StaffUserId == staff.Id);

        assignment.ManagerUserId = manager.Id;

        switch (invalidCondition)
        {
            case "MissingAssignment":
                _staffAssignments.Remove(assignment);
                break;

            case "ForeignManager":
                var foreignAdmin =
                    Add(UserRole.FarmAdministrator);

                manager.OwningFarmAdministratorId =
                    foreignAdmin.Id;
                break;

            case "StaleManagerAssignment":
                _managerAssignments.Add(
                    new FarmManagerAssignment
                    {
                        ManagerUserId = staff.Id,
                        FarmingAreaId = AreaOne.Id,
                        AssignedByUserId = admin.Id
                    });
                break;
        }

        var act = () => Create().ChangeRoleAsync(
            staff.Id,
            new CrabSenseBE.Application.DTOs.Auth.ChangeUserRoleRequest(
                nameof(UserRole.FarmManager),
                null),
            UserRole.FarmAdministrator,
            admin.Id);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(expectedStatusCode);

        staff.Role.Should().Be(UserRole.FarmStaff);

        staff.OwningFarmAdministratorId
            .Should().Be(admin.Id);

        staff.TokenVersion.Should().Be(0);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task SystemAdministrator_role_change_preserves_employee_owner()
    {
        var systemAdmin =
            Add(UserRole.SystemAdministrator);

        var farmAdmin = AddFarmAdministrator();

        var manager = Add(UserRole.FarmManager);
        var replacementManager = Add(UserRole.FarmManager);

        var result = await Create().ChangeRoleAsync(
            manager.Id,
            new CrabSenseBE.Application.DTOs.Auth.ChangeUserRoleRequest(
                nameof(UserRole.FarmStaff),
                replacementManager.Id),
            UserRole.SystemAdministrator,
            systemAdmin.Id);

        result.Success.Should().BeTrue();

        manager.Role.Should().Be(UserRole.FarmStaff);

        manager.OwningFarmAdministratorId
            .Should().Be(farmAdmin.Id);

        _staffAssignments.Should().ContainSingle(
            item => item.StaffUserId == manager.Id
                && item.ManagerUserId == replacementManager.Id
                && item.FarmingAreaId == AreaOne.Id
                && item.AssignedByUserId == systemAdmin.Id);

        _managerAssignments.Should().NotContain(
            item => item.ManagerUserId == manager.Id);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);
    }


[Fact]
public async Task Role_change_does_not_adopt_legacy_employee()
{
    var admin = AddFarmAdministrator();

    var manager = Add(UserRole.FarmManager);

    var replacementManager =
        Add(UserRole.FarmManager);

    manager.OwningFarmAdministratorId = null;

    var originalTokenVersion =
        manager.TokenVersion;

    var originalRefreshTokenVersion =
        manager.RefreshTokenVersion;

    var act = () => Create().ChangeRoleAsync(
        manager.Id,
        new ChangeUserRoleRequest(
            nameof(UserRole.FarmStaff),
            replacementManager.Id),
        UserRole.FarmAdministrator,
        admin.Id);

    (await act.Should().ThrowAsync<AppException>())
        .Which.StatusCode.Should().Be(403);

    manager.Role.Should().Be(
        UserRole.FarmManager);

    manager.OwningFarmAdministratorId
        .Should().BeNull();

    manager.TokenVersion
        .Should().Be(originalTokenVersion);

    manager.RefreshTokenVersion
        .Should().Be(originalRefreshTokenVersion);

    _managerAssignments.Should().ContainSingle(
        item => item.ManagerUserId == manager.Id);

    _staffAssignments.Should().NotContain(
        item => item.StaffUserId == manager.Id);

    _users.Verify(
        repository => repository.Update(
            It.IsAny<AppUser>()),
        Times.Never);

    _uow.Verify(
        unit => unit.SaveChangesAsync(
            It.IsAny<CancellationToken>()),
        Times.Never);
}


    [Fact]
    public async Task Manager_area_update_executes_inside_serializable_transaction()
    {
        var admin = AddFarmAdministrator();
        var manager = Add(UserRole.FarmManager);
        var secondArea = AddArea("AREA-2", admin);

        var transactionEntered = false;

        _uow.Setup(u =>
                u.ExecuteSerializableAsync<ApiResponse<UserDto>>(
                    It.IsAny<Func<
                        CancellationToken,
                        Task<ApiResponse<UserDto>>>>(),
                    It.IsAny<CancellationToken>()))
            .Returns(async (
                Func<CancellationToken, Task<ApiResponse<UserDto>>> operation,
                CancellationToken ct) =>
            {
                transactionEntered = true;

                try
                {
                    return await operation(ct);
                }
                finally
                {
                    transactionEntered = false;
                }
            });

        _uow.Setup(u =>
                u.SaveChangesAsync(
                    It.IsAny<CancellationToken>()))
            .Callback(() =>
                transactionEntered.Should().BeTrue())
            .ReturnsAsync(1);

        var result = await Create()
            .UpdateManagerFarmingAreasAsync(
                manager.Id,
                new UpdateManagerFarmingAreasRequest(
                    [AreaOne.Id, secondArea.Id]),
                UserRole.FarmAdministrator,
                admin.Id);

        result.Success.Should().BeTrue();

        manager.OwningFarmAdministratorId
            .Should().Be(admin.Id);

        _managerAssignments
            .Where(item => item.ManagerUserId == manager.Id)
            .Select(item => item.FarmingAreaId)
            .Should().BeEquivalentTo(
                [AreaOne.Id, secondArea.Id]);

        _uow.Verify(
            u => u.ExecuteSerializableAsync<ApiResponse<UserDto>>(
                It.IsAny<Func<
                    CancellationToken,
                    Task<ApiResponse<UserDto>>>>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Role_change_does_not_bypass_failed_transaction()
    {
        var admin = AddFarmAdministrator();

        var manager = Add(UserRole.FarmManager);
        var replacementManager = Add(UserRole.FarmManager);

        var originalOwnerId =
            manager.OwningFarmAdministratorId;

        var originalTokenVersion =
            manager.TokenVersion;

        _uow.Setup(u =>
                u.ExecuteSerializableAsync<ApiResponse<UserDto>>(
                    It.IsAny<Func<
                        CancellationToken,
                        Task<ApiResponse<UserDto>>>>(),
                    It.IsAny<CancellationToken>()))
            .ThrowsAsync(
                new Microsoft.EntityFrameworkCore
                    .DbUpdateConcurrencyException(
                        "Simulated concurrent transaction conflict."));

        var act = () => Create().ChangeRoleAsync(
            manager.Id,
            new ChangeUserRoleRequest(
                nameof(UserRole.FarmStaff),
                replacementManager.Id),
            UserRole.FarmAdministrator,
            admin.Id);

        await act.Should().ThrowAsync<
            Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException>();

        manager.Role.Should()
            .Be(UserRole.FarmManager);

        manager.OwningFarmAdministratorId
            .Should().Be(originalOwnerId);

        manager.TokenVersion.Should()
            .Be(originalTokenVersion);

        _managerAssignments.Should().ContainSingle(
            item => item.ManagerUserId == manager.Id
                && item.FarmingAreaId == AreaOne.Id);

        _staffAssignments.Should().NotContain(
            item => item.StaffUserId == manager.Id);

        _uow.Verify(
            u => u.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }


    private (
        AppUser Administrator,
        AppUser CurrentManager,
        AppUser TargetManager,
        AppUser Staff,
        FarmingArea TargetArea,
        FarmStaffAssignment Assignment)
        CreateValidStaffReassignmentScenario(
            bool staffIsActive = true,
            bool currentManagerIsActive = true)
    {
        var administrator = AddFarmAdministrator();

        var currentManager = Add(
            UserRole.FarmManager,
            isActive: currentManagerIsActive);

        var targetManager = Add(UserRole.FarmManager);

        var staff = Add(
            UserRole.FarmStaff,
            isActive: staffIsActive);

        var targetArea = new FarmingArea
        {
            Id = Guid.NewGuid(),
            Code = "AREA-REASSIGNMENT",
            Name = "Reassignment Area"
        };

        targetArea.Administrators.Add(administrator);
        _areaStore.Add(targetArea);

        _managerAssignments.Add(new FarmManagerAssignment
        {
            ManagerUserId = targetManager.Id,
            FarmingAreaId = targetArea.Id,
            AssignedByUserId = administrator.Id
        });

        var assignment = _staffAssignments.Single(
            item => item.StaffUserId == staff.Id);

        assignment.ManagerUserId = currentManager.Id;
        assignment.FarmingAreaId = AreaOne.Id;
        assignment.AssignedByUserId = administrator.Id;

        return (
            administrator,
            currentManager,
            targetManager,
            staff,
            targetArea,
            assignment);
    }


    [Theory]
    [InlineData(UserRole.SystemAdministrator)]
    [InlineData(UserRole.FarmManager)]
    [InlineData(UserRole.FarmStaff)]
    public async Task UpdateStaffAssignment_RejectsNonFarmAdministrator(
        UserRole callerRole)
    {
        var request = new UpdateStaffAssignmentRequest(
            Guid.NewGuid(),
            Guid.NewGuid());

        var act = () => Create().UpdateStaffAssignmentAsync(
            Guid.NewGuid(),
            request,
            callerRole,
            Guid.NewGuid());

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(403);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);

        _users.Verify(
            repository => repository.Update(
                It.IsAny<AppUser>()),
            Times.Never);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task UpdateStaffAssignment_RejectsEmptyTargetIds(
        bool emptyAreaId,
        bool emptyManagerId)
    {
        var request = new UpdateStaffAssignmentRequest(
            emptyAreaId ? Guid.Empty : Guid.NewGuid(),
            emptyManagerId ? Guid.Empty : Guid.NewGuid());

        var act = () => Create().UpdateStaffAssignmentAsync(
            Guid.NewGuid(),
            request,
            UserRole.FarmAdministrator,
            Guid.NewGuid());

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(400);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);

        _users.Verify(
            repository => repository.Update(
                It.IsAny<AppUser>()),
            Times.Never);
    }

    [Fact]
    public async Task UpdateStaffAssignment_RejectsNullRequest()
    {
        var act = () => Create().UpdateStaffAssignmentAsync(
            Guid.NewGuid(),
            null!,
            UserRole.FarmAdministrator,
            Guid.NewGuid());

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(400);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task UpdateStaffAssignment_RejectsInactiveAdministrator()
    {
        var administrator = Add(
            UserRole.FarmAdministrator,
            isActive: false);

        var request = new UpdateStaffAssignmentRequest(
            Guid.NewGuid(),
            Guid.NewGuid());

        var act = () => Create().UpdateStaffAssignmentAsync(
            Guid.NewGuid(),
            request,
            UserRole.FarmAdministrator,
            administrator.Id);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(403);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);

        _users.Verify(
            repository => repository.Update(
                It.IsAny<AppUser>()),
            Times.Never);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UpdateStaffAssignment_RejectsInvalidStaffOwnership(
        bool legacyAccount)
    {
        var administrator = Add(
            UserRole.FarmAdministrator);

        var staff = Add(UserRole.FarmStaff);

        staff.OwningFarmAdministratorId = legacyAccount
            ? null
            : Guid.NewGuid();

        var originalOwner = staff.OwningFarmAdministratorId;

        var request = new UpdateStaffAssignmentRequest(
            Guid.NewGuid(),
            Guid.NewGuid());

        var act = () => Create().UpdateStaffAssignmentAsync(
            staff.Id,
            request,
            UserRole.FarmAdministrator,
            administrator.Id);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(404);

        staff.OwningFarmAdministratorId
            .Should().Be(originalOwner);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);

        _users.Verify(
            repository => repository.Update(
                It.IsAny<AppUser>()),
            Times.Never);
    }

    [Fact]
    public async Task UpdateStaffAssignment_RejectsStaffAsOwnManager()
    {
        var administrator = Add(
            UserRole.FarmAdministrator);

        var staff = Add(UserRole.FarmStaff);

        staff.OwningFarmAdministratorId = administrator.Id;

        var request = new UpdateStaffAssignmentRequest(
            Guid.NewGuid(),
            staff.Id);

        var act = () => Create().UpdateStaffAssignmentAsync(
            staff.Id,
            request,
            UserRole.FarmAdministrator,
            administrator.Id);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(400);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);

        _users.Verify(
            repository => repository.Update(
                It.IsAny<AppUser>()),
            Times.Never);
    }

    [Fact]
    public async Task UpdateStaffAssignment_DoesNotBypassFailedTransaction()
    {
        _uow.Setup(unit =>
                unit.ExecuteSerializableAsync<ApiResponse<UserDto>>(
                    It.IsAny<Func<
                        CancellationToken,
                        Task<ApiResponse<UserDto>>>>(),
                    It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(
                "Transaction unavailable."));

        var request = new UpdateStaffAssignmentRequest(
            Guid.NewGuid(),
            Guid.NewGuid());

        var act = () => Create().UpdateStaffAssignmentAsync(
            Guid.NewGuid(),
            request,
            UserRole.FarmAdministrator,
            Guid.NewGuid());

        await act.Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage("Transaction unavailable.");

        _uow.Verify(
            unit => unit.ExecuteSerializableAsync<ApiResponse<UserDto>>(
                It.IsAny<Func<
                    CancellationToken,
                    Task<ApiResponse<UserDto>>>>(),
                It.IsAny<CancellationToken>()),
            Times.Once);

        _users.Verify(
            repository => repository.GetByIdAsync(
                It.IsAny<Guid>(),
                It.IsAny<CancellationToken>()),
            Times.Never);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }


    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task UpdateStaffAssignment_RejectsInvalidExistingAssignmentCount(
        int assignmentCount)
    {
        var scenario = CreateValidStaffReassignmentScenario();

        if (assignmentCount == 0)
        {
            _staffAssignments.Remove(scenario.Assignment);
        }
        else
        {
            _staffAssignments.Add(new FarmStaffAssignment
            {
                StaffUserId = scenario.Staff.Id,
                ManagerUserId = scenario.TargetManager.Id,
                FarmingAreaId = scenario.TargetArea.Id,
                AssignedByUserId = scenario.Administrator.Id
            });
        }

        var request = new UpdateStaffAssignmentRequest(
            scenario.TargetArea.Id,
            scenario.TargetManager.Id);

        var act = () => Create().UpdateStaffAssignmentAsync(
            scenario.Staff.Id,
            request,
            UserRole.FarmAdministrator,
            scenario.Administrator.Id);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(409);

        _staffAssignments.Should().HaveCount(assignmentCount);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }


    [Theory]
    [InlineData("EmptyArea")]
    [InlineData("EmptyManager")]
    [InlineData("SelfManager")]
    public async Task UpdateStaffAssignment_RejectsInvalidExistingAssignmentIds(
        string failure)
    {
        var scenario = CreateValidStaffReassignmentScenario();

        switch (failure)
        {
            case "EmptyArea":
                scenario.Assignment.FarmingAreaId = Guid.Empty;
                break;

            case "EmptyManager":
                scenario.Assignment.ManagerUserId = Guid.Empty;
                break;

            case "SelfManager":
                scenario.Assignment.ManagerUserId = scenario.Staff.Id;
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(failure));
        }

        var originalAreaId = scenario.Assignment.FarmingAreaId;
        var originalManagerId = scenario.Assignment.ManagerUserId;

        var request = new UpdateStaffAssignmentRequest(
            scenario.TargetArea.Id,
            scenario.TargetManager.Id);

        var act = () => Create().UpdateStaffAssignmentAsync(
            scenario.Staff.Id,
            request,
            UserRole.FarmAdministrator,
            scenario.Administrator.Id);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(409);

        scenario.Assignment.FarmingAreaId
            .Should().Be(originalAreaId);

        scenario.Assignment.ManagerUserId
            .Should().Be(originalManagerId);

        _staffAssignments.Should().ContainSingle();

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }


    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UpdateStaffAssignment_RejectsInconsistentStaffRelationships(
        bool hasManagerAssignment)
    {
        var scenario = CreateValidStaffReassignmentScenario();

        if (hasManagerAssignment)
        {
            _managerAssignments.Add(new FarmManagerAssignment
            {
                ManagerUserId = scenario.Staff.Id,
                FarmingAreaId = AreaOne.Id,
                AssignedByUserId = scenario.Administrator.Id
            });
        }
        else
        {
            _staffAssignments.Add(new FarmStaffAssignment
            {
                StaffUserId = Guid.NewGuid(),
                ManagerUserId = scenario.Staff.Id,
                FarmingAreaId = AreaOne.Id,
                AssignedByUserId = scenario.Administrator.Id
            });
        }

        var request = new UpdateStaffAssignmentRequest(
            scenario.TargetArea.Id,
            scenario.TargetManager.Id);

        var act = () => Create().UpdateStaffAssignmentAsync(
            scenario.Staff.Id,
            request,
            UserRole.FarmAdministrator,
            scenario.Administrator.Id);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(409);

        scenario.Assignment.ManagerUserId
            .Should().Be(scenario.CurrentManager.Id);

        scenario.Assignment.FarmingAreaId
            .Should().Be(AreaOne.Id);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }


    [Theory]
    [InlineData("ForeignArea")]
    [InlineData("MissingManager")]
    [InlineData("WrongManagerRole")]
    [InlineData("ForeignManager")]
    [InlineData("LegacyManager")]
    [InlineData("MissingManagerMembership")]
    [InlineData("ForeignManagerArea")]
    public async Task UpdateStaffAssignment_RejectsInconsistentCurrentAssignment(
        string failure)
    {
        var scenario = CreateValidStaffReassignmentScenario();

        switch (failure)
        {
            case "ForeignArea":
            {
                var foreignAdministrator =
                    Add(UserRole.FarmAdministrator);

                AreaOne.Administrators.Clear();
                AreaOne.Administrators.Add(foreignAdministrator);
                break;
            }

            case "MissingManager":
                _store.Remove(scenario.CurrentManager);
                break;

            case "WrongManagerRole":
                scenario.CurrentManager.Role = UserRole.FarmStaff;
                break;

            case "ForeignManager":
                scenario.CurrentManager.OwningFarmAdministratorId =
                    Guid.NewGuid();
                break;

            case "LegacyManager":
                scenario.CurrentManager.OwningFarmAdministratorId = null;
                break;

            case "MissingManagerMembership":
                _managerAssignments.RemoveAll(
                    assignment =>
                        assignment.ManagerUserId ==
                            scenario.CurrentManager.Id
                        && assignment.FarmingAreaId == AreaOne.Id);
                break;

            case "ForeignManagerArea":
            {
                var foreignAdministrator =
                    Add(UserRole.FarmAdministrator);

                var foreignArea = new FarmingArea
                {
                    Id = Guid.NewGuid(),
                    Code = "FOREIGN-CURRENT-AREA",
                    Name = "Foreign Current Manager Area"
                };

                foreignArea.Administrators.Add(foreignAdministrator);
                _areaStore.Add(foreignArea);

                _managerAssignments.Add(new FarmManagerAssignment
                {
                    ManagerUserId = scenario.CurrentManager.Id,
                    FarmingAreaId = foreignArea.Id,
                    AssignedByUserId = foreignAdministrator.Id
                });

                break;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(failure));
        }

        var request = new UpdateStaffAssignmentRequest(
            scenario.TargetArea.Id,
            scenario.TargetManager.Id);

        var act = () => Create().UpdateStaffAssignmentAsync(
            scenario.Staff.Id,
            request,
            UserRole.FarmAdministrator,
            scenario.Administrator.Id);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(409);

        scenario.Assignment.ManagerUserId
            .Should().Be(scenario.CurrentManager.Id);

        scenario.Assignment.FarmingAreaId
            .Should().Be(AreaOne.Id);

        scenario.Staff.OwningFarmAdministratorId
            .Should().Be(scenario.Administrator.Id);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }


    [Theory]
    [InlineData("ForeignArea", 403)]
    [InlineData("InactiveManager", 400)]
    [InlineData("ForeignManager", 404)]
    [InlineData("MissingMembership", 400)]
    public async Task UpdateStaffAssignment_RejectsInvalidDestination(
        string failure,
        int expectedStatusCode)
    {
        var scenario = CreateValidStaffReassignmentScenario();

        switch (failure)
        {
            case "ForeignArea":
            {
                var foreignAdministrator =
                    Add(UserRole.FarmAdministrator);

                scenario.TargetArea.Administrators.Clear();

                scenario.TargetArea.Administrators.Add(
                    foreignAdministrator);

                break;
            }

            case "InactiveManager":
                scenario.TargetManager.IsActive = false;
                break;

            case "ForeignManager":
                scenario.TargetManager.OwningFarmAdministratorId =
                    Guid.NewGuid();
                break;

            case "MissingMembership":
                _managerAssignments.RemoveAll(
                    assignment =>
                        assignment.ManagerUserId ==
                            scenario.TargetManager.Id
                        && assignment.FarmingAreaId ==
                            scenario.TargetArea.Id);
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(failure));
        }

        var request = new UpdateStaffAssignmentRequest(
            scenario.TargetArea.Id,
            scenario.TargetManager.Id);

        var act = () => Create().UpdateStaffAssignmentAsync(
            scenario.Staff.Id,
            request,
            UserRole.FarmAdministrator,
            scenario.Administrator.Id);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(expectedStatusCode);

        scenario.Assignment.ManagerUserId
            .Should().Be(scenario.CurrentManager.Id);

        scenario.Assignment.FarmingAreaId
            .Should().Be(AreaOne.Id);

        _staffAssignments.Should().ContainSingle();

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);

        _users.Verify(
            repository => repository.Update(
                It.IsAny<AppUser>()),
            Times.Never);
    }


    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UpdateStaffAssignment_ValidNoOpPreservesAssignmentAndSessions(
        bool staffIsActive)
    {
        var scenario = CreateValidStaffReassignmentScenario(
            staffIsActive: staffIsActive);

        scenario.Staff.TokenVersion = 5;
        scenario.Staff.RefreshTokenVersion = 7;

        var originalAssignmentId = scenario.Assignment.Id;
        var originalCreatedAt = scenario.Assignment.CreatedAt;
        var originalUpdatedAt = scenario.Assignment.UpdatedAt;
        var originalAssignedBy = scenario.Assignment.AssignedByUserId;

        var originalStaffUpdatedAt = scenario.Staff.UpdatedAt;
        var originalRefreshToken = scenario.Staff.RefreshToken;
        var originalRefreshTokenHash = scenario.Staff.RefreshTokenHash;
        var originalRefreshTokenExpiry = scenario.Staff.RefreshTokenExpiry;

        var request = new UpdateStaffAssignmentRequest(
            scenario.Assignment.FarmingAreaId,
            scenario.Assignment.ManagerUserId);

        var result = await Create().UpdateStaffAssignmentAsync(
            scenario.Staff.Id,
            request,
            UserRole.FarmAdministrator,
            scenario.Administrator.Id);

        result.Success.Should().BeTrue();
        result.Data.Should().NotBeNull();

        result.Data!.Id.Should().Be(scenario.Staff.Id);

        result.Data.FarmingAreaId
            .Should().Be(AreaOne.Id);

        result.Data.ManagerUserId
            .Should().Be(scenario.CurrentManager.Id);

        result.Data.IsActive.Should().Be(staffIsActive);

        _staffAssignments.Should().ContainSingle();

        scenario.Assignment.Id.Should().Be(originalAssignmentId);
        scenario.Assignment.CreatedAt.Should().Be(originalCreatedAt);
        scenario.Assignment.UpdatedAt.Should().Be(originalUpdatedAt);

        scenario.Assignment.AssignedByUserId
            .Should().Be(originalAssignedBy);

        scenario.Staff.UpdatedAt
            .Should().Be(originalStaffUpdatedAt);

        scenario.Staff.IsActive.Should().Be(staffIsActive);

        scenario.Staff.OwningFarmAdministratorId
            .Should().Be(scenario.Administrator.Id);

        scenario.Staff.TokenVersion.Should().Be(5);
        scenario.Staff.RefreshTokenVersion.Should().Be(7);

        scenario.Staff.RefreshToken
            .Should().Be(originalRefreshToken);

        scenario.Staff.RefreshTokenHash
            .Should().Be(originalRefreshTokenHash);

        scenario.Staff.RefreshTokenExpiry
            .Should().Be(originalRefreshTokenExpiry);

        Mock.Get(_uow.Object.OperationLogs).Verify(
            repository => repository.AddAsync(
                It.IsAny<OperationLog>(),
                It.IsAny<CancellationToken>()),
            Times.Never);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);

        _users.Verify(
            repository => repository.Update(
                It.IsAny<AppUser>()),
            Times.Never);
    }


    [Fact]
    public async Task UpdateStaffAssignment_NoOpRejectsInactiveDestinationManager()
    {
        var scenario = CreateValidStaffReassignmentScenario(
            currentManagerIsActive: false);

        var request = new UpdateStaffAssignmentRequest(
            scenario.Assignment.FarmingAreaId,
            scenario.Assignment.ManagerUserId);

        var act = () => Create().UpdateStaffAssignmentAsync(
            scenario.Staff.Id,
            request,
            UserRole.FarmAdministrator,
            scenario.Administrator.Id);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(400);

        scenario.CurrentManager.IsActive.Should().BeFalse();

        scenario.Assignment.ManagerUserId
            .Should().Be(scenario.CurrentManager.Id);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }



[Theory]
[InlineData(true)]
[InlineData(false)]
public async Task UpdateStaffAssignment_SucceedsWithInactiveCurrentManager(
    bool staffIsActive)
{
    var scenario =
        CreateValidStaffReassignmentScenario(
            staffIsActive: staffIsActive,
            currentManagerIsActive: false);

    var originalAssignmentId =
        scenario.Assignment.Id;

    var originalCreatedAt =
        scenario.Assignment.CreatedAt;

    var originalUserCode =
        scenario.Staff.UserCode;

    scenario.Staff.TokenVersion = 5;
    scenario.Staff.RefreshTokenVersion = 7;
    scenario.Staff.RefreshTokenHash =
        "existing-refresh-hash";

    var request =
        new UpdateStaffAssignmentRequest(
            scenario.TargetArea.Id,
            scenario.TargetManager.Id);

    var result =
        await Create().UpdateStaffAssignmentAsync(
            scenario.Staff.Id,
            request,
            UserRole.FarmAdministrator,
            scenario.Administrator.Id);

    result.Success.Should().BeTrue();

    result.Data!.FarmingAreaId
        .Should().Be(scenario.TargetArea.Id);

    result.Data.ManagerUserId
        .Should().Be(scenario.TargetManager.Id);

    result.Data.IsActive
        .Should().Be(staffIsActive);

    scenario.Assignment.Id
        .Should().Be(originalAssignmentId);

    scenario.Assignment.CreatedAt
        .Should().Be(originalCreatedAt);

    scenario.Assignment.FarmingAreaId
        .Should().Be(scenario.TargetArea.Id);

    scenario.Assignment.ManagerUserId
        .Should().Be(scenario.TargetManager.Id);

    scenario.Assignment.AssignedByUserId
        .Should().Be(scenario.Administrator.Id);

    scenario.CurrentManager.IsActive
        .Should().BeFalse();

    scenario.Staff.IsActive
        .Should().Be(staffIsActive);

    scenario.Staff.UserCode
        .Should().Be(originalUserCode);

    scenario.Staff.OwningFarmAdministratorId
        .Should().Be(scenario.Administrator.Id);

    scenario.Staff.TokenVersion
        .Should().Be(6);

    scenario.Staff.RefreshTokenVersion
        .Should().Be(8);

    scenario.Staff.RefreshToken
        .Should().BeNull();

    scenario.Staff.RefreshTokenHash
        .Should().BeNull();

    scenario.Staff.RefreshTokenExpiry
        .Should().BeNull();

    _staffAssignments.Should().ContainSingle();

    Mock.Get(_uow.Object.OperationLogs).Verify(
        repository => repository.AddAsync(
            It.Is<OperationLog>(log =>
                log.UserId == scenario.Administrator.Id
                && log.Action == "UpdateStaffAssignment"
                && log.EntityType ==
                    nameof(FarmStaffAssignment)
                && log.EntityId ==
                    originalAssignmentId),
            It.IsAny<CancellationToken>()),
        Times.Once);

    _uow.Verify(
        unit => unit.SaveChangesAsync(
            It.IsAny<CancellationToken>()),
        Times.Once);
}



[Fact]
public async Task UpdateStaffAssignment_ManagerOnlyChangeRevokesSessions()
{
    var scenario =
        CreateValidStaffReassignmentScenario();

    var originalAreaId =
        scenario.Assignment.FarmingAreaId;

    var originalTokenVersion =
        scenario.Staff.TokenVersion;

    var originalRefreshVersion =
        scenario.Staff.RefreshTokenVersion;

    var result =
        await Create().UpdateStaffAssignmentAsync(
            scenario.Staff.Id,
            new UpdateStaffAssignmentRequest(
                originalAreaId,
                scenario.TargetManager.Id),
            UserRole.FarmAdministrator,
            scenario.Administrator.Id);

    result.Success.Should().BeTrue();

    scenario.Assignment.FarmingAreaId
        .Should().Be(originalAreaId);

    scenario.Assignment.ManagerUserId
        .Should().Be(scenario.TargetManager.Id);

    scenario.Staff.TokenVersion
        .Should().Be(originalTokenVersion + 1);

    scenario.Staff.RefreshTokenVersion
        .Should().Be(originalRefreshVersion + 1);

    _uow.Verify(
        unit => unit.SaveChangesAsync(
            It.IsAny<CancellationToken>()),
        Times.Once);
}



[Fact]
public async Task UpdateStaffAssignment_RejectsMissingAuditRepository()
{
    var scenario =
        CreateValidStaffReassignmentScenario();

    var originalAreaId =
        scenario.Assignment.FarmingAreaId;

    var originalManagerId =
        scenario.Assignment.ManagerUserId;

    var originalTokenVersion =
        scenario.Staff.TokenVersion;

    var originalRefreshVersion =
        scenario.Staff.RefreshTokenVersion;

    _uow.Setup(unit => unit.OperationLogs)
        .Returns((IRepository<OperationLog>)null!);

    var act = () =>
        Create().UpdateStaffAssignmentAsync(
            scenario.Staff.Id,
            new UpdateStaffAssignmentRequest(
                scenario.TargetArea.Id,
                scenario.TargetManager.Id),
            UserRole.FarmAdministrator,
            scenario.Administrator.Id);

    await act.Should()
        .ThrowAsync<InvalidOperationException>()
        .WithMessage(
            "Mandatory Staff reassignment auditing is unavailable.");

    scenario.Assignment.FarmingAreaId
        .Should().Be(originalAreaId);

    scenario.Assignment.ManagerUserId
        .Should().Be(originalManagerId);

    scenario.Staff.TokenVersion
        .Should().Be(originalTokenVersion);

    scenario.Staff.RefreshTokenVersion
        .Should().Be(originalRefreshVersion);

    _uow.Verify(
        unit => unit.SaveChangesAsync(
            It.IsAny<CancellationToken>()),
        Times.Never);
}



[Fact]
public async Task UpdateStaffAssignment_AuditFailurePreventsSuccessfulPersistence()
{
    var scenario =
        CreateValidStaffReassignmentScenario();

    var auditFailure =
        new InvalidOperationException(
            "Injected mandatory audit failure.");

    Mock.Get(_uow.Object.OperationLogs)
        .Setup(repository => repository.AddAsync(
            It.IsAny<OperationLog>(),
            It.IsAny<CancellationToken>()))
        .ThrowsAsync(auditFailure);

    var act = () =>
        Create().UpdateStaffAssignmentAsync(
            scenario.Staff.Id,
            new UpdateStaffAssignmentRequest(
                scenario.TargetArea.Id,
                scenario.TargetManager.Id),
            UserRole.FarmAdministrator,
            scenario.Administrator.Id);

    var result = await act.Should()
        .ThrowAsync<InvalidOperationException>();

    result.Which.Should().BeSameAs(auditFailure);

    _uow.Verify(
        unit => unit.SaveChangesAsync(
            It.IsAny<CancellationToken>()),
        Times.Never);
}




}

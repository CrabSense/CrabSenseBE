using CrabSenseBE.Application.DTOs.Auth;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using FluentAssertions;
using Moq;

namespace CrabSenseBE.UnitTests.Application;

/// <summary>
/// Ma trận quyền tạo tài khoản: chỉ SystemAdministrator tạo được FarmAdministrator,
/// FarmAdministrator chỉ tạo được Manager/Staff, role khác bị chặn; kiểm tra thêm gán khu.
/// </summary>
public class AuthServiceRegisterTests
{
    private readonly Mock<IUnitOfWork> _uow = new();
    private readonly Mock<IRepository<AppUser>> _users = new();
    private readonly Mock<IRepository<FarmingArea>> _areas = new();
    private readonly FarmingArea _area = new()
    {
        Id = Guid.NewGuid(),
        Code = "AREA-1",
        Name = "Area 1"
    };
    private readonly FarmingArea _freeArea = new()
    {
        Id = Guid.NewGuid(),
        Code = "AREA-2",
        Name = "Area 2"
    };
    private readonly FarmingArea _secondManagedArea = new()
    {
        Id = Guid.NewGuid(),
        Code = "AREA-3",
        Name = "Area 3"
    };
    private readonly Guid _systemAdministratorId = Guid.NewGuid();
    private readonly Guid _farmAdministratorId = Guid.NewGuid();
    private readonly Guid _managerId = Guid.NewGuid();

    private AppUser? _createdUser;
    private readonly List<FarmManagerAssignment> _managerAssignments = new();
    private readonly List<FarmStaffAssignment> _staffAssignments = new();

    public AuthServiceRegisterTests()
    {
        _users.Setup(r => r.AnyAsync(It.IsAny<System.Linq.Expressions.Expression<Func<AppUser, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _users.Setup(r => r.AddAsync(
                It.IsAny<AppUser>(),
                It.IsAny<CancellationToken>()))
            .Callback<AppUser, CancellationToken>((user, _) =>
                _createdUser = user)
            .Returns(Task.CompletedTask);

        _users.Setup(r => r.GetByIdAsync(
                It.IsAny<Guid>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) =>
            {
                if (id == _systemAdministratorId)
                {
                    return new AppUser
                    {
                        Id = _systemAdministratorId,
                        Role = UserRole.SystemAdministrator,
                        IsActive = true
                    };
                }

                if (id == _farmAdministratorId)
                {
                    return new AppUser
                    {
                        Id = _farmAdministratorId,
                        Role = UserRole.FarmAdministrator,
                        IsActive = true
                    };
                }

                if (id == _managerId)
                {
                    return new AppUser
                    {
                        Id = _managerId,
                        Role = UserRole.FarmManager,
                        IsActive = true,
                        OwningFarmAdministratorId =
                            _farmAdministratorId
                    };
                }

                return null;
            });
        _areas.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) =>
                new[] { _area, _freeArea, _secondManagedArea }
                    .FirstOrDefault(area => area.Id == id));
        _areas.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<FarmingArea, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<FarmingArea, bool>> predicate, CancellationToken _) =>
                new[] { _area, _freeArea, _secondManagedArea }
                    .AsQueryable().Where(predicate).ToList());
        _areas.Setup(r => r.AnyAsync(It.IsAny<System.Linq.Expressions.Expression<Func<FarmingArea, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<FarmingArea, bool>> predicate, CancellationToken _) =>
                new[] { _area, _secondManagedArea }.AsQueryable().Any(predicate));
        _area.Administrators.Add(new AppUser { Id = _farmAdministratorId, Role = UserRole.FarmAdministrator });
        _secondManagedArea.Administrators.Add(
            new AppUser { Id = _farmAdministratorId, Role = UserRole.FarmAdministrator });
        _areas.Setup(r => r.Query())
            .Returns(() =>
                new[]
                {
                    _area,
                    _freeArea,
                    _secondManagedArea
                }.AsQueryable());
        _managerAssignments.Add(new FarmManagerAssignment
        {
            ManagerUserId = _managerId,
            FarmingAreaId = _area.Id,
            AssignedByUserId = _farmAdministratorId
        });
        var managerRepo = new Mock<IRepository<FarmManagerAssignment>>();
        managerRepo.Setup(r => r.FirstOrDefaultAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<FarmManagerAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<FarmManagerAssignment, bool>> predicate, CancellationToken _) =>
                _managerAssignments.AsQueryable().FirstOrDefault(predicate));
        managerRepo.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<FarmManagerAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                System.Linq.Expressions.Expression<Func<FarmManagerAssignment, bool>> predicate,
                CancellationToken _) => _managerAssignments.Where(predicate.Compile()).ToList());
        managerRepo.Setup(r => r.AnyAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<FarmManagerAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                System.Linq.Expressions.Expression<Func<FarmManagerAssignment, bool>> predicate,
                CancellationToken _) => _managerAssignments.Any(predicate.Compile()));
        managerRepo.Setup(r => r.AddAsync(It.IsAny<FarmManagerAssignment>(), It.IsAny<CancellationToken>()))
            .Callback<FarmManagerAssignment, CancellationToken>((item, _) =>
                _managerAssignments.Add(item))
            .Returns(Task.CompletedTask);
        var staffRepo = new Mock<IRepository<FarmStaffAssignment>>();
        staffRepo.Setup(r => r.AddAsync(It.IsAny<FarmStaffAssignment>(), It.IsAny<CancellationToken>()))
            .Callback<FarmStaffAssignment, CancellationToken>((item, _) =>
                _staffAssignments.Add(item))
            .Returns(Task.CompletedTask);
        _uow.Setup(u => u.Users).Returns(_users.Object);
        _uow.Setup(u => u.FarmingAreas).Returns(_areas.Object);
        _uow.Setup(u => u.FarmManagerAssignments).Returns(managerRepo.Object);
        _uow.Setup(u => u.FarmStaffAssignments).Returns(staffRepo.Object);
        _uow.Setup(u => u.GetNextUserCodeNumberAsync(It.IsAny<UserRole>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        _uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
        // Execute the operation directly in unit tests.
        // Real transaction behavior must be verified separately
        // against a relational database.
        _uow.Setup(u => u.ExecuteSerializableAsync<ApiResponse<UserDto>>(
                It.IsAny<Func<
                    CancellationToken,
                    Task<ApiResponse<UserDto>>>>(),
                It.IsAny<CancellationToken>()))
            .Returns((
                Func<CancellationToken, Task<ApiResponse<UserDto>>> operation,
                CancellationToken ct) =>
                    operation(ct));
        _uow.Setup(u => u.OperationLogs).Returns(new Mock<IRepository<OperationLog>>().Object);
    }

    private AuthService Create() => new(_uow.Object, new Mock<IJwtService>().Object);

    private RegisterRequest Request(string role) =>
        new(
            $"user_{Guid.NewGuid():N}",
            $"{Guid.NewGuid():N}@example.com",
            "Secret!12345",
            "Test User",
            role,
            role is "FarmManager" or "FarmStaff"
                ? _area.Id
                : null,
            null,
            role == "FarmStaff"
                ? _managerId
                : null);

    [Theory]
    [InlineData(" 1234567 ")]
    [InlineData("界界界界界界界界界界界界界界界界界界界界界界界界界")]
    public async Task RegistrationEnforcesPasswordPolicyBeforeCreatingAccount(string password)
    {
        var request = Request("FarmAdministrator") with { Password = password };
        await Assert.ThrowsAsync<AppException>(() => Create().RegisterAsync(
            request, UserRole.SystemAdministrator, _systemAdministratorId));
        Assert.Null(_createdUser);
    }

    [Fact]
    public async Task SystemAdministrator_CanCreateFarmAdministratorWithoutAreas()
    {
        var result = await Create().RegisterAsync(
            Request("FarmAdministrator"),
            UserRole.SystemAdministrator,
            _systemAdministratorId);

        result.Success.Should().BeTrue();

        _createdUser.Should().NotBeNull();
        _createdUser!.Role.Should()
            .Be(UserRole.FarmAdministrator);

        _createdUser.OwningFarmAdministratorId
            .Should().BeNull();

        _createdUser.ManagedAreas.Should().BeEmpty();
    }

    [Theory]
    [InlineData("FarmManager")]
    [InlineData("FarmStaff")]
    public async Task SystemAdministrator_CannotCreateEmployeeAccounts(
        string role)
    {
        var act = () => Create().RegisterAsync(
            Request(role),
            UserRole.SystemAdministrator,
            _systemAdministratorId);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(403);

        _createdUser.Should().BeNull();

        _uow.Verify(
            u => u.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData("FarmManager")]
    [InlineData("FarmStaff")]
    public async Task FarmAdministrator_CanCreateLowerRolesWithOwnership(
        string role)
    {
        var result = await Create().RegisterAsync(
            Request(role),
            UserRole.FarmAdministrator,
            _farmAdministratorId);

        result.Success.Should().BeTrue();

        _createdUser.Should().NotBeNull();

        _createdUser!.OwningFarmAdministratorId
            .Should().Be(_farmAdministratorId);

        _createdUser.Role.ToString()
            .Should().Be(role);

        _uow.Verify(
            u => u.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task FarmAdministrator_CannotCreateAnotherFarmAdministrator()
    {
        var act = () => Create().RegisterAsync(Request("FarmAdministrator"), UserRole.FarmAdministrator, _farmAdministratorId);
        await act.Should().ThrowAsync<CrabSenseBE.Application.Common.AppException>();
    }

    [Theory]
    [InlineData(UserRole.FarmManager, "FarmStaff")]
    [InlineData(UserRole.FarmManager, "FarmManager")]
    [InlineData(UserRole.FarmManager, "FarmAdministrator")]
    [InlineData(UserRole.FarmStaff, "FarmStaff")]
    [InlineData(UserRole.FarmStaff, "FarmManager")]
    [InlineData(UserRole.FarmStaff, "FarmAdministrator")]
    public async Task ManagerOrStaff_CannotCreateAccounts(
        UserRole callerRole,
        string requestedRole)
    {
        var act = () => Create().RegisterAsync(
            Request(requestedRole),
            callerRole,
            Guid.NewGuid());

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(403);

        _createdUser.Should().BeNull();
    }

    [Fact]
    public async Task Nobody_CanCreateSystemAdministrator()
    {
        var act = () => Create().RegisterAsync(Request("SystemAdministrator"), UserRole.SystemAdministrator, Guid.NewGuid());
        await act.Should().ThrowAsync<CrabSenseBE.Application.Common.AppException>();
    }

    [Fact]
    public async Task FarmAdministrator_CannotCreateEmployeeForUnmanagedArea()
    {
        var request = Request("FarmStaff") with { FarmingAreaId = Guid.NewGuid() };

        var act = () => Create().RegisterAsync(request, UserRole.FarmAdministrator, _farmAdministratorId);

        await act.Should().ThrowAsync<CrabSenseBE.Application.Common.AppException>();
    }

    [Fact]
    public async Task StaffMustBeAssignedToExactlyOneArea()
    {
        var request = Request("FarmStaff") with
        {
            FarmingAreaIds = new[]
            {
                _area.Id,
                Guid.NewGuid()
            }
        };

        var act = () => Create().RegisterAsync(
            request,
            UserRole.FarmAdministrator,
            _farmAdministratorId);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(400);

        _createdUser.Should().BeNull();
    }

    [Fact]
    public async Task FarmAdministrator_CreatesManagerWithMultipleManagedAreas()
    {
        var request = Request("FarmManager") with
        {
            FarmingAreaId = null,
            FarmingAreaIds = new[] { _area.Id, _secondManagedArea.Id, _area.Id }
        };

        var result = await Create().RegisterAsync(
            request, UserRole.FarmAdministrator, _farmAdministratorId);

        result.Data!.FarmingAreaId.Should().BeNull();
        result.Data.FarmingAreaIds.Should().BeEquivalentTo(
            new[] { _area.Id, _secondManagedArea.Id });
        _managerAssignments
            .Where(item => item.ManagerUserId == result.Data.Id)
            .Select(item => item.FarmingAreaId)
            .Should().BeEquivalentTo(new[] { _area.Id, _secondManagedArea.Id });
    }

    [Fact]
    public async Task FarmAdministrator_CannotAssignManagerToAnotherAdministratorsArea()
    {
        var request = Request("FarmManager") with
        {
            FarmingAreaId = null,
            FarmingAreaIds = new[] { _area.Id, _freeArea.Id }
        };

        var act = () => Create().RegisterAsync(
            request, UserRole.FarmAdministrator, _farmAdministratorId);

        (await act.Should().ThrowAsync<CrabSenseBE.Application.Common.AppException>())
            .Which.StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task Staff_keeps_one_manager_and_one_area_when_manager_has_multiple_areas()
    {
        _managerAssignments.Add(new FarmManagerAssignment
        {
            ManagerUserId = _managerId,
            FarmingAreaId = _secondManagedArea.Id,
            AssignedByUserId = _farmAdministratorId
        });
        var request = Request("FarmStaff") with
        {
            FarmingAreaId = _secondManagedArea.Id,
            ManagerUserId = _managerId
        };

        var result = await Create().RegisterAsync(
            request, UserRole.FarmAdministrator, _farmAdministratorId);

        var assignment = _staffAssignments.Should().ContainSingle(item =>
            item.StaffUserId == result.Data!.Id).Subject;
        assignment.ManagerUserId.Should().Be(_managerId);
        assignment.FarmingAreaId.Should().Be(_secondManagedArea.Id);
    }

    [Fact]
    public async Task SystemAdministrator_CannotCreateFarmAdministratorWithAreas()
    {
        var request = Request("FarmAdministrator") with
        {
            FarmingAreaIds = new[] { _freeArea.Id }
        };

        var act = () => Create().RegisterAsync(
            request,
            UserRole.SystemAdministrator,
            _systemAdministratorId);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(400);

        _createdUser.Should().BeNull();
    }

    [Fact]
    public async Task FarmAdministrator_CannotCreateManagerWithoutAreas()
    {
        var request = Request("FarmManager") with
        {
            FarmingAreaId = null,
            FarmingAreaIds = null
        };

        var act = () => Create().RegisterAsync(
            request,
            UserRole.FarmAdministrator,
            _farmAdministratorId);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(400);

        _createdUser.Should().BeNull();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task FarmAdministrator_CannotCreateStaffWithMissingAssignment(
        bool missingArea,
        bool missingManager)
    {
        var request = Request("FarmStaff") with
        {
            FarmingAreaId = missingArea
                ? null
                : _area.Id,

            ManagerUserId = missingManager
                ? null
                : _managerId
        };

        var act = () => Create().RegisterAsync(
            request,
            UserRole.FarmAdministrator,
            _farmAdministratorId);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(400);

        _createdUser.Should().BeNull();
    }

    [Fact]
    public async Task FarmAdministrator_CannotCreateStaffUnderForeignManager()
    {
        _users.Setup(r => r.GetByIdAsync(
                _managerId,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppUser
            {
                Id = _managerId,
                Role = UserRole.FarmManager,
                IsActive = true,
                OwningFarmAdministratorId = Guid.NewGuid()
            });

        var act = () => Create().RegisterAsync(
            Request("FarmStaff"),
            UserRole.FarmAdministrator,
            _farmAdministratorId);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(404);

        _createdUser.Should().BeNull();

        _staffAssignments.Should().BeEmpty();

        _uow.Verify(
            u => u.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task FarmAdministrator_CannotCreateStaffUnderManagerWithoutOwnership()
    {
        _users.Setup(r => r.GetByIdAsync(
                _managerId,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppUser
            {
                Id = _managerId,
                Role = UserRole.FarmManager,
                IsActive = true,
                OwningFarmAdministratorId = null
            });

        var act = () => Create().RegisterAsync(
            Request("FarmStaff"),
            UserRole.FarmAdministrator,
            _farmAdministratorId);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(404);

        _createdUser.Should().BeNull();

        _staffAssignments.Should().BeEmpty();
    }

    [Fact]
    public async Task FarmAdministrator_CannotCreateStaffUnderManagerWithoutAreaAssignment()
    {
        var request = Request("FarmStaff") with
        {
            FarmingAreaId = _secondManagedArea.Id,
            ManagerUserId = _managerId
        };

        var act = () => Create().RegisterAsync(
            request,
            UserRole.FarmAdministrator,
            _farmAdministratorId);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(400);

        _createdUser.Should().BeNull();
    }


    [Theory]
    [InlineData(UserRole.FarmManager, false, 400)]
    [InlineData(UserRole.FarmStaff, true, 404)]
    public async Task FarmAdministrator_CannotCreateStaffUnderInvalidManager(
        UserRole managerRole,
        bool isManagerActive,
        int expectedStatusCode)
    {
        _users.Setup(r => r.GetByIdAsync(
                _managerId,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppUser
            {
                Id = _managerId,
                Role = managerRole,
                IsActive = isManagerActive,
                OwningFarmAdministratorId = _farmAdministratorId
            });

        var request = Request("FarmStaff") with
        {
            FarmingAreaId = _area.Id,
            ManagerUserId = _managerId
        };

        var act = () => Create().RegisterAsync(
            request,
            UserRole.FarmAdministrator,
            _farmAdministratorId);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(expectedStatusCode);

        // Invalid Manager selection must not create
        // an employee account or a Staff assignment.
        _createdUser.Should().BeNull();
        _staffAssignments.Should().BeEmpty();

        _users.Verify(
            repository => repository.AddAsync(
                It.IsAny<AppUser>(),
                It.IsAny<CancellationToken>()),
            Times.Never);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }


    [Fact]
    public async Task FarmAdministrator_CannotCreateStaffUnderManagerWithForeignAreaAssignment()
    {
        var foreignAdministratorId = Guid.NewGuid();

        _freeArea.Administrators.Add(new AppUser
        {
            Id = foreignAdministratorId,
            Role = UserRole.FarmAdministrator,
            IsActive = true
        });

        // The Manager already manages the valid owned Area.
        // Add another assignment outside the Manager's ownership.
        _managerAssignments.Add(new FarmManagerAssignment
        {
            ManagerUserId = _managerId,
            FarmingAreaId = _freeArea.Id,
            AssignedByUserId = foreignAdministratorId
        });

        var request = Request("FarmStaff") with
        {
            FarmingAreaId = _area.Id,
            ManagerUserId = _managerId
        };

        var act = () => Create().RegisterAsync(
            request,
            UserRole.FarmAdministrator,
            _farmAdministratorId);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(403);

        _createdUser.Should().BeNull();
        _staffAssignments.Should().BeEmpty();

        // Existing Manager assignments must remain unchanged.
        _managerAssignments.Should().HaveCount(2);

        _managerAssignments.Should().ContainSingle(
            assignment =>
                assignment.ManagerUserId == _managerId
                && assignment.FarmingAreaId == _area.Id);

        _managerAssignments.Should().ContainSingle(
            assignment =>
                assignment.ManagerUserId == _managerId
                && assignment.FarmingAreaId == _freeArea.Id
                && assignment.AssignedByUserId == foreignAdministratorId);

        _users.Verify(
            repository => repository.AddAsync(
                It.IsAny<AppUser>(),
                It.IsAny<CancellationToken>()),
            Times.Never);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }


    [Fact]
    public async Task InactiveFarmAdministrator_CannotCreateEmployee()
    {
        _users.Setup(r => r.GetByIdAsync(
                _farmAdministratorId,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppUser
            {
                Id = _farmAdministratorId,
                Role = UserRole.FarmAdministrator,
                IsActive = false
            });

        var act = () => Create().RegisterAsync(
            Request("FarmManager"),
            UserRole.FarmAdministrator,
            _farmAdministratorId);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(403);

        _createdUser.Should().BeNull();
    }

    [Fact]
    public async Task RegisterAsync_RejectsCallerRoleMismatch()
    {
        var act = () => Create().RegisterAsync(
            Request("FarmManager"),
            UserRole.FarmAdministrator,
            _managerId);

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(403);

        _createdUser.Should().BeNull();
    }

    [Fact]
    public async Task RegisterAsync_executes_inside_serializable_transaction()
    {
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

        var result = await Create().RegisterAsync(
            Request("FarmManager"),
            UserRole.FarmAdministrator,
            _farmAdministratorId);

        result.Success.Should().BeTrue();

        _uow.Verify(
            u => u.ExecuteSerializableAsync<ApiResponse<UserDto>>(
                It.IsAny<Func<
                    CancellationToken,
                    Task<ApiResponse<UserDto>>>>(),
                It.IsAny<CancellationToken>()),
            Times.Once);

        transactionEntered.Should().BeFalse();
    }

    [Fact]
    public async Task RegisterAsync_does_not_bypass_failed_transaction()
    {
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

        var act = () => Create().RegisterAsync(
            Request("FarmManager"),
            UserRole.FarmAdministrator,
            _farmAdministratorId);

        await act.Should().ThrowAsync<
            Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException>();

        _createdUser.Should().BeNull();

        _uow.Verify(
            u => u.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

}

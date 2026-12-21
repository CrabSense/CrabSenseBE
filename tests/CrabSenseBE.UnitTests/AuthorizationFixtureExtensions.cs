
using System.Linq.Expressions;
using CrabSenseBE.Domain.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Moq;

namespace CrabSenseBE.UnitTests;

internal static class AuthorizationFixtureExtensions
{
    public static Mock<IRepository<T>> SetupAuthorizationReads<T>(
        this Mock<IRepository<T>> repository,
        Func<IEnumerable<T>> source)
        where T : BaseEntity
    {
        repository.Setup(x => x.GetByIdAsync(
                It.IsAny<Guid>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) =>
                source().FirstOrDefault(x => x.Id == id));

        repository.Setup(x => x.GetAllAsync(
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => source().ToList());

        repository.Setup(x => x.FindAsync(
                It.IsAny<Expression<Func<T, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                Expression<Func<T, bool>> predicate,
                CancellationToken _) =>
                source().Where(predicate.Compile()).ToList());

        repository.Setup(x => x.FirstOrDefaultAsync(
                It.IsAny<Expression<Func<T, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                Expression<Func<T, bool>> predicate,
                CancellationToken _) =>
                source().FirstOrDefault(predicate.Compile()));

        repository.Setup(x => x.AnyAsync(
                It.IsAny<Expression<Func<T, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                Expression<Func<T, bool>> predicate,
                CancellationToken _) =>
                source().Any(predicate.Compile()));

        repository.Setup(x => x.Query())
            .Returns(() => source().AsQueryable());

        return repository;
    }

    public static Mock<IRepository<T>> AuthorizationRepository<T>(
        Func<IEnumerable<T>> source)
        where T : BaseEntity
    {
        return new Mock<IRepository<T>>()
            .SetupAuthorizationReads(source);
    }

    public static AppUser CreateAdministrator(Guid id)
    {
        return new AppUser
        {
            Id = id,
            Username = $"fa-{id:N}",
            Role = UserRole.FarmAdministrator,
            IsActive = true
        };
    }

    public static AppUser CreateManager(
        Guid managerId,
        Guid administratorId)
    {
        return new AppUser
        {
            Id = managerId,
            Username = $"fm-{managerId:N}",
            Role = UserRole.FarmManager,
            IsActive = true,
            OwningFarmAdministratorId = administratorId
        };
    }

    public static FarmingArea CreateOwnedArea(
        Guid areaId,
        AppUser administrator)
    {
        return new FarmingArea
        {
            Id = areaId,
            Code = $"AREA-{areaId:N}",
            Name = "Test Farming Area",
            Administrators = { administrator }
        };
    }

    public static FarmManagerAssignment CreateManagerAssignment(
        Guid managerId,
        Guid areaId,
        Guid administratorId)
    {
        return new FarmManagerAssignment
        {
            Id = Guid.NewGuid(),
            ManagerUserId = managerId,
            FarmingAreaId = areaId,
            AssignedByUserId = administratorId
        };
    }

    public static void SetupAuthorizationGraph(
        this Mock<IUnitOfWork> uow,
        IEnumerable<AppUser> users,
        IEnumerable<FarmingArea> areas,
        IEnumerable<FarmManagerAssignment> managers,
        IEnumerable<FarmStaffAssignment> staff)
    {
        uow.Setup(x => x.CrabLotAreaInspections)
            .Returns(AuthorizationRepository(() => Array.Empty<CrabLotAreaInspection>()).Object);

        uow.Setup(x => x.Users)
            .Returns(AuthorizationRepository(() => users).Object);

        uow.Setup(x => x.FarmingAreas)
            .Returns(AuthorizationRepository(() => areas).Object);

        uow.Setup(x => x.FarmManagerAssignments)
            .Returns(AuthorizationRepository(() => managers).Object);

        uow.Setup(x => x.FarmStaffAssignments)
            .Returns(AuthorizationRepository(() => staff).Object);
    }


public static void SetupSingleAreaStaff(
    this Mock<IUnitOfWork> uow,
    Guid staffId,
    Guid areaId)
{
    var administrator =
        CreateAdministrator(Guid.NewGuid());

    var manager = CreateManager(
        Guid.NewGuid(),
        administrator.Id);

    var staff = new AppUser
    {
        Id = staffId,
        Username = "staff",
        Role = UserRole.FarmStaff,
        IsActive = true,
        OwningFarmAdministratorId = administrator.Id
    };

    uow.SetupAuthorizationGraph(
        users: new[]
        {
            administrator,
            manager,
            staff
        },
        areas: new[]
        {
            CreateOwnedArea(areaId, administrator)
        },
        managers: new[]
        {
            CreateManagerAssignment(
                manager.Id,
                areaId,
                administrator.Id)
        },
        staff: new[]
        {
            new FarmStaffAssignment
            {
                Id = Guid.NewGuid(),
                StaffUserId = staffId,
                ManagerUserId = manager.Id,
                FarmingAreaId = areaId,
                AssignedByUserId = administrator.Id
            }
        });
}



public static void SetupSingleAreaManager(
    this Mock<IUnitOfWork> uow,
    Guid managerId,
    Guid areaId)
{
    var administrator =
        CreateAdministrator(Guid.NewGuid());

    var manager = CreateManager(
        managerId,
        administrator.Id);

    uow.SetupAuthorizationGraph(
        users: new[]
        {
            administrator,
            manager
        },
        areas: new[]
        {
            CreateOwnedArea(areaId, administrator)
        },
        managers: new[]
        {
            CreateManagerAssignment(
                managerId,
                areaId,
                administrator.Id)
        },
        staff: Array.Empty<FarmStaffAssignment>());
}

}

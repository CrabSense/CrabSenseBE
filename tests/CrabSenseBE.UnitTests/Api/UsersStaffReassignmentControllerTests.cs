
using System.Reflection;
using CrabSenseBE.Api.Controllers;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Auth;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Xunit;

namespace CrabSenseBE.UnitTests.Api;

public sealed class UsersStaffReassignmentControllerTests
{
    private readonly Mock<IUserAdminService> _users = new();
    private readonly Mock<IAuthService> _auth = new();
    private readonly Mock<ICurrentUserService> _currentUser = new();

    private UsersController Create()
    {
        return new UsersController(
            _users.Object,
            _auth.Object,
            _currentUser.Object);
    }

    [Fact]
    public void UpdateStaffAssignment_HasExpectedRoute()
    {
        var method = typeof(UsersController).GetMethod(
            nameof(UsersController.UpdateStaffAssignment));

        Assert.NotNull(method);

        var route = method!.GetCustomAttribute<HttpPutAttribute>();

        Assert.NotNull(route);

        Assert.Equal(
            "{id:guid}/staff-assignment",
            route!.Template);
    }

    [Fact]
    public void UpdateStaffAssignment_RequiresFarmAdministrator()
    {
        var method = typeof(UsersController).GetMethod(
            nameof(UsersController.UpdateStaffAssignment));

        Assert.NotNull(method);

        var authorization = method!
            .GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(authorization);

        Assert.Equal(
            AppRoles.FarmAdministrator,
            authorization!.Roles);
    }

    [Fact]
    public void UpdateStaffAssignment_DoesNotAllowAnonymousAccess()
    {
        var method = typeof(UsersController).GetMethod(
            nameof(UsersController.UpdateStaffAssignment));

        Assert.NotNull(method);

        Assert.Null(
            method!.GetCustomAttribute<AllowAnonymousAttribute>());

        Assert.Null(
            typeof(UsersController)
                .GetCustomAttribute<AllowAnonymousAttribute>());
    }

    [Fact]
    public async Task UpdateStaffAssignment_PassesAuthenticatedActorToService()
    {
        var administratorId = Guid.NewGuid();
        var staffId = Guid.NewGuid();

        var request = new UpdateStaffAssignmentRequest(
            Guid.NewGuid(),
            Guid.NewGuid());

        _currentUser.SetupGet(user => user.IsAuthenticated)
            .Returns(true);

        _currentUser.SetupGet(user => user.UserId)
            .Returns(administratorId);

        var expected = ApiResponse<UserDto>.Ok(
            default!,
            "Staff assignment updated successfully.");

        _users.Setup(service =>
                service.UpdateStaffAssignmentAsync(
                    staffId,
                    request,
                    UserRole.FarmAdministrator,
                    administratorId,
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        var result = await Create().UpdateStaffAssignment(
            staffId,
            request,
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);

        Assert.Same(expected, ok.Value);

        _users.Verify(service =>
                service.UpdateStaffAssignmentAsync(
                    staffId,
                    request,
                    UserRole.FarmAdministrator,
                    administratorId,
                    It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task UpdateStaffAssignment_RejectsInvalidActor(
        bool authenticated,
        bool emptyUserId)
    {
        _currentUser.SetupGet(user => user.IsAuthenticated)
            .Returns(authenticated);

        _currentUser.SetupGet(user => user.UserId)
            .Returns(emptyUserId ? Guid.Empty : Guid.NewGuid());

        var failure = await Assert.ThrowsAsync<AppException>(
            () => Create().UpdateStaffAssignment(
                Guid.NewGuid(),
                new UpdateStaffAssignmentRequest(
                    Guid.NewGuid(),
                    Guid.NewGuid()),
                CancellationToken.None));

        Assert.Equal(401, failure.StatusCode);

        _users.Verify(service =>
                service.UpdateStaffAssignmentAsync(
                    It.IsAny<Guid>(),
                    It.IsAny<UpdateStaffAssignmentRequest>(),
                    It.IsAny<UserRole>(),
                    It.IsAny<Guid>(),
                    It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task UpdateStaffAssignment_PreservesServiceConflict()
    {
        var administratorId = Guid.NewGuid();

        _currentUser.SetupGet(user => user.IsAuthenticated)
            .Returns(true);

        _currentUser.SetupGet(user => user.UserId)
            .Returns(administratorId);

        var expected = AppException.Conflict(
            "The Staff assignment has changed.");

        _users.Setup(service =>
                service.UpdateStaffAssignmentAsync(
                    It.IsAny<Guid>(),
                    It.IsAny<UpdateStaffAssignmentRequest>(),
                    UserRole.FarmAdministrator,
                    administratorId,
                    It.IsAny<CancellationToken>()))
            .ThrowsAsync(expected);

        var actual = await Assert.ThrowsAsync<AppException>(
            () => Create().UpdateStaffAssignment(
                Guid.NewGuid(),
                new UpdateStaffAssignmentRequest(
                    Guid.NewGuid(),
                    Guid.NewGuid()),
                CancellationToken.None));

        Assert.Same(expected, actual);
        Assert.Equal(409, actual.StatusCode);
    }
}

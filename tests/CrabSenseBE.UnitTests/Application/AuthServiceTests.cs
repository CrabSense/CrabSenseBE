using System.Security.Cryptography;
using System.Text;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Auth;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Moq;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using CrabSenseBE.UnitTests;

namespace CrabSenseBE.UnitTests.Application;

public class AuthServiceTests
{
    private readonly Mock<IUnitOfWork> _uowMock = new();
    private readonly Mock<IJwtService> _jwtMock = new();

    public AuthServiceTests()
    {
        var managers = new Mock<IRepository<FarmManagerAssignment>>();
        managers.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<FarmManagerAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FarmManagerAssignment>());
        var staff = new Mock<IRepository<FarmStaffAssignment>>();
        staff.Setup(r => r.FirstOrDefaultAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<FarmStaffAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((FarmStaffAssignment?)null);
        _uowMock.Setup(u => u.FarmManagerAssignments).Returns(managers.Object);
        _uowMock.Setup(u => u.FarmStaffAssignments).Returns(staff.Object);
    }

    private AuthService CreateService() => new(_uowMock.Object, _jwtMock.Object);

    [Fact]
    public async Task ProfilePhoto_IsPrivateAndOnlyReadableByItsOwner()
    {
        var user = new AppUser { IsActive = true, Role = UserRole.FarmAdministrator };
        var users = new Mock<IRepository<AppUser>>();
        users.SetupAuthorizationReads(() => new[] { user });
        _uowMock.Setup(u => u.Users).Returns(users.Object);
        var assets = new Mock<IRepository<MediaAsset>>();
        var saved = new List<MediaAsset>();
        assets.Setup(a => a.AddAsync(It.IsAny<MediaAsset>(), It.IsAny<CancellationToken>()))
            .Callback<MediaAsset, CancellationToken>((asset, _) => saved.Add(asset)).Returns(Task.CompletedTask);
        assets.Setup(a => a.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => saved.SingleOrDefault(a => a.Id == id));
        _uowMock.Setup(u => u.MediaAssets).Returns(assets.Object);
        var media = new Mock<IMediaStorageService>();
        media.SetupGet(m => m.ProviderName).Returns("Local");
        media.Setup(m => m.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), "image/jpeg",
            "profiles/avatars", It.IsAny<CancellationToken>(), false))
            .ReturnsAsync(new MediaUploadResult("stored-key", null, null, null, 10));
        media.Setup(m => m.EnsurePrivateAccessAsync("stored-key", It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        media.Setup(m => m.DownloadAsync("stored-key", It.IsAny<CancellationToken>())).ReturnsAsync(new MemoryStream());
        var service = new AuthService(_uowMock.Object, _jwtMock.Object, media: media.Object);
        using var image = new SkiaSharp.SKBitmap(50, 50);
        using var png = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        using var file = new MemoryStream(png.ToArray());
        var response = await service.UploadAvatarAsync(user.Id, file);
        response.Data!.AvatarUrl.Should().Be("/api/auth/me/avatar?v=" + saved.Single().Id);
        saved.Single().IsShared.Should().BeFalse();
        using var read = await service.GetAvatarAsync(user.Id);
        saved.Single().UploadedBy = Guid.NewGuid();
        await Assert.ThrowsAsync<AppException>(() => service.GetAvatarAsync(user.Id));
        media.Verify(m => m.DownloadAsync("stored-key", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("", "secret")]
    [InlineData("  ", "secret")]
    [InlineData("user", "  ")]
    [InlineData("user", "")]
    public async Task Login_RejectsBlankInputBeforeLookup(string username, string password)
    {
        var login = () => CreateService().LoginAsync(new LoginRequest(username, password));
        (await login.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(401);
        _uowMock.VerifyGet(u => u.Users, Times.Never);
    }

    [Theory]
    [InlineData("testuser", "password123")]
    [InlineData("  TESTUSER ", "  password123 ")]
    [InlineData(" Test@Example.COM ", "password123")]
    public async Task Login_WithValidCredentials_ReturnsToken(string identifier, string password)
    {
        // Arrange
        var passwordHash = BCrypt.Net.BCrypt.HashPassword(password);
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            Username = "testuser",
            Email = "test@example.com",
            PasswordHash = passwordHash,
            FullName = "Test User",
            Role = UserRole.FarmStaff,
            IsActive = true
        };

        var userRepoMock = new Mock<IRepository<AppUser>>();

        userRepoMock.SetupAuthorizationReads(
            () => new[] { user });
        userRepoMock.Setup(r => r.Update(It.IsAny<AppUser>()));

        _uowMock.Setup(u => u.Users).Returns(userRepoMock.Object);
        _uowMock.Setup(u => u.OperationLogs).Returns(new Mock<IRepository<OperationLog>>().Object);
        _uowMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
        var expiresAt = DateTime.UtcNow.AddMinutes(30);
        _jwtMock.Setup(j => j.GenerateAccessToken(It.IsAny<AppUser>()))
            .Returns(new AccessTokenResult("access_token", expiresAt));
        _jwtMock.Setup(j => j.GenerateRefreshToken()).Returns("refresh_token");

        var service = CreateService();

        // Act
        var result = await service.LoginAsync(new LoginRequest(identifier, password));

        // Assert
        result.Success.Should().BeTrue();
        result.Data.Should().NotBeNull();
        result.Data!.AccessToken.Should().Be("access_token");
        result.Data.ExpiresAt.Should().Be(expiresAt);
        user.RefreshToken.Should().BeNull();
        user.RefreshTokenHash.Should().Be(
            Hash("refresh_token"));
        user.RefreshTokenHash.Should().NotBe("refresh_token");
    }


[Fact]
public async Task Login_WithWrongPassword_ThrowsUnauthorized()
{
    // Arrange
    var user = new AppUser
    {
        Username = "testuser",
        PasswordHash =
            BCrypt.Net.BCrypt.HashPassword("correctpassword"),
        IsActive = true
    };

    var userRepoMock = new Mock<IRepository<AppUser>>();

    userRepoMock.SetupAuthorizationReads(
        () => new[] { user });

    _uowMock.Setup(u => u.Users)
        .Returns(userRepoMock.Object);

    _uowMock.Setup(u => u.OperationLogs)
        .Returns(new Mock<IRepository<OperationLog>>().Object);

    var service = CreateService();

    // Act & Assert
    var exception = await Assert.ThrowsAsync<AppException>(
        () => service.LoginAsync(
            new LoginRequest(
                "testuser",
                "wrongpassword")));

    exception.StatusCode.Should().Be(401);

    _jwtMock.Verify(
        jwt => jwt.GenerateAccessToken(
            It.IsAny<AppUser>()),
        Times.Never);
}


    [Fact]
    public async Task Login_WhenManagedAreasNotLoaded_DoesNotThrow500()
    {
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            Username = "owner",
            Email = "owner@crabsense.local",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("Owner@123"),
            FullName = "Chủ trại",
            Role = UserRole.FarmAdministrator,
            IsActive = true,
            ManagedAreas = null!
        };

        var userRepoMock = new Mock<IRepository<AppUser>>();

        userRepoMock.SetupAuthorizationReads(
            () => new[] { user });
        userRepoMock.Setup(r => r.Update(It.IsAny<AppUser>()));
        _uowMock.Setup(u => u.Users).Returns(userRepoMock.Object);
        _uowMock.Setup(u => u.OperationLogs).Returns(new Mock<IRepository<OperationLog>>().Object);
        _uowMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
        _jwtMock.Setup(j => j.GenerateAccessToken(It.IsAny<AppUser>()))
            .Returns(new AccessTokenResult(
                "access_token", DateTime.UtcNow.AddMinutes(30)));
        _jwtMock.Setup(j => j.GenerateRefreshToken()).Returns("refresh_token");

        var result = await CreateService().LoginAsync(new LoginRequest("owner", "Owner@123"));

        result.Success.Should().BeTrue();
        result.Data!.User.Username.Should().Be("owner");
    }

    [Theory]
    [InlineData("1234567")]
    [InlineData("        ")]
    [InlineData("OldPassword123!")]
    [InlineData("012345678901234567890123456789012345678901234567890123456789012345678901é")]
    public async Task Invalid_password_change_preserves_session(string replacement)
    {
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            Username = "staff",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("OldPassword123!", 4),
            RefreshToken = "refresh",
            TokenVersion = 4
        };
        var users = new Mock<IRepository<AppUser>>();
        users.Setup(repo => repo.GetByIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _uowMock.Setup(unit => unit.Users).Returns(users.Object);
        var service = CreateService();

        await Assert.ThrowsAsync<AppException>(() => service.ChangePasswordAsync(
            user.Id, new ChangePasswordRequest("OldPassword123!", replacement)));
        user.TokenVersion.Should().Be(4);
        user.RefreshToken.Should().Be("refresh");
        _uowMock.Verify(unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Logout_and_change_password_revoke_access_and_refresh_sessions()
    {
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            Username = "staff",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("OldPassword123!"),
            RefreshToken = "refresh",
            RefreshTokenExpiry = DateTime.UtcNow.AddDays(1),
            TokenVersion = 4
        };
        var users = new Mock<IRepository<AppUser>>();
        users.Setup(repo => repo.GetByIdAsync(
                user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        users.Setup(repo => repo.Update(user));
        _uowMock.Setup(unit => unit.Users).Returns(users.Object);
        _uowMock.Setup(unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        var service = CreateService();

        await service.LogoutAsync(user.Id);
        user.TokenVersion.Should().Be(5);
        user.RefreshToken.Should().BeNull();

        user.RefreshToken = "refresh-2";
        user.RefreshTokenExpiry = DateTime.UtcNow.AddDays(1);
        await service.ChangePasswordAsync(
            user.Id,
            new ChangePasswordRequest("OldPassword123!", "NewPassword123!"));

        user.TokenVersion.Should().Be(6);
        user.RefreshToken.Should().BeNull();
        user.RefreshTokenExpiry.Should().BeNull();
        BCrypt.Net.BCrypt.Verify("NewPassword123!", user.PasswordHash)
            .Should().BeTrue();
    }

    [Fact]
    public async Task Refresh_token_is_rotated_and_previous_value_cannot_be_reused()
    {
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            Username = "manager",
            Email = "manager@example.test",
            Role = UserRole.FarmManager,
            IsActive = true,
            RefreshToken = "old-refresh",
            RefreshTokenExpiry = DateTime.UtcNow.AddDays(1)
        };
        var users = new Mock<IRepository<AppUser>>();
        users.Setup(repo => repo.FirstOrDefaultAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<AppUser, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                System.Linq.Expressions.Expression<Func<AppUser, bool>> predicate,
                CancellationToken _) =>
                new[] { user }.AsQueryable().FirstOrDefault(predicate));
        users.Setup(repo => repo.Update(user));
        _uowMock.Setup(unit => unit.Users).Returns(users.Object);
        _uowMock.Setup(unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        var accessExpiresAt = DateTime.UtcNow.AddMinutes(15);
        _jwtMock.Setup(jwt => jwt.GenerateAccessToken(user))
            .Returns(new AccessTokenResult("access", accessExpiresAt));
        _jwtMock.SetupSequence(jwt => jwt.GenerateRefreshToken())
            .Returns("new-refresh")
            .Returns("another-refresh");
        var service = CreateService();

        var result = await service.RefreshTokenAsync(
            new RefreshTokenRequest("old-refresh"));
        result.Data!.RefreshToken.Should().Be("new-refresh");
        result.Data.ExpiresAt.Should().Be(accessExpiresAt);
        user.RefreshToken.Should().BeNull();
        user.RefreshTokenHash.Should().Be(
            Hash("new-refresh"));

        var reuse = () => service.RefreshTokenAsync(
            new RefreshTokenRequest("old-refresh"));
        (await reuse.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(401);
    }

    [Fact]
    public async Task Concurrent_refresh_loser_is_rejected_as_replay()
    {
        const string oldRefresh = "old-refresh";
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            Username = "manager",
            IsActive = true,
            RefreshTokenHash = Hash(oldRefresh),
            RefreshTokenExpiry = DateTime.UtcNow.AddDays(1),
            RefreshTokenVersion = 3
        };
        var users = new Mock<IRepository<AppUser>>();
        users.Setup(repo => repo.FirstOrDefaultAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<AppUser, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _uowMock.Setup(unit => unit.Users).Returns(users.Object);
        _uowMock.Setup(unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateConcurrencyException());
        _jwtMock.Setup(jwt => jwt.GenerateAccessToken(user))
            .Returns(new AccessTokenResult(
                "discarded-access", DateTime.UtcNow.AddMinutes(15)));
        _jwtMock.Setup(jwt => jwt.GenerateRefreshToken())
            .Returns("discarded-refresh");

        var act = () => CreateService().RefreshTokenAsync(
            new RefreshTokenRequest(oldRefresh));

        (await act.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(401);
    }


[Theory]
[InlineData(false)]
[InlineData(true)]
public async Task StaffReassignment_RejectsPreviouslyIssuedRefreshToken(
    bool useLegacyPlaintext)
{
    const string oldRefreshToken = "old-staff-refresh";

    var user = new AppUser
    {
        Id = Guid.NewGuid(),
        Username = "reassigned-staff",
        Email = "staff@example.test",
        Role = UserRole.FarmStaff,
        IsActive = true,
        OwningFarmAdministratorId = Guid.NewGuid(),

        RefreshToken = useLegacyPlaintext
            ? oldRefreshToken
            : null,

        RefreshTokenHash = useLegacyPlaintext
            ? null
            : Hash(oldRefreshToken),

        RefreshTokenExpiry =
            DateTime.UtcNow.AddDays(1),

        RefreshTokenVersion = 7,
        TokenVersion = 5
    };

    var users = new Mock<IRepository<AppUser>>();

    users.Setup(repo => repo.FirstOrDefaultAsync(
            It.IsAny<System.Linq.Expressions.Expression<
                Func<AppUser, bool>>>(),
            It.IsAny<CancellationToken>()))
        .ReturnsAsync((
            System.Linq.Expressions.Expression<
                Func<AppUser, bool>> predicate,
            CancellationToken _) =>
            new[] { user }
                .AsQueryable()
                .FirstOrDefault(predicate));

    _uowMock.Setup(unit => unit.Users)
        .Returns(users.Object);

    user.InvalidateSessionsForStaffReassignment(
        DateTime.UtcNow);

    var service = CreateService();

    var act = () => service.RefreshTokenAsync(
        new RefreshTokenRequest(oldRefreshToken));

    (await act.Should().ThrowAsync<AppException>())
        .Which.StatusCode.Should().Be(401);

    user.RefreshToken.Should().BeNull();
    user.RefreshTokenHash.Should().BeNull();
    user.RefreshTokenExpiry.Should().BeNull();

    user.TokenVersion.Should().Be(6);
    user.RefreshTokenVersion.Should().Be(8);

    users.Verify(repo => repo.Update(
        It.IsAny<AppUser>()),
        Times.Never);

    _uowMock.Verify(unit => unit.SaveChangesAsync(
        It.IsAny<CancellationToken>()),
        Times.Never);

    _jwtMock.Verify(jwt => jwt.GenerateAccessToken(
        It.IsAny<AppUser>()),
        Times.Never);

    _jwtMock.Verify(jwt => jwt.GenerateRefreshToken(),
        Times.Never);
}



[Fact]
public async Task StaffReassignment_LoginCreatesNewSessionWithoutRestoringOldTokens()
{
    const string password = "StaffPassword123!";
    const string oldRefreshToken = "old-staff-refresh";
    const string newRefreshToken = "new-staff-refresh";

    var user = new AppUser
    {
        Id = Guid.NewGuid(),
        Username = "reassigned-staff",
        Email = "staff@example.test",
        FullName = "Test Staff",
        PasswordHash =
            BCrypt.Net.BCrypt.HashPassword(password),

        Role = UserRole.FarmStaff,
        IsActive = true,
        OwningFarmAdministratorId = Guid.NewGuid(),

        RefreshTokenHash = Hash(oldRefreshToken),
        RefreshTokenExpiry =
            DateTime.UtcNow.AddDays(1),

        RefreshTokenVersion = 7,
        TokenVersion = 5
    };

    var originalOwnerId =
        user.OwningFarmAdministratorId;

    var originalPasswordHash = user.PasswordHash;

    var users = new Mock<IRepository<AppUser>>();

    users.SetupAuthorizationReads(
        () => new[] { user });

    var logs = new Mock<IRepository<OperationLog>>();

    logs.Setup(repo => repo.AddAsync(
            It.IsAny<OperationLog>(),
            It.IsAny<CancellationToken>()))
        .Returns(Task.CompletedTask);

    _uowMock.Setup(unit => unit.Users)
        .Returns(users.Object);

    _uowMock.Setup(unit => unit.OperationLogs)
        .Returns(logs.Object);

    _uowMock.Setup(unit => unit.SaveChangesAsync(
            It.IsAny<CancellationToken>()))
        .ReturnsAsync(1);

    var issuedTokenVersion = -1;

    _jwtMock.Setup(jwt => jwt.GenerateAccessToken(
            It.IsAny<AppUser>()))
        .Callback<AppUser>(account =>
        {
            issuedTokenVersion = account.TokenVersion;
        })
        .Returns(new AccessTokenResult(
            "new-access-token",
            DateTime.UtcNow.AddMinutes(30)));

    _jwtMock.Setup(jwt => jwt.GenerateRefreshToken())
        .Returns(newRefreshToken);

    user.InvalidateSessionsForStaffReassignment(
        DateTime.UtcNow);

    var service = CreateService();

    var login = await service.LoginAsync(
        new LoginRequest(user.Username, password));

    login.Success.Should().BeTrue();
    login.Data.Should().NotBeNull();

    login.Data!.AccessToken
        .Should().Be("new-access-token");

    login.Data.RefreshToken
        .Should().Be(newRefreshToken);

    issuedTokenVersion.Should().Be(6);

    user.TokenVersion.Should().Be(6);
    user.RefreshTokenVersion.Should().Be(9);

    user.RefreshToken.Should().BeNull();

    user.RefreshTokenHash
        .Should().Be(Hash(newRefreshToken));

    user.RefreshTokenHash
        .Should().NotBe(Hash(oldRefreshToken));

    user.RefreshTokenExpiry.Should().NotBeNull();

    user.RefreshTokenExpiry!.Value
        .Should().BeAfter(DateTime.UtcNow);

    user.OwningFarmAdministratorId
        .Should().Be(originalOwnerId);

    user.PasswordHash.Should().Be(originalPasswordHash);
    user.Role.Should().Be(UserRole.FarmStaff);
    user.IsActive.Should().BeTrue();

    var replay = () => service.RefreshTokenAsync(
        new RefreshTokenRequest(oldRefreshToken));

    (await replay.Should().ThrowAsync<AppException>())
        .Which.StatusCode.Should().Be(401);

    _jwtMock.Verify(jwt => jwt.GenerateAccessToken(
        It.IsAny<AppUser>()),
        Times.Once);

    _jwtMock.Verify(jwt => jwt.GenerateRefreshToken(),
        Times.Once);

    _uowMock.Verify(unit => unit.SaveChangesAsync(
        It.IsAny<CancellationToken>()),
        Times.Once);

    user.RefreshTokenVersion.Should().Be(9);
    user.TokenVersion.Should().Be(6);

    user.RefreshTokenHash
        .Should().Be(Hash(newRefreshToken));
}



[Fact]
public async Task StaffReassignment_InactiveStaffCannotCreateNewSession()
{
    const string password = "StaffPassword123!";

    var user = new AppUser
    {
        Id = Guid.NewGuid(),
        Username = "inactive-staff",
        Email = "inactive@example.test",
        Role = UserRole.FarmStaff,
        IsActive = false,
        OwningFarmAdministratorId = Guid.NewGuid(),

        PasswordHash =
            BCrypt.Net.BCrypt.HashPassword(password),

        RefreshTokenHash = Hash("old-refresh"),

        RefreshTokenExpiry =
            DateTime.UtcNow.AddDays(1),

        RefreshTokenVersion = 7,
        TokenVersion = 5
    };

    var users = new Mock<IRepository<AppUser>>();

    users.SetupAuthorizationReads(
        () => new[] { user });

    var logs = new Mock<IRepository<OperationLog>>();

    logs.Setup(repo => repo.AddAsync(
            It.IsAny<OperationLog>(),
            It.IsAny<CancellationToken>()))
        .Returns(Task.CompletedTask);

    _uowMock.Setup(unit => unit.Users)
        .Returns(users.Object);

    _uowMock.Setup(unit => unit.OperationLogs)
        .Returns(logs.Object);

    _uowMock.Setup(unit => unit.SaveChangesAsync(
            It.IsAny<CancellationToken>()))
        .ReturnsAsync(1);

    user.InvalidateSessionsForStaffReassignment(
        DateTime.UtcNow);

    var service = CreateService();

    var login = () => service.LoginAsync(
        new LoginRequest(user.Username, password));

    (await login.Should().ThrowAsync<AppException>())
        .Which.StatusCode.Should().Be(401);

    var refresh = () => service.RefreshTokenAsync(
        new RefreshTokenRequest("old-refresh"));

    (await refresh.Should().ThrowAsync<AppException>())
        .Which.StatusCode.Should().Be(401);

    user.IsActive.Should().BeFalse();
    user.Role.Should().Be(UserRole.FarmStaff);

    user.TokenVersion.Should().Be(6);
    user.RefreshTokenVersion.Should().Be(8);

    user.RefreshToken.Should().BeNull();
    user.RefreshTokenHash.Should().BeNull();
    user.RefreshTokenExpiry.Should().BeNull();

    users.Verify(repo => repo.Update(
        It.IsAny<AppUser>()),
        Times.Never);

    _jwtMock.Verify(jwt => jwt.GenerateAccessToken(
        It.IsAny<AppUser>()),
        Times.Never);

    _jwtMock.Verify(jwt => jwt.GenerateRefreshToken(),
        Times.Never);
}


    [Fact]
    public async Task Login_succeeds_again_only_after_account_is_reactivated()
    {
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            Username = "reactivated",
            Email = "reactivated@example.test",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("Password123!"),
            Role = UserRole.FarmStaff,
            IsActive = false,
            TokenVersion = 1
        };
        var users = new Mock<IRepository<AppUser>>();

        users.SetupAuthorizationReads(
            () => new[] { user });
        users.Setup(repo => repo.Update(user));
        var logs = new Mock<IRepository<OperationLog>>();
        logs.Setup(repo => repo.AddAsync(
                It.IsAny<OperationLog>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _uowMock.Setup(unit => unit.Users).Returns(users.Object);
        _uowMock.Setup(unit => unit.OperationLogs).Returns(logs.Object);
        _uowMock.Setup(unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        _jwtMock.Setup(jwt => jwt.GenerateAccessToken(user))
            .Returns(new AccessTokenResult(
                "access", DateTime.UtcNow.AddMinutes(30)));
        _jwtMock.Setup(jwt => jwt.GenerateRefreshToken()).Returns("refresh");
        var service = CreateService();

        var lockedLogin = () => service.LoginAsync(
            new LoginRequest(user.Username, "Password123!"));
        (await lockedLogin.Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(401);

        user.IsActive = true;
        var result = await service.LoginAsync(
            new LoginRequest(user.Username, "Password123!"));

        result.Success.Should().BeTrue();
        result.Data!.AccessToken.Should().Be("access");
    }

    [Fact]
    public async Task Login_uses_configured_refresh_lifetime()
    {
        var user = new AppUser
        {
            Id = Guid.NewGuid(), Username = "policy-user", Role = UserRole.FarmStaff,
            IsActive = true, PasswordHash = BCrypt.Net.BCrypt.HashPassword("Password123!")
        };
        var users = new Mock<IRepository<AppUser>>();

        users.SetupAuthorizationReads(
            () => new[] { user });
        _uowMock.Setup(x => x.Users).Returns(users.Object);
        _uowMock.Setup(x => x.OperationLogs).Returns(new Mock<IRepository<OperationLog>>().Object);
        _jwtMock.Setup(x => x.GenerateAccessToken(user)).Returns(new AccessTokenResult("access", DateTime.UtcNow.AddMinutes(15)));
        _jwtMock.Setup(x => x.GenerateRefreshToken()).Returns("refresh");
        var platform = new Mock<CrabSenseBE.Application.Interfaces.ISystemPlatformService>();
        platform.Setup(x => x.GetPolicyAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResponse<CrabSenseBE.Application.DTOs.SystemPlatform.SecurityPolicyDto>.Ok(
                new CrabSenseBE.Application.DTOs.SystemPlatform.SecurityPolicyDto(7, 3, true)));
        var before = DateTime.UtcNow;
        await new AuthService(_uowMock.Object, _jwtMock.Object, platform.Object)
            .LoginAsync(new LoginRequest(user.Username, "Password123!"));
        user.RefreshTokenExpiry!.Value.Should().BeOnOrAfter(before.AddDays(7));
        user.RefreshTokenExpiry.Value.Should().BeBefore(DateTime.UtcNow.AddDays(7).AddSeconds(1));
    }


[Fact]
public async Task Known_account_failure_threshold_notifies_platform_admin()
{
    var user = new AppUser
    {
        Id = Guid.NewGuid(),
        Username = "staff",
        Email = "staff@example.test",
        IsActive = true,
        Role = UserRole.FarmStaff,
        PasswordHash =
            BCrypt.Net.BCrypt.HashPassword("Correct123!")
    };

    var admin = new AppUser
    {
        Id = Guid.NewGuid(),
        Username = "system-admin",
        Email = "admin@example.test",
        IsActive = true,
        Role = UserRole.SystemAdministrator
    };

    var users = new Mock<IRepository<AppUser>>();

    users.SetupAuthorizationReads(
        () => new[] { user, admin });

    var logs = new Mock<IRepository<OperationLog>>();

    logs.Setup(x => x.CountAsync(
            It.IsAny<System.Linq.Expressions.Expression<
                Func<OperationLog, bool>>>(),
            It.IsAny<CancellationToken>()))
        .ReturnsAsync(2);

    var notifications =
        new Mock<IRepository<Notification>>();

    _uowMock.Setup(x => x.Users)
        .Returns(users.Object);

    _uowMock.Setup(x => x.OperationLogs)
        .Returns(logs.Object);

    _uowMock.Setup(x => x.Notifications)
        .Returns(notifications.Object);

    var platform =
        new Mock<CrabSenseBE.Application.Interfaces
            .ISystemPlatformService>();

    platform.Setup(x => x.GetPolicyAsync(
            It.IsAny<CancellationToken>()))
        .ReturnsAsync(
            ApiResponse<
                CrabSenseBE.Application.DTOs.SystemPlatform
                    .SecurityPolicyDto>.Ok(
                new CrabSenseBE.Application.DTOs.SystemPlatform
                    .SecurityPolicyDto(7, 3, true)));

    var service = new AuthService(
        _uowMock.Object,
        _jwtMock.Object,
        platform.Object);

    var act = () => service.LoginAsync(
        new LoginRequest(user.Username, "wrong"));

    (await act.Should().ThrowAsync<AppException>())
        .Which.StatusCode.Should().Be(401);

    logs.Verify(x => x.AddAsync(
            It.Is<OperationLog>(log =>
                log.UserId == user.Id
                && log.Action == "LoginFailed"),
            It.IsAny<CancellationToken>()),
        Times.Once);

    logs.Verify(x => x.AddAsync(
            It.Is<OperationLog>(log =>
                log.Action == "LoginFailureThresholdReached"),
            It.IsAny<CancellationToken>()),
        Times.Once);

    notifications.Verify(x => x.AddAsync(
            It.Is<Notification>(notification =>
                notification.UserId == admin.Id
                && notification.Channel == "in_app"),
            It.IsAny<CancellationToken>()),
        Times.Once);

    _jwtMock.Verify(
        jwt => jwt.GenerateAccessToken(
            It.IsAny<AppUser>()),
        Times.Never);
}


    private static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

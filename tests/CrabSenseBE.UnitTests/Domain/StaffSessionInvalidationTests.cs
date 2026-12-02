
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using FluentAssertions;
using Xunit;

namespace CrabSenseBE.UnitTests.DomainTests;

public class StaffSessionInvalidationTests
{
    private static AppUser CreateStaff(
        bool isActive = true)
    {
        return new AppUser
        {
            Id = Guid.NewGuid(),
            Username = "staff_test",
            Email = "staff@example.com",
            FullName = "Test Staff",
            PasswordHash = "test-password-hash",
            UserCode = "FST-00001",
            Role = UserRole.FarmStaff,
            OwningFarmAdministratorId = Guid.NewGuid(),
            IsActive = isActive,

            RefreshToken = "legacy-test-token",
            RefreshTokenHash = "test-refresh-hash",
            RefreshTokenExpiry = new DateTime(
                2026, 12, 31, 8, 0, 0,
                DateTimeKind.Utc),

            RefreshTokenVersion = 7,
            TokenVersion = 5,

            CreatedAt = new DateTime(
                2026, 1, 1, 8, 0, 0,
                DateTimeKind.Utc),

            UpdatedAt = new DateTime(
                2026, 1, 2, 8, 0, 0,
                DateTimeKind.Utc),

            LastLoginAt = new DateTime(
                2026, 1, 3, 8, 0, 0,
                DateTimeKind.Utc),

            LastLoginIp = "127.0.0.1",
            LastUserAgent = "Test Client"
        };
    }

    private static void AssertSessionStateUnchanged(
        AppUser user,
        AppUser original)
    {
        user.RefreshToken
            .Should().Be(original.RefreshToken);

        user.RefreshTokenHash
            .Should().Be(original.RefreshTokenHash);

        user.RefreshTokenExpiry
            .Should().Be(original.RefreshTokenExpiry);

        user.RefreshTokenVersion
            .Should().Be(original.RefreshTokenVersion);

        user.TokenVersion
            .Should().Be(original.TokenVersion);

        user.UpdatedAt
            .Should().Be(original.UpdatedAt);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InvalidateSessions_RevokesSessionsAndPreservesAccount(
        bool isActive)
    {
        var staff = CreateStaff(isActive);

        var originalId = staff.Id;
        var originalOwner = staff.OwningFarmAdministratorId;
        var originalCreatedAt = staff.CreatedAt;
        var originalLastLoginAt = staff.LastLoginAt;

        var changedAt = new DateTime(
            2026, 11, 30, 8, 0, 0,
            DateTimeKind.Utc);

        staff.InvalidateSessionsForStaffReassignment(
            changedAt);

        staff.RefreshToken.Should().BeNull();
        staff.RefreshTokenHash.Should().BeNull();
        staff.RefreshTokenExpiry.Should().BeNull();

        staff.RefreshTokenVersion.Should().Be(8);
        staff.TokenVersion.Should().Be(6);
        staff.UpdatedAt.Should().Be(changedAt);

        staff.Id.Should().Be(originalId);
        staff.OwningFarmAdministratorId
            .Should().Be(originalOwner);

        staff.Role.Should().Be(UserRole.FarmStaff);
        staff.IsActive.Should().Be(isActive);

        staff.Username.Should().Be("staff_test");
        staff.Email.Should().Be("staff@example.com");
        staff.FullName.Should().Be("Test Staff");
        staff.PasswordHash.Should().Be("test-password-hash");
        staff.UserCode.Should().Be("FST-00001");

        staff.CreatedAt.Should().Be(originalCreatedAt);
        staff.LastLoginAt.Should().Be(originalLastLoginAt);
        staff.LastLoginIp.Should().Be("127.0.0.1");
        staff.LastUserAgent.Should().Be("Test Client");
    }

    [Fact]
    public void InvalidateSessions_AdvancesVersionsEvenWithoutRefreshSession()
    {
        var staff = CreateStaff();

        staff.RefreshToken = null;
        staff.RefreshTokenHash = null;
        staff.RefreshTokenExpiry = null;

        staff.InvalidateSessionsForStaffReassignment(
            DateTime.UtcNow);

        staff.RefreshToken.Should().BeNull();
        staff.RefreshTokenHash.Should().BeNull();
        staff.RefreshTokenExpiry.Should().BeNull();

        staff.RefreshTokenVersion.Should().Be(8);
        staff.TokenVersion.Should().Be(6);
    }

    [Theory]
    [InlineData(UserRole.SystemAdministrator)]
    [InlineData(UserRole.FarmAdministrator)]
    [InlineData(UserRole.FarmManager)]
    public void InvalidateSessions_RejectsNonStaffAccounts(
        UserRole role)
    {
        var staff = CreateStaff();
        var original = CreateStaff();

        staff.Role = role;

        var act = () =>
            staff.InvalidateSessionsForStaffReassignment(
                DateTime.UtcNow);

        act.Should().Throw<InvalidOperationException>();

        AssertSessionStateUnchanged(staff, original);

        staff.Role.Should().Be(role);
    }

    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void InvalidateSessions_RejectsNonUtcTimestamp(
        DateTimeKind kind)
    {
        var staff = CreateStaff();
        var original = CreateStaff();

        var timestamp = DateTime.SpecifyKind(
            DateTime.UtcNow,
            kind);

        var act = () =>
            staff.InvalidateSessionsForStaffReassignment(
                timestamp);

        act.Should().Throw<ArgumentException>();

        AssertSessionStateUnchanged(staff, original);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InvalidateSessions_OverflowDoesNotPartiallyMutateAccount(
        bool refreshVersionOverflow)
    {
        var staff = CreateStaff();
        var original = CreateStaff();

        if (refreshVersionOverflow)
        {
            staff.RefreshTokenVersion = int.MaxValue;
            original.RefreshTokenVersion = int.MaxValue;
        }
        else
        {
            staff.TokenVersion = int.MaxValue;
            original.TokenVersion = int.MaxValue;
        }

        var act = () =>
            staff.InvalidateSessionsForStaffReassignment(
                DateTime.UtcNow);

        act.Should().Throw<OverflowException>();

        AssertSessionStateUnchanged(staff, original);
    }
}

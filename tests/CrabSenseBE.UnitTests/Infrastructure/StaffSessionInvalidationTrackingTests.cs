
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CrabSenseBE.UnitTests.Infrastructure;

public class StaffSessionInvalidationTrackingTests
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
    [InlineData(true)]
    [InlineData(false)]
    public void InvalidateSessions_ModifiesOnlySessionProperties(
        bool isActive)
    {
        using var context = CreateContext();

        var administrator = new AppUser
        {
            Role = UserRole.FarmAdministrator,
            IsActive = true
        };

        var staff = new AppUser
        {
            Role = UserRole.FarmStaff,
            OwningFarmAdministratorId = administrator.Id,
            OwningFarmAdministrator = administrator,
            IsActive = isActive,

            Username = "tracking_staff",
            Email = "tracking@example.com",
            PasswordHash = "test-hash",

            RefreshToken = "legacy-token",
            RefreshTokenHash = "refresh-hash",
            RefreshTokenExpiry = new DateTime(
                2026, 12, 31, 8, 0, 0,
                DateTimeKind.Utc),

            RefreshTokenVersion = 7,
            TokenVersion = 5,

            UpdatedAt = new DateTime(
                2026, 1, 1, 8, 0, 0,
                DateTimeKind.Utc)
        };

        context.AttachRange(administrator, staff);

        context.ChangeTracker.DetectChanges();

        context.ChangeTracker.HasChanges()
            .Should().BeFalse();

        var changedAt = new DateTime(
            2026, 11, 30, 8, 0, 0,
            DateTimeKind.Utc);

        staff.InvalidateSessionsForStaffReassignment(
            changedAt);

        context.ChangeTracker.DetectChanges();

        var entry = context.Entry(staff);

        entry.State.Should().Be(EntityState.Modified);

        var modifiedProperties = entry.Properties
            .Where(property => property.IsModified)
            .Select(property => property.Metadata.Name)
            .ToArray();

        modifiedProperties.Should().BeEquivalentTo(
            new[]
            {
                nameof(AppUser.RefreshToken),
                nameof(AppUser.RefreshTokenHash),
                nameof(AppUser.RefreshTokenExpiry),
                nameof(AppUser.RefreshTokenVersion),
                nameof(AppUser.TokenVersion),
                nameof(AppUser.UpdatedAt)
            });

        entry.Property(x => x.RefreshTokenVersion)
            .OriginalValue.Should().Be(7);

        entry.Property(x => x.RefreshTokenVersion)
            .CurrentValue.Should().Be(8);

        entry.Property(x => x.TokenVersion)
            .OriginalValue.Should().Be(5);

        entry.Property(x => x.TokenVersion)
            .CurrentValue.Should().Be(6);

        entry.Property(x => x.RefreshTokenVersion)
            .Metadata.IsConcurrencyToken
            .Should().BeTrue();

        entry.Property(x => x.OwningFarmAdministratorId)
            .IsModified.Should().BeFalse();

        entry.Property(x => x.Role)
            .IsModified.Should().BeFalse();

        entry.Property(x => x.IsActive)
            .IsModified.Should().BeFalse();

        staff.IsActive.Should().Be(isActive);

        staff.OwningFarmAdministrator
            .Should().BeSameAs(administrator);

        context.Entry(administrator)
            .State.Should().Be(EntityState.Unchanged);

        context.ChangeTracker.Entries()
            .Where(item =>
                item.State == EntityState.Added ||
                item.State == EntityState.Deleted)
            .Should().BeEmpty();
    }

    [Fact]
public void AppUser_BothSessionVersionsAreConcurrencyTokens()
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

    using var context = new AppDbContext(options);

    var entityType = context.Model.FindEntityType(
        typeof(AppUser));

    Assert.NotNull(entityType);

    var accessTokenVersion = entityType!.FindProperty(
        nameof(AppUser.TokenVersion));

    var refreshTokenVersion = entityType.FindProperty(
        nameof(AppUser.RefreshTokenVersion));

    Assert.NotNull(accessTokenVersion);
    Assert.NotNull(refreshTokenVersion);

    Assert.True(accessTokenVersion!.IsConcurrencyToken);
    Assert.True(refreshTokenVersion!.IsConcurrencyToken);
}
}

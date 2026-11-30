
using CrabSenseBE.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace CrabSenseBE.UnitTests.DomainTests;

public class FarmStaffAssignmentMutationTests
{
    private static FarmStaffAssignment CreateAssignment()
    {
        return new FarmStaffAssignment
        {
            Id = Guid.NewGuid(),
            StaffUserId = Guid.NewGuid(),
            FarmingAreaId = Guid.NewGuid(),
            ManagerUserId = Guid.NewGuid(),
            AssignedByUserId = Guid.NewGuid(),
            CreatedAt = new DateTime(
                2026, 1, 1, 8, 0, 0,
                DateTimeKind.Utc),
            UpdatedAt = new DateTime(
                2026, 1, 2, 8, 0, 0,
                DateTimeKind.Utc)
        };
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Reassign_UpdatesOnlyAssignmentFields(
        bool changeArea,
        bool changeManager)
    {
        var assignment = CreateAssignment();

        var originalId = assignment.Id;
        var originalStaffId = assignment.StaffUserId;
        var originalCreatedAt = assignment.CreatedAt;

        var targetAreaId = changeArea
            ? Guid.NewGuid()
            : assignment.FarmingAreaId;

        var targetManagerId = changeManager
            ? Guid.NewGuid()
            : assignment.ManagerUserId;

        var actorId = Guid.NewGuid();

        var changedAt = new DateTime(
            2026, 1, 3, 8, 0, 0,
            DateTimeKind.Utc);

        assignment.Reassign(
            targetAreaId,
            targetManagerId,
            actorId,
            changedAt);

        assignment.Id.Should().Be(originalId);
        assignment.StaffUserId.Should().Be(originalStaffId);
        assignment.CreatedAt.Should().Be(originalCreatedAt);

        assignment.FarmingAreaId.Should().Be(targetAreaId);
        assignment.ManagerUserId.Should().Be(targetManagerId);
        assignment.AssignedByUserId.Should().Be(actorId);
        assignment.UpdatedAt.Should().Be(changedAt);
    }

    [Fact]
    public void Reassign_NoOpPreservesEntireAssignment()
    {
        var assignment = CreateAssignment();

        var originalId = assignment.Id;
        var originalStaffId = assignment.StaffUserId;
        var originalAreaId = assignment.FarmingAreaId;
        var originalManagerId = assignment.ManagerUserId;
        var originalActorId = assignment.AssignedByUserId;
        var originalCreatedAt = assignment.CreatedAt;
        var originalUpdatedAt = assignment.UpdatedAt;

        assignment.Reassign(
            originalAreaId,
            originalManagerId,
            Guid.NewGuid(),
            DateTime.UtcNow);

        assignment.Id.Should().Be(originalId);
        assignment.StaffUserId.Should().Be(originalStaffId);
        assignment.FarmingAreaId.Should().Be(originalAreaId);
        assignment.ManagerUserId.Should().Be(originalManagerId);
        assignment.AssignedByUserId.Should().Be(originalActorId);
        assignment.CreatedAt.Should().Be(originalCreatedAt);
        assignment.UpdatedAt.Should().Be(originalUpdatedAt);
    }

    [Theory]
    [InlineData("EmptyArea")]
    [InlineData("EmptyManager")]
    [InlineData("EmptyActor")]
    [InlineData("SelfManager")]
    [InlineData("NonUtcTimestamp")]
    public void Reassign_InvalidInputDoesNotMutateAssignment(
        string failure)
    {
        var assignment = CreateAssignment();

        var originalId = assignment.Id;
        var originalStaffId = assignment.StaffUserId;
        var originalAreaId = assignment.FarmingAreaId;
        var originalManagerId = assignment.ManagerUserId;
        var originalActorId = assignment.AssignedByUserId;
        var originalCreatedAt = assignment.CreatedAt;
        var originalUpdatedAt = assignment.UpdatedAt;

        var targetAreaId = Guid.NewGuid();
        var targetManagerId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var changedAt = DateTime.UtcNow;

        switch (failure)
        {
            case "EmptyArea":
                targetAreaId = Guid.Empty;
                break;

            case "EmptyManager":
                targetManagerId = Guid.Empty;
                break;

            case "EmptyActor":
                actorId = Guid.Empty;
                break;

            case "SelfManager":
                targetManagerId = assignment.StaffUserId;
                break;

            case "NonUtcTimestamp":
                changedAt = DateTime.SpecifyKind(
                    changedAt,
                    DateTimeKind.Unspecified);
                break;

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(failure));
        }

        var act = () => assignment.Reassign(
            targetAreaId,
            targetManagerId,
            actorId,
            changedAt);

        act.Should().Throw<ArgumentException>();

        assignment.Id.Should().Be(originalId);
        assignment.StaffUserId.Should().Be(originalStaffId);
        assignment.FarmingAreaId.Should().Be(originalAreaId);
        assignment.ManagerUserId.Should().Be(originalManagerId);
        assignment.AssignedByUserId.Should().Be(originalActorId);
        assignment.CreatedAt.Should().Be(originalCreatedAt);
        assignment.UpdatedAt.Should().Be(originalUpdatedAt);
    }
}

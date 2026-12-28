using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Rules;
using FluentAssertions;
using CrabSenseBE.Application.Services;

namespace CrabSenseBE.UnitTests.Workflow;

public sealed class CrabLotWorkflowRulesTests
{
    [Fact]
    public void ValidWorkflowTransitions_AreAllowed()
    {
        foreach (var (current, next) in new[]
        {
            (CrabLotStatuses.Pending, CrabLotStatuses.Inspecting),
            (CrabLotStatuses.Pending, CrabLotStatuses.PendingStocking),
            (CrabLotStatuses.Inspecting, CrabLotStatuses.PendingStocking),
            (CrabLotStatuses.Inspecting, CrabLotStatuses.Cancelled),
            (CrabLotStatuses.PendingStocking, CrabLotStatuses.Allocating),
            (CrabLotStatuses.Allocating, CrabLotStatuses.Completed)
        })
        {
            CrabLotWorkflowRules.CanTransition(current, next).Should().BeTrue();
        }
    }

    [Fact]
    public void InvalidTransitionsAndLifecycleStates_AreProtected()
    {
        CrabLotWorkflowRules.CanTransition(
            CrabLotStatuses.Pending,
            CrabLotStatuses.Completed)
            .Should().BeFalse();

        CrabLotWorkflowRules.CanTransition(
            CrabLotStatuses.PendingStocking,
            CrabLotStatuses.Completed)
            .Should().BeFalse();

        CrabLotWorkflowRules.CanTransition(
            CrabLotStatuses.Completed,
            CrabLotStatuses.Allocating)
            .Should().BeFalse();

        CrabLotWorkflowRules.CanTransition(
            CrabLotStatuses.Cancelled,
            CrabLotStatuses.Pending)
            .Should().BeFalse();

        CrabLotWorkflowRules.CanTransition(
            "InvalidStatus",
            CrabLotStatuses.Allocating)
            .Should().BeFalse();

        var lot = new CrabLot
        {
            Status = CrabLotStatuses.Pending
        };

        CrabLotWorkflowRules.CanStartStocking(lot)
            .Should().BeFalse();

        lot.Status = CrabLotStatuses.Allocating;

        CrabLotWorkflowRules.CanStartStocking(lot)
            .Should().BeTrue();

        CrabLotWorkflowRules.CanRegisterCrabs(lot)
            .Should().BeFalse();

        lot.StockedAt = DateTime.UtcNow;

        CrabLotWorkflowRules.CanStartStocking(lot)
            .Should().BeFalse();

        CrabLotWorkflowRules.CanRegisterCrabs(lot)
            .Should().BeTrue();

        lot.ClosedAt = DateTime.UtcNow;

        CrabLotWorkflowRules.CanRegisterCrabs(lot)
            .Should().BeFalse();

        CrabLotWorkflowRules.CanTransition(
            lot,
            CrabLotStatuses.Completed)
            .Should().BeFalse();

        CrabLotWorkflowRules.IsCompleted(lot)
            .Should().BeFalse();

        var candidate = new CrabLot
        {
            Status = CrabLotStatuses.Allocating
        };

        CrabLotRegistrationGuard.IsRegistrationCandidate(candidate)
            .Should().BeTrue();

        candidate.Status = CrabLotStatuses.PendingStocking;

        CrabLotRegistrationGuard.IsRegistrationCandidate(candidate)
            .Should().BeFalse();

        candidate.Status = CrabLotStatuses.Completed;

        CrabLotRegistrationGuard.IsRegistrationCandidate(candidate)
            .Should().BeFalse();
    }
}

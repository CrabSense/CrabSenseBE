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
        CrabLotWorkflowRules.CanTransition(
            CrabLotStatuses.Pending,
            CrabLotStatuses.Allocating)
            .Should().BeTrue();

        CrabLotWorkflowRules.CanTransition(
            CrabLotStatuses.Pending,
            CrabLotStatuses.Cancelled)
            .Should().BeTrue();

        CrabLotWorkflowRules.CanTransition(
            CrabLotStatuses.Allocating,
            CrabLotStatuses.PendingApproval)
            .Should().BeTrue();

        CrabLotWorkflowRules.CanTransition(
            CrabLotStatuses.PendingApproval,
            CrabLotStatuses.Allocating)
            .Should().BeTrue();

        CrabLotWorkflowRules.CanTransition(
            CrabLotStatuses.PendingApproval,
            CrabLotStatuses.Completed)
            .Should().BeTrue();
    }

    [Fact]
    public void InvalidTransitionsAndLifecycleStates_AreProtected()
    {
        CrabLotWorkflowRules.CanTransition(
            CrabLotStatuses.Pending,
            CrabLotStatuses.Completed)
            .Should().BeFalse();

        CrabLotWorkflowRules.CanTransition(
            CrabLotStatuses.Allocating,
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
            CrabLotStatuses.PendingApproval)
            .Should().BeFalse();

        CrabLotWorkflowRules.IsCompleted(lot)
            .Should().BeFalse();

        var candidate = new CrabLot
        {
            Status = CrabLotStatuses.Allocating
        };

        CrabLotRegistrationGuard.IsRegistrationCandidate(candidate)
            .Should().BeTrue();

        candidate.Status = CrabLotStatuses.PendingApproval;

        CrabLotRegistrationGuard.IsRegistrationCandidate(candidate)
            .Should().BeFalse();

        candidate.Status = CrabLotStatuses.Completed;

        CrabLotRegistrationGuard.IsRegistrationCandidate(candidate)
            .Should().BeFalse();
    }
}

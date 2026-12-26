using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Core.Actions;
using Synvanta.Automation.Simulation;
using Xunit;

namespace Synvanta.Automation.Integration.Tests;

public sealed class Phase5RecoveryPersistenceTests
{
    [Theory]
    [InlineData(ActionStatus.Proposed)]
    [InlineData(ActionStatus.Validating)]
    [InlineData(ActionStatus.Accepted)]
    public async Task Recovery_cancels_persisted_predispatch_action_without_dispatch_and_releases_slot(ActionStatus persistedStatus)
    {
        using var host = new Phase4TestHost();
        host.Gate.IsReady = false;
        _ = await host.IngestServerSnapshotAsync();
        var projection = await host.GetProjectionAsync();
        var now = host.Clock.UtcNow;
        var valid = FakeActionProposalFactory.CreateGainExperienceProposal(projection, 1);
        var invalid = valid with
        {
            Parameters = new DomainObject(
                new DomainContractRef("fake.gain-experience", 1),
                new ObjectValue([new DomainField("amount", new IntegerValue(0))])),
        };
        var rejected = await host.Decisions.SubmitAsync(invalid, new PolicyRef("test", 1), 0);
        Assert.Equal(DecisionGateOutcome.Rejected, rejected.Outcome);
        Assert.Null(rejected.ActionId);

        var actionId = ActionId.New();
        var initial = new ActionRecord(
            actionId,
            rejected.Id,
            valid.ActionType,
            valid.Parameters,
            valid.BasedOnObservationId,
            valid.BasedOnProjectionRevision,
            valid.Preconditions.ToArray(),
            valid.ExpectedEffects,
            new ActionBaseline(projection.Revision, projection.RemotePosition, projection.LastSnapshotId, projection.LastObservationId, projection.GameState!),
            ActionStatus.Proposed,
            null,
            now,
            now,
            null,
            null,
            0,
            null,
            [],
            null,
            1);

        var transitions = new List<ActionTransition>();
        var record = initial;
        if (persistedStatus is not ActionStatus.Proposed)
        {
            var validating = ActionStateMachine.Apply(initial, ActionStatus.Validating, now, "AdmissionStarted");
            record = validating.Next;
            transitions.Add(validating.Transition);
        }

        if (persistedStatus == ActionStatus.Accepted)
        {
            var accepted = ActionStateMachine.Apply(record, ActionStatus.Accepted, now, "AdmissionAccepted", verificationDeadline: new UtcInstant(now.Value.AddSeconds(5)));
            record = accepted.Next;
            transitions.Add(accepted.Transition);
        }

        Assert.Equal(persistedStatus, record.Status);
        Assert.Equal(0, record.DispatchAttemptCount);
        Assert.Null(record.DispatchTime);
        Assert.Null(record.DispatchIntent);
        Assert.Equal(actionId, await host.UnitOfWork.ExecuteAsync(async (context, token) =>
        {
            await context.Actions.SaveAsync(new ActionSaveRequest(null, record, transitions, null, null, [], true, false), token);
            return await context.Actions.GetSlotHolderAsync(token);
        }));

        Assert.True(await host.Recovery.TryRecoverAsync());

        var recovered = await host.GetActionAsync(actionId);
        Assert.NotNull(recovered);
        Assert.Equal(ActionStatus.Cancelled, recovered.Status);
        Assert.Equal(ActionStatus.Cancelled, recovered.FinalStatus);
        Assert.Equal(0, recovered.DispatchAttemptCount);
        Assert.Null(recovered.DispatchTime);
        Assert.Null(recovered.DispatchIntent);
        Assert.Equal(record.RowVersion + 1, recovered.RowVersion);
        Assert.Null(await host.GetSlotHolderAsync());
        var history = await host.ListTransitionsAsync(actionId);
        Assert.Equal(transitions.Count + 1, history.Count);
        Assert.Contains(history, static item => item.ReasonCode == "RecoveryPreDispatchCancelled" && item.To == ActionStatus.Cancelled);
        Assert.Empty(await host.ListVerificationsAsync(actionId));
        Assert.Null(await host.UnitOfWork.ReadAsync((context, token) => context.Actions.GetDispatchReceiptAsync(actionId, token)));
        Assert.Empty(await host.ListNonTerminalAsync());
    }
}

using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Audit;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using Synvanta.Automation.FakeAdapter;
using Synvanta.Automation.Simulation;
using Xunit;

namespace Synvanta.Automation.Integration.Tests;

public sealed class ActionLifecycleIntegrationTests
{
    private const string Balance = FakeWorldNames.AccountBalance;
    private const string Items = FakeWorldNames.ItemCount;
    private const string Level = FakeWorldNames.PlayerLevel;

    [Fact]
    public async Task Successful_buy_item_completes_full_serial_lifecycle()
    {
        using var host = new ActionTestHost();
        var initial = await host.IngestInitialSnapshotAsync();
        var proposal = FakeActionProposalFactory.CreateBuyItemProposal(initial, quantity: 1);

        var decision = await host.Decisions.SubmitAsync(proposal, new PolicyRef("test.strategy", 1), 7);

        Assert.Equal(DecisionGateOutcome.AcceptedForAction, decision.Outcome);
        var actionId = Assert.NotNull(decision.ActionId);
        var admitted = await host.GetActionAsync(actionId);
        Assert.NotNull(admitted);
        Assert.Equal(ActionStatus.Dispatched, admitted.Status);
        Assert.Null(admitted.FinalStatus);
        Assert.Equal(1, admitted.DispatchAttemptCount);
        Assert.Equal(host.Clock.UtcNow, admitted.DispatchTime);
        Assert.Equal(host.Clock.UtcNow.Value.AddSeconds(5), admitted.VerificationDeadline!.Value.Value);
        Assert.NotNull(admitted.Baseline);
        Assert.NotNull(admitted.DispatchIntent);
        Assert.Equal(3, admitted.Baseline.GameState.Root.Fields.Count);
        Assert.Equal(actionId, await host.UnitOfWork.ReadAsync(static (c, t) => c.Actions.GetSlotHolderAsync(t)));
        Assert.Equal(0, host.Server.DispatchCount);
        Assert.Equal(initial.Revision, (await host.GetProjectionAsync()).Revision);

        var dispatched = await host.Dispatcher.DispatchPendingAsync();

        Assert.Equal(1, dispatched);
        Assert.Equal(1, host.Server.DispatchCount);
        var completed = await host.GetActionAsync(actionId);
        Assert.NotNull(completed);
        Assert.Equal(ActionStatus.Confirmed, completed.Status);
        Assert.Equal(ActionStatus.Confirmed, completed.FinalStatus);
        Assert.Equal(1, completed.DispatchAttemptCount);
        Assert.NotNull(completed.LatestVerificationId);
        Assert.Single(completed.VerificationObservationIds);
        Assert.Null(await host.UnitOfWork.ReadAsync(static (c, t) => c.Actions.GetSlotHolderAsync(t)));
        Assert.Null(await host.GetSlotHolderActionAsync());

        var projection = await host.GetProjectionAsync();
        Assert.Equal(990, ActionTestHost.ReadField(projection, Balance));
        Assert.Equal(4, ActionTestHost.ReadField(projection, Items));
        Assert.Equal(1, ActionTestHost.ReadField(projection, Level));
        Assert.Equal(2, projection.Revision.Value);
        Assert.Equal("P:1", projection.RemotePosition!.Token);
        

        var transitions = await host.ListTransitionsAsync(actionId);
        Assert.Equal(
            [ActionStatus.Proposed, ActionStatus.Validating, ActionStatus.Accepted, ActionStatus.Dispatched, ActionStatus.AwaitingObservation, ActionStatus.Verifying, ActionStatus.Confirmed],
            transitions.Select(static t => t.To).Prepend(ActionStatus.Proposed).ToArray());
        Assert.All(transitions, static t => Assert.NotEmpty(t.ReasonCode));

        var verifications = await host.ListVerificationsAsync(actionId);
        var verification = Assert.Single(verifications);
        Assert.Equal(VerificationVerdict.Confirmed, verification.Result.Verdict);
        Assert.Equal(EffectObservation.ExpectedStateObserved, verification.Result.ObservedEffects);
        Assert.Equal(CausalityAssessment.ProvenByAuthoritativeLink, verification.Result.Causality);
        Assert.Empty(verification.Result.UnexpectedPaths);
        Assert.Contains(verification.Result.Proofs, static p => p.Kind == VerificationProofKind.AuthoritativeSuccess);
        Assert.Equal(FakeGameVerifier.PolicyRef, verification.Verifier);

        var receipt = await host.GetReceiptAsync(actionId);
        Assert.NotNull(receipt);
        Assert.Equal(DispatchReceiptKind.Accepted, receipt.Kind);
        Assert.Equal("fake.action-accepted", receipt.ReasonCode);

        var observationId = Assert.Single(completed.VerificationObservationIds);
        var observation = await host.UnitOfWork.ReadAsync((c, t) => c.Observations.GetAsync(observationId, t));
        Assert.NotNull(observation);
        Assert.Equal(actionId, observation.ActionId);
        Assert.Equal(ObservationProcessingStatus.Applied, observation.Status);
        Assert.Contains(observation.NormalizedUpdates, static u => u is EventUpdate { EventType: "actionSucceeded" });
        Assert.Contains(observation.NormalizedUpdates, static u => u is AbsoluteSet);

        var inbound = Assert.Single(host.ReadInboundRows());
        Assert.Equal(observationId, inbound.ConsumedObservationId);
        Assert.Equal(2, await host.UnitOfWork.ReadAsync(static async (c, t) => (await c.Observations.ListAsync(0, 100, t)).Count));

        var audit = await host.UnitOfWork.ReadAsync(static (c, t) => c.Audit.ReadAsync(0, 1000, t));
        Assert.Contains(audit, a => a.EventType == Synvanta.Automation.Contracts.Audit.AuditEventTypes.DecisionRecorded && a.ActionId == actionId);
        Assert.Contains(audit, a => a.EventType == Synvanta.Automation.Contracts.Audit.AuditEventTypes.DispatchReceiptRecorded && a.ActionId == actionId);
        Assert.Contains(audit, a => a.EventType == Synvanta.Automation.Contracts.Audit.AuditEventTypes.VerificationRecorded && a.ActionId == actionId);
        Assert.Equal(6, audit.Count(a => a.EventType == Synvanta.Automation.Contracts.Audit.AuditEventTypes.ActionTransitioned && a.ActionId == actionId));
        Assert.Equal(actionId, (await host.GetDecisionAsync(decision.Id))!.ActionId);
    }

    [Fact]
    public async Task Strict_serial_rejects_proposals_while_action_is_dispatched_or_indeterminate()
    {
        using var host = new ActionTestHost();
        var initial = await host.IngestInitialSnapshotAsync();
        var first = await host.Decisions.SubmitAsync(FakeActionProposalFactory.CreateBuyItemProposal(initial), new PolicyRef("test", 1), 1);
        var firstId = Assert.NotNull(first.ActionId);

        var blocked = await host.Decisions.SubmitAsync(
            FakeActionProposalFactory.CreateGainExperienceProposal(initial),
            new PolicyRef("test", 1),
            2);
        Assert.Equal(DecisionGateOutcome.Rejected, blocked.Outcome);
        Assert.Null(blocked.ActionId);
        Assert.Contains(blocked.Reasons, static r => r.Code == ActionReasonCodes.ActionSlotBusy);
        Assert.NotNull(await host.GetDecisionAsync(blocked.Id));
        Assert.Single(await host.ListActionsAsync());

        await host.Dispatcher.DispatchPendingAsync();
        var resolved = await host.GetActionAsync(firstId);
        Assert.Equal(ActionStatus.Confirmed, resolved!.Status);

        var updated = await host.GetProjectionAsync();
        var next = await host.Decisions.SubmitAsync(
            FakeActionProposalFactory.CreateGainExperienceProposal(updated),
            new PolicyRef("test", 1),
            3);
        Assert.Equal(DecisionGateOutcome.AcceptedForAction, next.Outcome);
        Assert.NotNull(next.ActionId);
        await host.Dispatcher.DispatchPendingAsync();
        var second = await host.GetActionAsync(next.ActionId!.Value);
        Assert.Equal(ActionStatus.Confirmed, second!.Status);
        Assert.Equal(2, host.Server.DispatchCount);
        var projection = await host.GetProjectionAsync();
        Assert.Equal(2, ActionTestHost.ReadField(projection, Level));
        
    }

    [Fact]
    public async Task Precondition_failure_rejects_action_and_releases_slot_without_dispatch()
    {
        using var host = new ActionTestHost(new FakeWorldState(AccountBalance: 5, ItemCount: 0, PlayerLevel: 1));
        var initial = await host.IngestInitialSnapshotAsync();
        var proposal = FakeActionProposalFactory.CreateBuyItemProposal(initial, quantity: 1);

        var decision = await host.Decisions.SubmitAsync(proposal, new PolicyRef("test", 1), 0);

        Assert.Equal(DecisionGateOutcome.AcceptedForAction, decision.Outcome);
        var actionId = Assert.NotNull(decision.ActionId);
        var action = await host.GetActionAsync(actionId);
        Assert.NotNull(action);
        Assert.Equal(ActionStatus.Rejected, action.Status);
        Assert.Equal(ActionStatus.Rejected, action.FinalStatus);
        Assert.Equal(0, action.DispatchAttemptCount);
        Assert.Null(action.DispatchIntent);
        Assert.Equal(0, host.Server.DispatchCount);
        Assert.Null(await host.GetSlotHolderActionAsync());
        var transitions = await host.ListTransitionsAsync(actionId);
        Assert.Equal(2, transitions.Count);
        Assert.Equal(ActionStatus.Validating, transitions[0].To);
        Assert.Equal(ActionStatus.Rejected, transitions[1].To);
        Assert.Equal(ActionReasonCodes.PreconditionUnsatisfied, transitions[1].ReasonCode);
        Assert.Empty(await host.ListVerificationsAsync(actionId));
        Assert.Equal(0, await host.Dispatcher.DispatchPendingAsync());
        Assert.Equal(5, ActionTestHost.ReadField(await host.GetProjectionAsync(), Balance));
    }

    [Fact]
    public async Task Gate_rejects_stale_base_invalid_parameters_and_unknown_action_without_action_rows()
    {
        using var host = new ActionTestHost();
        var initial = await host.IngestInitialSnapshotAsync();
        var stale = FakeActionProposalFactory.CreateBuyItemProposal(initial);
        host.Server.SetField(FakeWorldField.ItemCount, 4);
        Assert.Equal(1, await host.DrainPolledAsync());

        var staleDecision = await host.Decisions.SubmitAsync(stale, new PolicyRef("test", 1), 0);
        Assert.Equal(DecisionGateOutcome.Rejected, staleDecision.Outcome);
        Assert.Contains(staleDecision.Reasons, static r => r.Code == ActionReasonCodes.StaleBase);
        Assert.Null(staleDecision.ActionId);

        var current = await host.GetProjectionAsync();
        var valid = FakeActionProposalFactory.CreateBuyItemProposal(current);
        var invalidParams = valid with
        {
            Parameters = new DomainObject(
                new DomainContractRef("fake.buy-item", 1),
                new ObjectValue([new DomainField("quantity", new IntegerValue(0))])),
        };
        var invalidDecision = await host.Decisions.SubmitAsync(invalidParams, new PolicyRef("test", 1), 0);
        Assert.Equal(DecisionGateOutcome.Rejected, invalidDecision.Outcome);
        Assert.Contains(invalidDecision.Reasons, static r => r.Code == ActionReasonCodes.InvalidParameters);

        var unknown = valid with { ActionType = new ActionType("NotARealAction") };
        var unknownDecision = await host.Decisions.SubmitAsync(unknown, new PolicyRef("test", 1), 0);
        Assert.Equal(DecisionGateOutcome.Rejected, unknownDecision.Outcome);
        Assert.Contains(unknownDecision.Reasons, static r => r.Code == ActionReasonCodes.UnknownActionType);
        Assert.Empty(await host.ListActionsAsync());
        Assert.Null(await host.GetSlotHolderActionAsync());
        Assert.Equal(0, host.Server.DispatchCount);
    }

    [Fact]
    public async Task Definite_not_executed_failure_marks_failed_and_releases_slot_without_retry()
    {
        using var host = new ActionTestHost();
        host.Server.NextActionBehavior = FakeActionBehavior.RejectWithoutEffect;
        var initial = await host.IngestInitialSnapshotAsync();
        var decision = await host.Decisions.SubmitAsync(FakeActionProposalFactory.CreateBuyItemProposal(initial), new PolicyRef("test", 1), 0);
        var actionId = Assert.NotNull(decision.ActionId);

        await host.Dispatcher.DispatchPendingAsync();

        var action = await host.GetActionAsync(actionId);
        Assert.Equal(ActionStatus.Failed, action!.Status);
        Assert.Equal(ActionStatus.Failed, action.FinalStatus);
        Assert.Equal(1, action.DispatchAttemptCount);
        Assert.Equal(1, host.Server.DispatchCount);
        Assert.Null(await host.GetSlotHolderActionAsync());
        Assert.Empty(await host.ListVerificationsAsync(actionId));
        var receipt = await host.GetReceiptAsync(actionId);
        Assert.Equal(DispatchReceiptKind.NotExecuted, receipt!.Kind);
        var transitions = await host.ListTransitionsAsync(actionId);
        Assert.Equal(ActionStatus.Failed, transitions[^1].To);
        Assert.Equal("fake.rejected-before-effect", transitions[^1].ReasonCode);
        Assert.Equal(0, await host.Dispatcher.DispatchPendingAsync());
        Assert.Equal(1, host.Server.DispatchCount);
    }

    [Fact]
    public async Task Lost_response_is_indeterminate_and_holds_slot_until_polled_evidence_confirms_once()
    {
        using var host = new ActionTestHost();
        host.Server.NextActionBehavior = FakeActionBehavior.LoseResponseAfterApply;
        var initial = await host.IngestInitialSnapshotAsync();
        var decision = await host.Decisions.SubmitAsync(FakeActionProposalFactory.CreateBuyItemProposal(initial), new PolicyRef("test", 1), 0);
        var actionId = Assert.NotNull(decision.ActionId);

        await host.Dispatcher.DispatchPendingAsync();

        var afterDispatch = await host.GetActionAsync(actionId);
        Assert.Equal(ActionStatus.Indeterminate, afterDispatch!.Status);
        Assert.Null(afterDispatch.FinalStatus);
        Assert.Equal(1, afterDispatch.DispatchAttemptCount);
        Assert.Equal(1, host.Server.DispatchCount);
        Assert.Equal(actionId, (await host.GetSlotHolderActionAsync())!.Id);
        var untouched = await host.GetProjectionAsync();
        Assert.Equal(1000, ActionTestHost.ReadField(untouched, Balance));
        Assert.Equal(3, ActionTestHost.ReadField(untouched, Items));
        var blocked = await host.Decisions.SubmitAsync(
            FakeActionProposalFactory.CreateGainExperienceProposal(untouched), new PolicyRef("test", 1), 1);
        Assert.Equal(DecisionGateOutcome.Rejected, blocked.Outcome);
        Assert.Contains(blocked.Reasons, static r => r.Code == ActionReasonCodes.ActionSlotBusy);
        Assert.Equal(0, host.Server.DispatchCount - 1);
        Assert.Equal(1, await host.DrainPolledAsync());

        var confirmed = await host.GetActionAsync(actionId);
        Assert.Equal(ActionStatus.Confirmed, confirmed!.Status);
        Assert.Equal(ActionStatus.Confirmed, confirmed.FinalStatus);
        Assert.Null(await host.GetSlotHolderActionAsync());
        Assert.Equal(1, host.Server.DispatchCount);
        var transitions = await host.ListTransitionsAsync(actionId);
        Assert.Equal(
            [ActionStatus.Validating, ActionStatus.Accepted, ActionStatus.Dispatched, ActionStatus.Indeterminate, ActionStatus.Verifying, ActionStatus.Confirmed],
            transitions.Select(static t => t.To).ToArray());
        var verification = Assert.Single(await host.ListVerificationsAsync(actionId));
        Assert.Equal(VerificationVerdict.Confirmed, verification.Result.Verdict);
        Assert.Equal(CausalityAssessment.ProvenByAuthoritativeLink, verification.Result.Causality);
        var projection = await host.GetProjectionAsync();
        Assert.Equal(990, ActionTestHost.ReadField(projection, Balance));
        Assert.Equal(4, ActionTestHost.ReadField(projection, Items));
        Assert.Equal(0, await host.Dispatcher.DispatchPendingAsync());
        Assert.Equal(1, host.Server.DispatchCount);
    }

    [Fact]
    public async Task Timeout_without_evidence_stays_indeterminate_past_deadline_and_is_never_redispatched()
    {
        using var host = new ActionTestHost(verificationTimeout: TimeSpan.FromMilliseconds(250));
        host.Server.NextActionBehavior = FakeActionBehavior.TimeoutWithoutApplying;
        var initial = await host.IngestInitialSnapshotAsync();
        var decision = await host.Decisions.SubmitAsync(FakeActionProposalFactory.CreateBuyItemProposal(initial), new PolicyRef("test", 1), 0);
        var actionId = Assert.NotNull(decision.ActionId);

        await host.Dispatcher.DispatchPendingAsync();
        var pending = await host.GetActionAsync(actionId);
        Assert.Equal(ActionStatus.Indeterminate, pending!.Status);
        Assert.Equal(1, host.Server.DispatchCount);
        Assert.Empty(host.ReadInboundRows());
        host.Clock.Advance(TimeSpan.FromSeconds(2));
        await host.Coordinator.ProcessDueDeadlinesAsync();
        Assert.Equal(ActionStatus.Indeterminate, (await host.GetActionAsync(actionId))!.Status);
        Assert.Null((await host.GetActionAsync(actionId))!.FinalStatus);

        var snapshotEnvelope = await host.Server.FetchSnapshotAsync();
        await host.Pipeline.IngestAsync(snapshotEnvelope);
        var reconciled = await host.GetActionAsync(actionId);
        Assert.Equal(ActionStatus.Indeterminate, reconciled!.Status);
        Assert.Null(reconciled.FinalStatus);
        Assert.Equal(actionId, (await host.GetSlotHolderActionAsync())!.Id);
        Assert.Equal(1, host.Server.DispatchCount);
        var projection = await host.GetProjectionAsync();
        Assert.Equal(1000, ActionTestHost.ReadField(projection, Balance));
        var blocked = await host.Decisions.SubmitAsync(
            FakeActionProposalFactory.CreateGainExperienceProposal(projection), new PolicyRef("test", 1), 2);
        Assert.Equal(DecisionGateOutcome.Rejected, blocked.Outcome);
        Assert.Contains(blocked.Reasons, static r => r.Code == ActionReasonCodes.ActionSlotBusy);
        Assert.Equal(0, await host.Dispatcher.DispatchPendingAsync());
        Assert.Equal(1, host.Server.DispatchCount);
        Assert.Empty(host.ReadInboundRows());
    }

    [Fact]
    public async Task Timeout_after_apply_becomes_indeterminate_then_later_poll_confirms()
    {
        using var host = new ActionTestHost();
        host.Server.NextActionBehavior = FakeActionBehavior.TimeoutAfterApply;
        var initial = await host.IngestInitialSnapshotAsync();
        var decision = await host.Decisions.SubmitAsync(FakeActionProposalFactory.CreateBuyItemProposal(initial), new PolicyRef("test", 1), 0);
        var actionId = Assert.NotNull(decision.ActionId);
        await host.Dispatcher.DispatchPendingAsync();
        Assert.Equal(ActionStatus.Indeterminate, (await host.GetActionAsync(actionId))!.Status);
        Assert.Equal(1, await host.DrainPolledAsync());
        Assert.Equal(ActionStatus.Confirmed, (await host.GetActionAsync(actionId))!.Status);
        Assert.Equal(1, host.Server.DispatchCount);
        Assert.Null(await host.GetSlotHolderActionAsync());
    }

    [Fact]
    public async Task Authoritative_rejection_after_execution_fails_via_verification_without_state_change()
    {
        using var host = new ActionTestHost();
        host.Server.NextActionBehavior = FakeActionBehavior.ExecuteButReject;
        var initial = await host.IngestInitialSnapshotAsync();
        var decision = await host.Decisions.SubmitAsync(FakeActionProposalFactory.CreateBuyItemProposal(initial), new PolicyRef("test", 1), 0);
        var actionId = Assert.NotNull(decision.ActionId);
        await host.Dispatcher.DispatchPendingAsync();
        var action = await host.GetActionAsync(actionId);
        Assert.Equal(ActionStatus.Failed, action!.Status);
        Assert.Equal(ActionStatus.Failed, action.FinalStatus);
        Assert.Null(await host.GetSlotHolderActionAsync());
        var verification = Assert.Single(await host.ListVerificationsAsync(actionId));
        Assert.Equal(VerificationVerdict.Failed, verification.Result.Verdict);
        Assert.Contains(verification.Result.Proofs, static p => p.Kind == VerificationProofKind.AuthoritativeRejection);
        Assert.Equal(0, await host.DrainPolledAsync());
        Assert.Equal(1, host.Server.DispatchCount);
        var transitions = await host.ListTransitionsAsync(actionId);
        Assert.Equal(ActionStatus.Failed, transitions[^1].To);
        Assert.Equal(ActionStatus.Verifying, transitions[^2].To);
        var projection = await host.GetProjectionAsync();
        Assert.Equal(1000, ActionTestHost.ReadField(projection, Balance));
        Assert.Equal(3, ActionTestHost.ReadField(projection, Items));
    }

    [Fact]
    public async Task Expected_state_without_authoritative_causality_is_never_confirmed_and_slot_stays_held()
    {
        using var host = new ActionTestHost();
        host.Server.NextActionBehavior = FakeActionBehavior.SucceedWithoutCausalProof;
        var initial = await host.IngestInitialSnapshotAsync();
        var decision = await host.Decisions.SubmitAsync(FakeActionProposalFactory.CreateBuyItemProposal(initial), new PolicyRef("test", 1), 0);
        var actionId = Assert.NotNull(decision.ActionId);
        await host.Dispatcher.DispatchPendingAsync();
        Assert.Equal(ActionStatus.AwaitingObservation, (await host.GetActionAsync(actionId))!.Status);
        Assert.Equal(actionId, (await host.GetSlotHolderActionAsync())!.Id);
        Assert.Equal(1, await host.DrainPolledAsync());
        var action = await host.GetActionAsync(actionId);
        Assert.Equal(ActionStatus.Indeterminate, action!.Status);
        Assert.Null(action.FinalStatus);
        Assert.Equal(actionId, (await host.GetSlotHolderActionAsync())!.Id);
        var projection = await host.GetProjectionAsync();
        Assert.Equal(990, ActionTestHost.ReadField(projection, Balance));
        Assert.Equal(4, ActionTestHost.ReadField(projection, Items));
        var verification = Assert.Single(await host.ListVerificationsAsync(actionId));
        Assert.Equal(VerificationVerdict.Indeterminate, verification.Result.Verdict);
        Assert.Equal(EffectObservation.ExpectedStateObserved, verification.Result.ObservedEffects);
        Assert.Equal(CausalityAssessment.Unproven, verification.Result.Causality);
        Assert.Empty(verification.Result.Proofs);
        host.Server.SetField(FakeWorldField.ItemCount, 4);
        Assert.Equal(1, await host.DrainPolledAsync());
        var still = await host.GetActionAsync(actionId);
        Assert.Equal(ActionStatus.Indeterminate, still!.Status);
        Assert.Null(still.FinalStatus);
        Assert.Equal(1, host.Server.DispatchCount);
    }

    [Fact]
    public async Task Awaiting_observation_action_times_out_to_indeterminate_not_failed()
    {
        using var host = new ActionTestHost(verificationTimeout: TimeSpan.FromMilliseconds(250));
        host.Server.NextActionBehavior = FakeActionBehavior.SucceedWithoutCausalProof;
        var initial = await host.IngestInitialSnapshotAsync();
        var decision = await host.Decisions.SubmitAsync(FakeActionProposalFactory.CreateBuyItemProposal(initial), new PolicyRef("test", 1), 0);
        var actionId = Assert.NotNull(decision.ActionId);
        await host.Dispatcher.DispatchPendingAsync();
        Assert.Equal(ActionStatus.AwaitingObservation, (await host.GetActionAsync(actionId))!.Status);
        var dueBefore = await host.Coordinator.ProcessDueDeadlinesAsync();
        Assert.Equal(0, dueBefore);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        var due = await host.Coordinator.ProcessDueDeadlinesAsync();
        Assert.Equal(1, due);
        var timedOut = await host.GetActionAsync(actionId);
        Assert.Equal(ActionStatus.Indeterminate, timedOut!.Status);
        Assert.Null(timedOut.FinalStatus);
        Assert.Equal(actionId, (await host.GetSlotHolderActionAsync())!.Id);
        Assert.Equal(1, host.Server.DispatchCount);
        var late = Assert.Single(await host.ListVerificationsAsync(actionId));
        Assert.Equal(VerificationVerdict.Indeterminate, late.Result.Verdict);
        Assert.NotEmpty(late.Result.Reasons);
        Assert.Equal(1, await host.DrainPolledAsync());
        Assert.Equal(ActionStatus.Indeterminate, (await host.GetActionAsync(actionId))!.Status);
    }

    [Fact]
    public async Task Concurrent_proposals_admit_exactly_one_action_and_reject_the_rest_as_slot_busy()
    {
        using var host = new ActionTestHost();
        var initial = await host.IngestInitialSnapshotAsync();
        var proposal = FakeActionProposalFactory.CreateBuyItemProposal(initial);
        var tasks = Enumerable.Range(0, 8)
            .Select(seed => Task.Run(async () => await host.Decisions.SubmitAsync(proposal, new PolicyRef("race", 1), seed)))
            .ToArray();
        var decisions = await Task.WhenAll(tasks);
        var admitted = decisions.Where(static d => d.Outcome == DecisionGateOutcome.AcceptedForAction).ToArray();
        var rejected = decisions.Where(static d => d.Outcome == DecisionGateOutcome.Rejected).ToArray();
        Assert.Single(admitted);
        Assert.Equal(7, rejected.Length);
        Assert.All(rejected, static d => Assert.Contains(d.Reasons, static r => r.Code == ActionReasonCodes.ActionSlotBusy));
        var onlyAction = Assert.Single(await host.ListActionsAsync());
        Assert.Equal(admitted[0].ActionId, onlyAction.Id);
        Assert.Equal(ActionStatus.Dispatched, onlyAction.Status);
        Assert.Equal(onlyAction.Id, (await host.GetSlotHolderActionAsync())!.Id);
        foreach (var decision in decisions)
        {
            Assert.NotNull(await host.GetDecisionAsync(decision.Id));
        }
    }

    [Fact]
    public async Task Consumed_inbound_observation_is_idempotent_and_returns_original_observation()
    {
        using var host = new ActionTestHost();
        var initial = await host.IngestInitialSnapshotAsync();
        var decision = await host.Decisions.SubmitAsync(FakeActionProposalFactory.CreateBuyItemProposal(initial), new PolicyRef("test", 1), 0);
        var actionId = Assert.NotNull(decision.ActionId);
        await host.Dispatcher.DispatchPendingAsync();
        var row = Assert.Single(host.ReadInboundRows());
        Assert.NotNull(row.ConsumedObservationId);
        var confirmed = await host.GetActionAsync(actionId);
        Assert.Equal(ActionStatus.Confirmed, confirmed!.Status);
        var before = await host.GetProjectionAsync();
        var original = await host.UnitOfWork.ReadAsync((c, t) => c.Observations.GetAsync(row.ConsumedObservationId!.Value, t));

        var replayed = await host.Pipeline.IngestInboundAsync(row.Id);
        var replayedAgain = await host.Pipeline.IngestInboundAsync(row.Id);

        Assert.Equal(row.ConsumedObservationId.Value, replayed.Observation.Id);
        Assert.Equal(original!.IngestSequence, replayed.Observation.IngestSequence);
        Assert.Equal(replayed.Observation.Id, replayedAgain.Observation.Id);
        Assert.Equal(before.Revision, (await host.GetProjectionAsync()).Revision);
        Assert.Equal(2, await host.UnitOfWork.ReadAsync(static async (c, t) => (await c.Observations.ListAsync(0, 100, t)).Count));
        Assert.Equal(ActionStatus.Confirmed, (await host.GetActionAsync(actionId))!.Status);
        var verification = Assert.Single(await host.ListVerificationsAsync(actionId));
        Assert.Equal(VerificationVerdict.Confirmed, verification.Result.Verdict);
        Assert.Equal(1, host.Server.DispatchCount);
    }

    [Fact]
    public async Task Gain_experience_only_changes_level_and_confirms()
    {
        using var host = new ActionTestHost();
        var initial = await host.IngestInitialSnapshotAsync();
        var decision = await host.Decisions.SubmitAsync(
            FakeActionProposalFactory.CreateGainExperienceProposal(initial, amount: 2), new PolicyRef("test", 1), 0);
        var actionId = Assert.NotNull(decision.ActionId);
        await host.Dispatcher.DispatchPendingAsync();
        var projection = await host.GetProjectionAsync();
        Assert.Equal(1000, ActionTestHost.ReadField(projection, Balance));
        Assert.Equal(3, ActionTestHost.ReadField(projection, Items));
        Assert.Equal(3, ActionTestHost.ReadField(projection, Level));
        var action = await host.GetActionAsync(actionId);
        Assert.Equal(ActionStatus.Confirmed, action!.Status);
        Assert.Equal("P:1", projection.RemotePosition!.Token);
        var verification = Assert.Single(await host.ListVerificationsAsync(actionId));
        Assert.Equal(EffectObservation.ExpectedStateObserved, verification.Result.ObservedEffects);
        Assert.Empty(verification.Result.UnexpectedPaths);
    }


    [Fact]
    public async Task Throwing_precondition_rolls_back_the_entire_admission()
    {
        using var host = new ActionTestHost(preconditionEvaluators: [new ThrowingPreconditionEvaluator()]);
        var initial = await host.IngestInitialSnapshotAsync();
        var beforeAudit = await host.AuditAsync();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await host.Decisions.SubmitAsync(FakeActionProposalFactory.CreateBuyItemProposal(initial, 1), new PolicyRef("test", 1), 0));
        Assert.Equal("evaluator exploded", error.Message);
        Assert.Null(await host.GetSlotHolderAsync());
        Assert.Empty(await host.ActionsAsync());
        Assert.Equal(0, await host.QueryScalarLongAsync("SELECT COUNT(*) FROM decisions"));
        Assert.Equal(0, await host.QueryScalarLongAsync("SELECT COUNT(*) FROM action_transitions"));
        Assert.Equal(0, await host.QueryScalarLongAsync("SELECT COUNT(*) FROM inbound_observations"));
        Assert.Equal(beforeAudit.Count, (await host.AuditAsync()).Count);
        Assert.Equal(0, host.Server.DispatchCount);
    }

    [Fact]
    public async Task Missing_precondition_evaluator_rejects_action_without_dispatch()
    {
        using var host = new ActionTestHost(preconditionEvaluators: []);
        var initial = await host.IngestInitialSnapshotAsync();
        var decision = await host.Decisions.SubmitAsync(FakeActionProposalFactory.CreateBuyItemProposal(initial, 1), new PolicyRef("test", 1), 0);
        Assert.Equal(DecisionGateOutcome.AcceptedForAction, decision.Outcome);
        var actionId = Assert.NotNull(decision.ActionId);
        var action = await host.GetActionAsync(actionId);
        Assert.Equal(ActionStatus.Rejected, action!.Status);
        Assert.Equal(ActionStatus.Rejected, action.FinalStatus);
        Assert.Equal(0, action.DispatchAttemptCount);
        Assert.Null(await host.GetSlotHolderAsync());
        Assert.Equal(0, await host.Dispatcher.DispatchPendingAsync());
        Assert.Equal(0, host.Server.DispatchCount);
        var transitions = await host.ListTransitionsAsync(actionId);
        Assert.Equal(["Proposed>Validating", "Validating>Rejected"], transitions.Select(static t => $"{t.From}>{t.To}").ToArray());
    }

    [Fact]
    public async Task Concurrent_proposals_admit_only_one_action()
    {
        using var host = new ActionTestHost();
        var initial = await host.IngestInitialSnapshotAsync();
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
            await host.Decisions.SubmitAsync(FakeActionProposalFactory.CreateBuyItemProposal(initial, 1), new PolicyRef("concurrent", 1), 0))));
        var accepted = results.Where(static d => d.Outcome == DecisionGateOutcome.AcceptedForAction).ToArray();
        var admitted = Assert.Single(accepted);
        Assert.NotNull(admitted.ActionId);
        Assert.Equal(7, results.Count(static d => d.Outcome == DecisionGateOutcome.Rejected));
        Assert.All(results.Where(static d => d.Outcome == DecisionGateOutcome.Rejected),
            static d => Assert.Contains(d.Reasons, static r => r.Code == ActionReasonCodes.ActionSlotBusy));
        Assert.Single(await host.ActionsAsync());
        Assert.Equal(admitted.ActionId, await host.GetSlotHolderAsync());
        Assert.Equal(8, await host.QueryScalarLongAsync("SELECT COUNT(*) FROM decisions"));
        Assert.Equal(1, await host.QueryScalarLongAsync("SELECT COUNT(*) FROM actions"));
        Assert.Equal(1, await host.QueryScalarLongAsync("SELECT COUNT(*) FROM action_slot WHERE holder_action_id IS NOT NULL"));
    }

    [Fact]
    public async Task Valid_but_now_impossible_proposal_is_rejected_and_never_dispatched()
    {
        using var host = new ActionTestHost(initial: new FakeWorldState(AccountBalance: 5, ItemCount: 0, PlayerLevel: 1));
        var initial = await host.IngestInitialSnapshotAsync();
        var decision = await host.Decisions.SubmitAsync(FakeActionProposalFactory.CreateBuyItemProposal(initial, 1), new PolicyRef("test", 1), 0);
        Assert.Equal(DecisionGateOutcome.AcceptedForAction, decision.Outcome);
        var action = await host.GetActionAsync(Assert.NotNull(decision.ActionId));
        Assert.Equal(ActionStatus.Rejected, action!.Status);
        Assert.Equal(ActionStatus.Rejected, action.FinalStatus);
        Assert.Equal(0, action.DispatchAttemptCount);
        Assert.Null(action.DispatchIntent);
        Assert.Null(await host.GetSlotHolderAsync());
        Assert.Equal(0, await host.Dispatcher.DispatchPendingAsync());
        Assert.Equal(0, host.Server.DispatchCount);
    }

    [Fact]
    public async Task Audit_chain_and_consumed_inbox_rows_tell_the_whole_story()
    {
        using var host = new ActionTestHost();
        var initial = await host.IngestInitialSnapshotAsync();
        var decision = await host.Decisions.SubmitAsync(FakeActionProposalFactory.CreateBuyItemProposal(initial, 1), new PolicyRef("test", 1), 0);
        var actionId = Assert.NotNull(decision.ActionId);
        await host.Dispatcher.DispatchPendingAsync();
        var action = await host.GetActionAsync(actionId);
        Assert.Equal(ActionStatus.Confirmed, action!.Status);
        var auditTypes = (await host.AuditAsync()).Select(static a => a.EventType).ToArray();
        Assert.Contains(AuditEventTypes.DecisionRecorded, auditTypes);
        Assert.Contains(AuditEventTypes.ActionTransitioned, auditTypes);
        Assert.Contains(AuditEventTypes.DispatchReceiptRecorded, auditTypes);
        Assert.Contains(AuditEventTypes.VerificationRecorded, auditTypes);
        var inbound = host.ReadInboundRows();
        var row = Assert.Single(inbound);
        Assert.NotNull(row.ConsumedObservationId);
        Assert.Contains(row.ConsumedObservationId!.Value, action.VerificationObservationIds);
        var response = await host.UnitOfWork.ReadAsync(async (c, ct) => await c.Observations.GetAsync(row.ConsumedObservationId.Value, ct));
        Assert.NotNull(response);
        Assert.Equal(actionId, response!.ActionId);
        Assert.Equal(DispatchReceiptKind.Accepted, (await host.GetReceiptAsync(actionId))!.Kind);
        var verification = Assert.Single(await host.ListVerificationsAsync(actionId));
        Assert.Equal(EffectObservation.ExpectedStateObserved, verification.Result.ObservedEffects);
        Assert.Equal(CausalityAssessment.ProvenByAuthoritativeLink, verification.Result.Causality);
        Assert.Contains(verification.Result.Proofs, static p => p.Kind == VerificationProofKind.AuthoritativeSuccess);
    }

    [Fact]
    public async Task Consuming_a_persisted_inbound_observation_twice_is_idempotent()
    {
        using var host = new ActionTestHost();
        var initial = await host.IngestInitialSnapshotAsync();
        var decision = await host.Decisions.SubmitAsync(FakeActionProposalFactory.CreateBuyItemProposal(initial, 1), new PolicyRef("test", 1), 0);
        var actionId = Assert.NotNull(decision.ActionId);
        await host.Dispatcher.DispatchPendingAsync();
        var row = Assert.Single(host.ReadInboundRows());
        var observationsBefore = await host.QueryScalarLongAsync("SELECT COUNT(*) FROM observations");
        var transitionsBefore = await host.QueryScalarLongAsync("SELECT COUNT(*) FROM action_transitions");
        var first = await host.Pipeline.IngestInboundAsync(row.Id);
        var second = await host.Pipeline.IngestInboundAsync(row.Id);
        Assert.Equal(first.Observation.Id, second.Observation.Id);
        Assert.Equal(row.ConsumedObservationId, second.Observation.Id);
        Assert.Equal(observationsBefore, await host.QueryScalarLongAsync("SELECT COUNT(*) FROM observations"));
        Assert.Equal(transitionsBefore, await host.QueryScalarLongAsync("SELECT COUNT(*) FROM action_transitions"));
        Assert.Equal(1, host.Server.DispatchCount);
        Assert.Equal(ActionStatus.Confirmed, (await host.GetActionAsync(actionId))!.Status);
        await host.Dispatcher.DispatchPendingAsync();
        Assert.Equal(1, host.Server.DispatchCount);
    }

    [Fact]
    public async Task Lost_response_can_be_reconciled_by_a_later_poll_without_resending()
    {
        using var host = new ActionTestHost();
        host.Server.NextActionBehavior = FakeActionBehavior.LoseResponseAfterApply;
        var initial = await host.IngestInitialSnapshotAsync();
        var decision = await host.Decisions.SubmitAsync(FakeActionProposalFactory.CreateBuyItemProposal(initial, 1), new PolicyRef("test", 1), 0);
        var actionId = Assert.NotNull(decision.ActionId);
        await host.Dispatcher.DispatchPendingAsync();
        var waiting = await host.GetActionAsync(actionId);
        Assert.Equal(ActionStatus.Indeterminate, waiting!.Status);
        Assert.Null(waiting.FinalStatus);
        Assert.Equal(actionId, await host.GetSlotHolderAsync());
        Assert.Equal(3, ActionTestHost.ReadField(await host.GetProjectionAsync(), Items));
        Assert.Equal(1, host.Server.DispatchCount);
        Assert.Empty(host.ReadInboundRows());
        var second = await host.Decisions.SubmitAsync(FakeActionProposalFactory.CreateGainExperienceProposal(initial, 1), new PolicyRef("test", 1), 0);
        Assert.Equal(DecisionGateOutcome.Rejected, second.Outcome);
        Assert.Contains(second.Reasons, static r => r.Code == ActionReasonCodes.ActionSlotBusy);
        Assert.True(await host.DrainPolledAsync() > 0);
        var confirmed = await host.GetActionAsync(actionId);
        Assert.Equal(ActionStatus.Confirmed, confirmed!.Status);
        Assert.Equal(actionId, confirmed.Id);
        Assert.Equal(1, confirmed.DispatchAttemptCount);
        Assert.Equal(64, confirmed.DispatchIntent!.RequestSha256.Length);
        Assert.Equal(4, ActionTestHost.ReadField(await host.GetProjectionAsync(), Items));
        Assert.Equal(1, host.Server.DispatchCount);
        Assert.Null(await host.GetSlotHolderAsync());
        var kinds = (await host.ListTransitionsAsync(actionId)).ToArray();
        Assert.Equal(["Proposed>Validating", "Validating>Accepted", "Accepted>Dispatched", "Dispatched>Indeterminate", "Indeterminate>Verifying", "Verifying>Confirmed"], kinds.Select(static t => $"{t.From}>{t.To}").ToArray());
        var verification = Assert.Single(await host.ListVerificationsAsync(actionId));
        Assert.Equal(CausalityAssessment.ProvenByAuthoritativeLink, verification.Result.Causality);
    }

    [Fact]
    public async Task Timeout_without_evidence_stays_indeterminate_after_deadline_and_is_never_retried()
    {
        using var host = new ActionTestHost();
        host.Server.NextActionBehavior = FakeActionBehavior.TimeoutWithoutApplying;
        var initial = await host.IngestInitialSnapshotAsync();
        var decision = await host.Decisions.SubmitAsync(FakeActionProposalFactory.CreateBuyItemProposal(initial, 1), new PolicyRef("test", 1), 0);
        var actionId = Assert.NotNull(decision.ActionId);
        await host.Dispatcher.DispatchPendingAsync();
        var waiting = await host.GetActionAsync(actionId);
        Assert.Equal(ActionStatus.Indeterminate, waiting!.Status);
        Assert.Null(waiting.FinalStatus);
        Assert.Equal(1, waiting.DispatchAttemptCount);
        host.Clock.Advance(TimeSpan.FromSeconds(60));
        Assert.Equal(0, await host.Coordinator.ProcessDueDeadlinesAsync());
        Assert.Equal(ActionStatus.Indeterminate, (await host.GetActionAsync(actionId))!.Status);
        Assert.Empty(await host.ListVerificationsAsync(actionId));
        await host.Dispatcher.DispatchPendingAsync();
        await host.Coordinator.ProcessDueDeadlinesAsync();
        Assert.Equal(1, host.Server.DispatchCount);
        Assert.Equal(ActionStatus.Indeterminate, (await host.GetActionAsync(actionId))!.Status);
        var blocked = await host.Decisions.SubmitAsync(FakeActionProposalFactory.CreateGainExperienceProposal(initial, 1), new PolicyRef("test", 1), 0);
        Assert.Equal(DecisionGateOutcome.Rejected, blocked.Outcome);
        Assert.Contains(blocked.Reasons, static r => r.Code == ActionReasonCodes.ActionSlotBusy);
        Assert.Equal(1000, ActionTestHost.ReadField(await host.GetProjectionAsync(), Balance));
        Assert.Equal(3, waiting.Baseline.GameState.Root.Fields.Count);
    }

    [Fact]
    public async Task Authority_without_observed_state_stays_awaiting_until_state_arrives()
    {
        using var host = new ActionTestHost();
        host.Server.NextActionBehavior = FakeActionBehavior.EventOnlyThenState;
        var initial = await host.IngestInitialSnapshotAsync();
        var decision = await host.Decisions.SubmitAsync(FakeActionProposalFactory.CreateBuyItemProposal(initial, 1), new PolicyRef("test", 1), 0);
        var actionId = Assert.NotNull(decision.ActionId);
        await host.Dispatcher.DispatchPendingAsync();
        var waiting = await host.GetActionAsync(actionId);
        Assert.Equal(ActionStatus.AwaitingObservation, waiting!.Status);
        Assert.Equal(actionId, await host.GetSlotHolderAsync());
        var verification = Assert.Single(await host.ListVerificationsAsync(actionId));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, verification.Result.Verdict);
        Assert.Equal(EffectObservation.NotObserved, verification.Result.ObservedEffects);
        Assert.True(await host.DrainPolledAsync() > 0);
        Assert.Equal(ActionStatus.Confirmed, (await host.GetActionAsync(actionId))!.Status);
        Assert.Equal(1, host.Server.DispatchCount);
        Assert.Null(await host.GetSlotHolderAsync());
    }

    [Fact]
    public async Task Network_timeout_after_apply_is_confirmed_by_polled_operation_log()
    {
        using var host = new ActionTestHost();
        host.Server.NextActionBehavior = FakeActionBehavior.TimeoutAfterApply;
        var initial = await host.IngestInitialSnapshotAsync();
        var decision = await host.Decisions.SubmitAsync(FakeActionProposalFactory.CreateBuyItemProposal(initial, 2), new PolicyRef("test", 1), 0);
        var actionId = Assert.NotNull(decision.ActionId);
        await host.Dispatcher.DispatchPendingAsync();
        Assert.Equal(ActionStatus.Indeterminate, (await host.GetActionAsync(actionId))!.Status);
        Assert.True(await host.DrainPolledAsync() > 0);
        var action = await host.GetActionAsync(actionId);
        Assert.Equal(ActionStatus.Confirmed, action!.Status);
        Assert.Equal(1, host.Server.DispatchCount);
        var projection = await host.GetProjectionAsync();
        Assert.Equal(980, ActionTestHost.ReadField(projection, Balance));
        Assert.Equal(5, ActionTestHost.ReadField(projection, Items));
    }

    private sealed class ThrowingPreconditionEvaluator : IPreconditionEvaluator
    {
        public DomainContractRef Contract => FakeActionContracts.BalanceAtLeastRef;

        public PreconditionEvaluation Evaluate(DomainObject arguments, StateProjection projection) =>
            throw new InvalidOperationException("evaluator exploded");
    }
}
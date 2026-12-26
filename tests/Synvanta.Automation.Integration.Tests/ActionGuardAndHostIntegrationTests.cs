using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Audit;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using Synvanta.Automation.FakeAdapter;
using Synvanta.Automation.Host;
using Synvanta.Automation.Simulation;
using Synvanta.Automation.TestSupport;
using Xunit;

namespace Synvanta.Automation.Integration.Tests;

public sealed class ActionGuardAndHostIntegrationTests
{
    private const string Balance = FakeWorldNames.AccountBalance;
    private const string Items = FakeWorldNames.ItemCount;
    private const string Level = FakeWorldNames.PlayerLevel;

    [Fact]
    public async Task Coordinator_downgrades_inconsistent_confirm_claim_to_indeterminate()
    {
        using var host = new ActionTestHost(verifier: new InconsistentConfirmVerifier());
        var initial = await host.IngestInitialSnapshotAsync();
        host.Server.NextActionBehavior = FakeActionBehavior.SucceedWithoutCausalProof;
        var decision = await host.Decisions.SubmitAsync(
            FakeActionProposalFactory.CreateBuyItemProposal(initial, quantity: 1),
            new PolicyRef("test", 1),
            deterministicSeed: 0);
        var actionId = Assert.NotNull(decision.ActionId);
        await host.Dispatcher.DispatchPendingAsync();
        var awaiting = await host.GetActionAsync(actionId);
        Assert.Equal(ActionStatus.AwaitingObservation, awaiting?.Status);

        await host.DrainPolledAsync();

        var guarded = await host.GetActionAsync(actionId);
        Assert.Equal(ActionStatus.Indeterminate, guarded?.Status);
        Assert.Null(guarded?.FinalStatus);
        Assert.Equal(actionId, await host.GetSlotHolderAsync());
        var verification = Assert.Single(await host.ListVerificationsAsync(actionId));
        Assert.Equal(VerificationVerdict.Indeterminate, verification.Result.Verdict);
        Assert.Contains(verification.Result.Reasons, static reason => reason.Code == ActionReasonCodes.VerificationContractViolation);
        Assert.Equal(990, ActionTestHost.ReadField(await host.GetProjectionAsync(), Balance));
        Assert.Equal(4, ActionTestHost.ReadField(await host.GetProjectionAsync(), Items));
    }

    [Fact]
    public async Task Host_fake_strategy_completes_four_serial_actions_and_reaches_goal()
    {
        using var database = new TemporaryDatabase();
        using var host = HostApplication.Build(
        [
            "--instance-name", "phase3-e2e",
            "--poll-interval", "00:00:00.100",
            "--action-interval", "00:00:00.100",
            "--strategy-interval", "00:00:00.100",
            "--health-interval", "00:00:05",
            "--database", database.Path,
        ]);
        var unitOfWork = host.Services.GetRequiredService<IUnitOfWork>();
        await host.StartAsync();
        try
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
            StateProjection? final = null;
            while (DateTime.UtcNow < deadline)
            {
                final = await unitOfWork.ReadAsync(static (context, token) => context.States.GetCurrentAsync(token));
                var holder = await unitOfWork.ReadAsync(static (context, token) => context.Actions.GetSlotHolderAsync(token));
                if (final?.GameState is not null
                    && holder is null
                    && ActionTestHost.ReadField(final, Balance) == 980
                    && ActionTestHost.ReadField(final, Items) == 5
                    && ActionTestHost.ReadField(final, Level) == 3)
                {
                    break;
                }

                await Task.Delay(50);
            }

            Assert.NotNull(final);
            Assert.Equal(ConsistencyStatus.Consistent, final.Consistency);
            Assert.Equal(980, ActionTestHost.ReadField(final, Balance));
            Assert.Equal(5, ActionTestHost.ReadField(final, Items));
            Assert.Equal(3, ActionTestHost.ReadField(final, Level));
            var actions = await unitOfWork.ReadAsync(static (context, token) => context.Actions.ListAsync(token));
            Assert.Equal(4, actions.Count);
            Assert.Equal(2, actions.Count(action => action.ActionType.Value == FakeActionContracts.BuyItemAction));
            Assert.Equal(2, actions.Count(action => action.ActionType.Value == FakeActionContracts.GainExperienceAction));
            Assert.All(actions, static action =>
            {
                Assert.Equal(ActionStatus.Confirmed, action.Status);
                Assert.Equal(ActionStatus.Confirmed, action.FinalStatus);
                Assert.Equal(1, action.DispatchAttemptCount);
                Assert.NotNull(action.DispatchTime);
                Assert.NotNull(action.VerificationDeadline);
            });
            Assert.Null(await unitOfWork.ReadAsync(static (context, token) => context.Actions.GetSlotHolderAsync(token)));
            var audits = await unitOfWork.ReadAsync(static (context, token) => context.Audit.ReadAsync(0, 2000, token));
            Assert.Equal(4, audits.Count(audit => audit.EventType == AuditEventTypes.VerificationRecorded));
            Assert.Equal(4, audits.Count(audit => audit.EventType == AuditEventTypes.DispatchReceiptRecorded));
            Assert.Equal(4, audits.Count(audit => audit.EventType == AuditEventTypes.DecisionRecorded));
            Assert.Equal(8, audits.Count(audit => audit.EventType == AuditEventTypes.ActionTransitioned && TransitionTo(audit) is ActionStatus.Verifying or ActionStatus.Confirmed));
            foreach (var action in actions)
            {
                var verifications = await unitOfWork.ReadAsync((context, token) => context.Actions.ListVerificationsAsync(action.Id, token));
                var confirmed = Assert.Single(verifications);
                Assert.Equal(VerificationVerdict.Confirmed, confirmed.Result.Verdict);
                Assert.Equal(EffectObservation.ExpectedStateObserved, confirmed.Result.ObservedEffects);
                Assert.Equal(CausalityAssessment.ProvenByAuthoritativeLink, confirmed.Result.Causality);
            }
        }
        finally
        {
            await host.StopAsync(TimeSpan.FromSeconds(10));
        }
    }

    private static ActionStatus? TransitionTo(AuditEvent audit)
    {
        foreach (var field in audit.Payload.Values.Fields)
        {
            if (field.Name == "to" && field.Value is TextValue text && Enum.TryParse<ActionStatus>(text.Value, out var status))
            {
                return status;
            }
        }

        return null;
    }

    private sealed class InconsistentConfirmVerifier : IActionVerifier
    {
        private readonly FakeGameVerifier _inner = new();

        public PolicyRef Policy { get; } = new("test.inconsistent-confirm", 1);

        public IReadOnlyList<StatePath> DeclareAffectedPaths(ActionRecord action) => _inner.DeclareAffectedPaths(action);

        public bool IsRelevant(
            ActionRecord action,
            Synvanta.Automation.Contracts.Observation.Observation observation,
            StateProjection current) => _inner.IsRelevant(action, observation, current);

        public VerificationResult Evaluate(VerificationContext context) =>
            new(
                VerificationVerdict.Confirmed,
                EffectObservation.NotObserved,
                CausalityAssessment.Unproven,
                [new DecisionReason("ClaimedWithoutEvidence", "The verifier claims confirmation without meeting the hard guards.")],
                [],
                [],
                []);
    }
}
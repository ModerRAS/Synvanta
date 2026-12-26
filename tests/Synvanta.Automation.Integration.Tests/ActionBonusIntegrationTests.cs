using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Verification;
using Synvanta.Automation.FakeAdapter;
using Synvanta.Automation.Simulation;
using Xunit;

namespace Synvanta.Automation.Integration.Tests;

public sealed class ActionBonusIntegrationTests
{
    [Fact]
    public async Task Explained_bonus_is_confirmed_and_recorded_as_deviation()
    {
        using var host = new ActionTestHost();
        var initial = await host.IngestInitialSnapshotAsync() ?? throw new InvalidOperationException("Initial snapshot failed.");
        host.Server.NextActionBehavior = FakeActionBehavior.SucceedWithBonus;

        var decision = await host.Decisions.SubmitAsync(
            FakeActionProposalFactory.CreateBuyItemProposal(initial, 1),
            new PolicyRef("bonus-test", 1),
            0);
        var actionId = decision.ActionId ?? throw new InvalidOperationException("Action was not admitted.");
        await host.Dispatcher.DispatchPendingAsync();

        var action = await host.GetActionAsync(actionId) ?? throw new InvalidOperationException("Action disappeared after confirmation.");
        Assert.Equal(ActionStatus.Confirmed, action.Status);
        Assert.Equal(ActionStatus.Confirmed, action.FinalStatus);
        Assert.Null(await host.GetSlotHolderAsync());
        Assert.Equal(1, action.DispatchAttemptCount);
        Assert.Equal(1, host.Server.DispatchCount);
        Assert.Equal(1000, ActionTestHost.ReadField(initial, FakeWorldNames.AccountBalance));
        var projection = await host.GetProjectionAsync();
        Assert.Equal(990, ActionTestHost.ReadField(projection, FakeWorldNames.AccountBalance));
        Assert.Equal(6, ActionTestHost.ReadField(projection, FakeWorldNames.ItemCount));
        Assert.Equal(1, ActionTestHost.ReadField(projection, FakeWorldNames.PlayerLevel));

        var verification = Assert.Single(await host.ListVerificationsAsync(actionId));
        Assert.Equal(VerificationVerdict.Confirmed, verification.Result.Verdict);
        Assert.Equal(EffectObservation.ExpectedStateObserved, verification.Result.ObservedEffects);
        Assert.Equal(CausalityAssessment.ProvenByAuthoritativeLink, verification.Result.Causality);
        var deviation = Assert.Single(verification.Result.ExplainedDeviations);
        Assert.Equal(ActionReasonCodes.ExplainedDeviation, deviation.ReasonCode);
        Assert.Contains(verification.Result.Reasons, static reason => reason.Code == ActionReasonCodes.ExplainedDeviation);
        Assert.Equal(1, await host.QueryScalarLongAsync("SELECT COUNT(*) FROM audit_events WHERE event_type = 'VerificationRecorded'"));
    }
}
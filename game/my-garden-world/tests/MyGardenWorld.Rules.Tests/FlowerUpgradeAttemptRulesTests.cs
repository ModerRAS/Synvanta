using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerUpgradeAttemptRulesTests
{
    private static readonly FlowerUpgradeCostRow Cost = new(23001, 1, 80, 22001, 1);
    private static FlowerUpgradeAttempt Pending() => Assert.IsType<FlowerUpgradeAttempt>(FlowerUpgradeAttemptRules.Create(7, 23001, 1, Cost).State);
    private static FlowerUpgradeEvidence Confirmed() => FlowerUpgradeEvidenceEvaluator.Evaluate(1, 2, null, null, null, null, Cost);

    [Fact]
    public void Create_requires_consistent_positive_attempt_flower_level_and_cost()
    {
        var created = FlowerUpgradeAttemptRules.Create(7, 23001, 1, Cost);
        Assert.True(created.Accepted); Assert.Equal("flower-upgrade-attempt-pending-created", created.Reason);
        var state = created.State!; Assert.Equal(7, state.AttemptId); Assert.Equal(23001, state.FlowerId); Assert.Equal(1, state.FromLevel); Assert.Equal(FlowerUpgradeAttemptPhase.Pending, state.Phase); Assert.Null(state.DispatchedAtUnixMs); Assert.Same(Cost, state.Cost);
        foreach (var bad in new[] { (0L, 23001L, 1, Cost), (7, 0, 1, Cost), (7, 23001, 0, Cost), (7, 23001, 2, Cost), (7, 23002, 1, Cost), (7, 23001, 1, null) })
        {
            var result = FlowerUpgradeAttemptRules.Create(bad.Item1, bad.Item2, bad.Item3, bad.Item4);
            Assert.False(result.Accepted); Assert.Equal("flower-upgrade-attempt-invalid", result.Reason); Assert.Null(result.State);
        }
    }

    [Fact]
    public void Pending_dispatches_once_only_and_uncertain_or_terminal_attempts_can_never_dispatch_again()
    {
        var pending = Pending();
        var zero = FlowerUpgradeAttemptRules.MarkDispatched(pending, 0); Assert.False(zero.Accepted); Assert.Same(pending, zero.State); Assert.Equal(FlowerUpgradeAttemptPhase.Pending, zero.State!.Phase);
        var sent = FlowerUpgradeAttemptRules.MarkDispatched(pending, 100); Assert.True(sent.Accepted); Assert.Equal(FlowerUpgradeAttemptPhase.Dispatched, sent.State!.Phase); Assert.Equal(100, sent.State.DispatchedAtUnixMs);
        Assert.Equal(FlowerUpgradeAttemptPhase.Pending, pending.Phase);
        var again = FlowerUpgradeAttemptRules.MarkDispatched(sent.State, 200); Assert.False(again.Accepted); Assert.Equal("flower-upgrade-attempt-dispatch-not-allowed", again.Reason); Assert.Same(sent.State, again.State); Assert.Equal(100, again.State!.DispatchedAtUnixMs);
        var uncertain = FlowerUpgradeAttemptRules.MarkOutcomeUnknown(sent.State); Assert.True(uncertain.Accepted); Assert.Equal(FlowerUpgradeAttemptPhase.Uncertain, uncertain.State!.Phase);
        Assert.False(FlowerUpgradeAttemptRules.MarkDispatched(uncertain.State, 300).Accepted); Assert.False(FlowerUpgradeAttemptRules.MarkOutcomeUnknown(uncertain.State).Accepted);
        var confirmed = FlowerUpgradeAttemptRules.Observe(sent.State, Confirmed()); Assert.True(confirmed.Accepted);
        Assert.False(FlowerUpgradeAttemptRules.MarkDispatched(confirmed.State, 400).Accepted);
        Assert.False(FlowerUpgradeAttemptRules.MarkOutcomeUnknown(confirmed.State).Accepted);
        Assert.False(FlowerUpgradeAttemptRules.MarkDispatched(FlowerUpgradeAttemptRules.RecordBusinessRejection(sent.State).State, 500).Accepted);
    }

    [Fact]
    public void Only_explicit_confirmed_level_increase_evidence_confirms_and_unconfirmed_observation_preserves_inflight_phase()
    {
        var pending = Pending(); Assert.False(FlowerUpgradeAttemptRules.Observe(pending, Confirmed()).Accepted);
        var sent = FlowerUpgradeAttemptRules.MarkDispatched(pending, 100).State!;
        var uncertain = FlowerUpgradeAttemptRules.MarkOutcomeUnknown(sent).State!;
        var deductionOnly = FlowerUpgradeEvidenceEvaluator.Evaluate(1, 1, 100, 20, 3, 2, Cost);
        Assert.Equal(FlowerUpgradeEvidenceKind.DeductionsWithoutLevelIncrease, deductionOnly.Kind);
        var waitingSent = FlowerUpgradeAttemptRules.Observe(sent, deductionOnly); Assert.True(waitingSent.Accepted); Assert.Same(sent, waitingSent.State);
        var waitingUnknown = FlowerUpgradeAttemptRules.Observe(uncertain, deductionOnly); Assert.True(waitingUnknown.Accepted); Assert.Same(uncertain, waitingUnknown.State);
        var forged = new FlowerUpgradeEvidence(true, FlowerUpgradeEvidenceKind.NotObserved, "forged", 1, null, null, false, false);
        Assert.Same(uncertain, FlowerUpgradeAttemptRules.Observe(uncertain, forged).State);
        var done = FlowerUpgradeAttemptRules.Observe(uncertain, Confirmed()); Assert.True(done.Accepted); Assert.Equal("flower-upgrade-attempt-confirmed-by-level-increase", done.Reason); Assert.Equal(FlowerUpgradeAttemptPhase.Confirmed, done.State!.Phase);
        Assert.False(FlowerUpgradeAttemptRules.Observe(done.State, Confirmed()).Accepted);
        var confirmedFromSent = FlowerUpgradeAttemptRules.Observe(sent, Confirmed()); Assert.Equal(FlowerUpgradeAttemptPhase.Confirmed, confirmedFromSent.State!.Phase);
    }

    [Fact]
    public void Business_rejection_is_terminal_and_only_allowed_from_explicitly_dispatched_state()
    {
        var pending = Pending(); Assert.False(FlowerUpgradeAttemptRules.RecordBusinessRejection(pending).Accepted);
        var sent = FlowerUpgradeAttemptRules.MarkDispatched(pending, 100).State!;
        var rejected = FlowerUpgradeAttemptRules.RecordBusinessRejection(sent);
        Assert.True(rejected.Accepted); Assert.Equal("flower-upgrade-attempt-business-rejected", rejected.Reason); Assert.Equal(FlowerUpgradeAttemptPhase.BusinessRejected, rejected.State!.Phase);
        Assert.Same(sent, sent); Assert.Equal(FlowerUpgradeAttemptPhase.Dispatched, sent.Phase);
        Assert.False(FlowerUpgradeAttemptRules.Observe(rejected.State, Confirmed()).Accepted);
        Assert.False(FlowerUpgradeAttemptRules.RecordBusinessRejection(FlowerUpgradeAttemptRules.MarkOutcomeUnknown(sent).State).Accepted);
        Assert.False(FlowerUpgradeAttemptRules.MarkDispatched(rejected.State, 200).Accepted);
    }
}

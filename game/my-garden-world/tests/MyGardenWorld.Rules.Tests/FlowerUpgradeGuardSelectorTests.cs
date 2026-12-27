using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerUpgradeGuardSelectorTests
{
    private static readonly FlowerUpgradePlantingGuardReport Planting = new(true, "flower-upgrade-planting-stock-preconditions-pass", true, 1, true, true, false);
    private static readonly FlowerUpgradePaybackReport Payback = new(true, "flower-upgrade-payback-preconditions-pass", 50, 0, 1, 10, 20, 1, 2);
    private static FlowerUpgradeGuardPreconditionCandidate Pass(long flowerId, long level) =>
        new(flowerId, level, true, "flower-upgrade-preconditions-pass", FlowerUpgradeSpendingPrecheckStatus.SpendingPreconditionsPassOnly, Planting, Payback);
    private static FlowerUpgradeGuardPreconditionCandidate Blocked(long flowerId, long level) =>
        new(flowerId, level, false, "flower-upgrade-nominal-gold-insufficient", FlowerUpgradeSpendingPrecheckStatus.NominalAffordabilityFailed, null, null);
    private static FlowerUpgradeGuardPreconditionReport Report(params FlowerUpgradeGuardPreconditionCandidate[] candidates) => new(true, null, candidates, []);
    private static FlowerUpgradeGuardSelection None(string reason) => new(false, reason, null, [], []);

    [Fact]
    public void Selects_exactly_one_lowest_level_then_flower_id_among_passed_candidates_readonly()
    {
        var report = Report(Pass(23003, 2), Pass(23001, 3), Blocked(23002, 1), Pass(23004, 1));
        var selection = FlowerUpgradeGuardSelector.Select(report);
        Assert.True(selection.Selected); Assert.Equal("flower-upgrade-first-passing-candidate-selected-readonly", selection.Reason);
        Assert.Equal(23004, selection.Candidate!.FlowerId); Assert.Equal(1, selection.Candidate.CurrentLevel);
        Assert.Equal([23004L, 23003L, 23001L], selection.PassedFlowerIdsInOrder); Assert.Equal([23002L], selection.RejectedFlowerIdsInOrder);
        Assert.True(FlowerUpgradeGuardSelector.ReadOnlySelection); Assert.False(FlowerUpgradeGuardSelector.DispatcherInvoked);
    }

    [Fact]
    public void No_passing_candidate_or_unavailable_report_selects_nothing()
    {
        var none = FlowerUpgradeGuardSelector.Select(Report(Blocked(23003, 2), Blocked(23001, 1), Blocked(23002, 1)));
        Assert.Equal(None("flower-upgrade-no-candidate-passed-preconditions"), none with { RejectedFlowerIdsInOrder = [] });
        Assert.Equal([23001L, 23002L, 23003L], none.RejectedFlowerIdsInOrder); Assert.Empty(none.PassedFlowerIdsInOrder); Assert.Null(none.Candidate);
        Assert.Equal(None("flower-upgrade-preconditions-unavailable"), FlowerUpgradeGuardSelector.Select(null));
        var unavailable = new FlowerUpgradeGuardPreconditionReport(false, "flower-upgrade-guard-disabled", [], []);
        Assert.Equal(None("flower-upgrade-guard-disabled"), FlowerUpgradeGuardSelector.Select(unavailable));
    }

    [Fact]
    public void Inconsistent_or_duplicate_reports_fail_closed_instead_of_trusting_a_passed_flag()
    {
        Assert.Equal(None("flower-upgrade-preconditions-report-invalid"), FlowerUpgradeGuardSelector.Select(Report(Pass(23001, 1), Pass(23001, 2))));
        var badPlanting = new FlowerUpgradeGuardPreconditionCandidate(23001, 1, true, "x", FlowerUpgradeSpendingPrecheckStatus.SpendingPreconditionsPassOnly, Planting with { Passed = false }, Payback);
        Assert.Equal(None("flower-upgrade-preconditions-report-inconsistent"), FlowerUpgradeGuardSelector.Select(Report(badPlanting)));
        var badPayback = new FlowerUpgradeGuardPreconditionCandidate(23001, 1, true, "x", FlowerUpgradeSpendingPrecheckStatus.SpendingPreconditionsPassOnly, Planting, null);
        Assert.Equal(None("flower-upgrade-preconditions-report-inconsistent"), FlowerUpgradeGuardSelector.Select(Report(badPayback)));
        var badStatus = new FlowerUpgradeGuardPreconditionCandidate(23001, 1, true, "x", FlowerUpgradeSpendingPrecheckStatus.WhitelistDenied, Planting, Payback);
        Assert.Equal(None("flower-upgrade-preconditions-report-inconsistent"), FlowerUpgradeGuardSelector.Select(Report(badStatus)));
        Assert.Equal(None("flower-upgrade-preconditions-report-invalid"), FlowerUpgradeGuardSelector.Select(Report(new FlowerUpgradeGuardPreconditionCandidate(0, 1, false, "x", FlowerUpgradeSpendingPrecheckStatus.NotPriced, null, null))));
    }
}

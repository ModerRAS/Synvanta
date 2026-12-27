namespace MyGardenWorld.Rules.FlowerUpgrade;

/// <summary>Read-only choice of at most one already-passing candidate. It neither dispatches nor records an attempt.</summary>
public sealed record FlowerUpgradeGuardSelection(
    bool Selected,
    string Reason,
    FlowerUpgradeGuardPreconditionCandidate? Candidate,
    IReadOnlyList<long> PassedFlowerIdsInOrder,
    IReadOnlyList<long> RejectedFlowerIdsInOrder);

public static class FlowerUpgradeGuardSelector
{
    public const bool ReadOnlySelection = true;
    public const bool DispatcherInvoked = false;
    public const string NoCandidateReason = "flower-upgrade-no-candidate-passed-preconditions";

    public static FlowerUpgradeGuardSelection Select(FlowerUpgradeGuardPreconditionReport? report)
    {
        if (report is null || !report.Evaluated)
            return None(report?.Error ?? "flower-upgrade-preconditions-unavailable");
        var seen = new HashSet<long>();
        foreach (var candidate in report.Candidates)
        {
            if (candidate.FlowerId <= 0 || candidate.CurrentLevel <= 0 || !seen.Add(candidate.FlowerId))
                return None("flower-upgrade-preconditions-report-invalid");
            if (candidate.Passed && (candidate.SpendingStatus != FlowerUpgradeSpendingPrecheckStatus.SpendingPreconditionsPassOnly
                || candidate.Planting is not { Passed: true } || candidate.Payback is not { Passed: true }))
                return None("flower-upgrade-preconditions-report-inconsistent");
        }
        var ordered = report.Candidates.OrderBy(static c => c.CurrentLevel).ThenBy(static c => c.FlowerId).ToArray();
        var passed = ordered.Where(static c => c.Passed).ToArray();
        var passedIds = passed.Select(static c => c.FlowerId).ToArray();
        var rejectedIds = ordered.Where(static c => !c.Passed).Select(static c => c.FlowerId).ToArray();
        if (passed.Length == 0) return new(false, NoCandidateReason, null, passedIds, rejectedIds);
        return new(true, "flower-upgrade-first-passing-candidate-selected-readonly", passed[0], passedIds, rejectedIds);
    }

    private static FlowerUpgradeGuardSelection None(string reason) =>
        new(false, reason, null, Array.Empty<long>(), Array.Empty<long>());
}

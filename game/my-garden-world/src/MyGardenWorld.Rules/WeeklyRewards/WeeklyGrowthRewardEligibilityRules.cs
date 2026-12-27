namespace MyGardenWorld.Rules.WeeklyRewards;

public enum WeeklyRewardFact { Unknown = 0, No = 1, Yes = 2 }

public sealed record WeeklyActivityRewardPolicy(bool Enabled = false);
public sealed record ScoreBoxRewardPolicy(bool Enabled = false);
public sealed record SysLevelRewardPolicy(bool Enabled = false);
public sealed record RoadNodeRewardPolicy(bool Enabled = false);
public sealed record WeeklyRewardDecision(bool Eligible, string Reason);

public sealed record WeeklyActivityRewardEvidence(long? TaskId, long? Threshold, long? Activity, WeeklyRewardFact ConfigKnown, WeeklyRewardFact LedgerKnown, WeeklyRewardFact AlreadyClaimed, bool PendingBlocks);
public sealed record ScoreBoxRewardEvidence(int? GradeIndex, long? Threshold, long? Score, WeeklyRewardFact ConfigKnown, WeeklyRewardFact LedgerKnown, WeeklyRewardFact AlreadyClaimed, bool PendingBlocks);
public sealed record SysLevelRewardEvidence(long? ClassId, long? LevelThreshold, long? CurrentLevel, long? MaxLevel, WeeklyRewardFact ConfigKnown, WeeklyRewardFact LedgerKnown, WeeklyRewardFact AlreadyClaimed, bool PendingBlocks);
public sealed record RoadNodeRewardEvidence(long? NodeId, long? NodeLevel, long? RoadProgress, long? AccountLevel, WeeklyRewardFact ConfigKnown, WeeklyRewardFact LedgerKnown, WeeklyRewardFact AlreadyClaimed, bool PendingBlocks);

/// <summary>
/// Pure default-off arrival-reward gates for four independent reward families. Facts are caller supplied; there is
/// no sync/config parsing, weekly reset calculation, persistent intent, receipt evidence or request construction.
/// </summary>
public static class WeeklyGrowthRewardEligibilityRules
{
    public static WeeklyRewardDecision Evaluate(WeeklyActivityRewardPolicy? policy, WeeklyActivityRewardEvidence? evidence)
    {
        if (policy is null) return No("weekly-activity-policy-missing"); if (!policy.Enabled) return No("weekly-activity-disabled"); if (evidence is null) return No("weekly-activity-evidence-missing");
        if (evidence.TaskId is not > 0) return No("weekly-activity-task-id-invalid"); if (evidence.Threshold is not > 0) return No("weekly-activity-threshold-invalid"); if (evidence.Activity is not >= 0) return No("weekly-activity-value-invalid");
        if (evidence.ConfigKnown != WeeklyRewardFact.Yes) return No("weekly-activity-config-not-explicit"); if (evidence.LedgerKnown != WeeklyRewardFact.Yes) return No("weekly-activity-ledger-not-explicit");
        if (evidence.AlreadyClaimed != WeeklyRewardFact.No) return No("weekly-activity-claimed-or-unknown"); if (evidence.PendingBlocks) return No("weekly-activity-pending-blocks"); if (evidence.Activity < evidence.Threshold) return No("weekly-activity-not-reached");
        return new(true, "weekly-activity-further-checks-candidate");
    }

    public static WeeklyRewardDecision Evaluate(ScoreBoxRewardPolicy? policy, ScoreBoxRewardEvidence? evidence)
    {
        if (policy is null) return No("score-box-policy-missing"); if (!policy.Enabled) return No("score-box-disabled"); if (evidence is null) return No("score-box-evidence-missing");
        if (evidence.GradeIndex is not >= 0) return No("score-box-index-invalid"); if (evidence.Threshold is not > 0) return No("score-box-threshold-invalid"); if (evidence.Score is not >= 0) return No("score-box-score-invalid");
        if (evidence.ConfigKnown != WeeklyRewardFact.Yes) return No("score-box-config-not-explicit"); if (evidence.LedgerKnown != WeeklyRewardFact.Yes) return No("score-box-ledger-not-explicit"); if (evidence.AlreadyClaimed != WeeklyRewardFact.No) return No("score-box-claimed-or-unknown"); if (evidence.PendingBlocks) return No("score-box-pending-blocks"); if (evidence.Score < evidence.Threshold) return No("score-box-not-reached");
        return new(true, "score-box-further-checks-candidate");
    }

    public static WeeklyRewardDecision Evaluate(SysLevelRewardPolicy? policy, SysLevelRewardEvidence? evidence)
    {
        if (policy is null) return No("sys-level-policy-missing"); if (!policy.Enabled) return No("sys-level-disabled"); if (evidence is null) return No("sys-level-evidence-missing");
        if (evidence.ClassId is not > 0) return No("sys-level-class-invalid"); if (evidence.LevelThreshold is not > 0) return No("sys-level-threshold-invalid"); if (evidence.MaxLevel is not > 0) return No("sys-level-maximum-invalid");
        if (evidence.CurrentLevel is not >= 0) return No("sys-level-current-unknown-or-invalid"); if (evidence.ConfigKnown != WeeklyRewardFact.Yes) return No("sys-level-config-not-explicit"); if (evidence.LedgerKnown != WeeklyRewardFact.Yes) return No("sys-level-ledger-not-explicit"); if (evidence.AlreadyClaimed != WeeklyRewardFact.No) return No("sys-level-claimed-or-unknown"); if (evidence.PendingBlocks) return No("sys-level-pending-blocks"); if (evidence.LevelThreshold > evidence.MaxLevel) return No("sys-level-threshold-above-client-maximum"); if (evidence.CurrentLevel < evidence.LevelThreshold) return No("sys-level-not-reached");
        return new(true, "sys-level-further-checks-candidate");
    }

    public static WeeklyRewardDecision Evaluate(RoadNodeRewardPolicy? policy, RoadNodeRewardEvidence? evidence)
    {
        if (policy is null) return No("road-node-policy-missing"); if (!policy.Enabled) return No("road-node-disabled"); if (evidence is null) return No("road-node-evidence-missing");
        if (evidence.NodeId is not > 0) return No("road-node-id-invalid"); if (evidence.NodeLevel is not > 0) return No("road-node-level-invalid");
        if (evidence.RoadProgress is < 0 || evidence.AccountLevel is < 0) return No("road-node-progress-invalid"); if (evidence.ConfigKnown != WeeklyRewardFact.Yes) return No("road-node-config-not-explicit"); if (evidence.LedgerKnown != WeeklyRewardFact.Yes) return No("road-node-ledger-not-explicit"); if (evidence.AlreadyClaimed != WeeklyRewardFact.No) return No("road-node-claimed-or-unknown"); if (evidence.PendingBlocks) return No("road-node-pending-blocks");
        var current = evidence.RoadProgress ?? evidence.AccountLevel; if (current is null) return No("road-node-progress-unknown"); if (current < evidence.NodeLevel) return No("road-node-not-reached");
        return new(true, "road-node-further-checks-candidate");
    }

    private static WeeklyRewardDecision No(string reason) => new(false, reason);
}

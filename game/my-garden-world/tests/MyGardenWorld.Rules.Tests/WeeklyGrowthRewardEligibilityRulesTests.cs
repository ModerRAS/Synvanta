using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Rules.Tests;

public sealed class WeeklyGrowthRewardEligibilityRulesTests
{
    private static WeeklyActivityRewardEvidence Weekly() => new(30260001, 100, 150, WeeklyRewardFact.Yes, WeeklyRewardFact.Yes, WeeklyRewardFact.No, false);
    private static ScoreBoxRewardEvidence Box() => new(0, 10, 25, WeeklyRewardFact.Yes, WeeklyRewardFact.Yes, WeeklyRewardFact.No, false);
    private static SysLevelRewardEvidence Level() => new(1, 5, 5, 30, WeeklyRewardFact.Yes, WeeklyRewardFact.Yes, WeeklyRewardFact.No, false);
    private static RoadNodeRewardEvidence Node() => new(1001, 10, null, 12, WeeklyRewardFact.Yes, WeeklyRewardFact.Yes, WeeklyRewardFact.No, false);

    [Fact]
    public void Weekly_activity_is_default_off_requires_explicit_known_ledger_and_reached_threshold()
    {
        var on = new WeeklyActivityRewardPolicy(true); Assert.False(new WeeklyActivityRewardPolicy().Enabled); Assert.Equal("weekly-activity-disabled", WeeklyGrowthRewardEligibilityRules.Evaluate(new(), Weekly()).Reason); Assert.Equal("weekly-activity-policy-missing", WeeklyGrowthRewardEligibilityRules.Evaluate(null, Weekly()).Reason); Assert.Equal("weekly-activity-evidence-missing", WeeklyGrowthRewardEligibilityRules.Evaluate(on, null).Reason);
        var ok = WeeklyGrowthRewardEligibilityRules.Evaluate(on, Weekly()); Assert.True(ok.Eligible); Assert.Equal("weekly-activity-further-checks-candidate", ok.Reason); Assert.True(WeeklyGrowthRewardEligibilityRules.Evaluate(on, Weekly() with { Activity = 100 }).Eligible); Assert.Equal("weekly-activity-not-reached", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Weekly() with { Activity = 99 }).Reason);
        foreach (var id in new long?[] { null, 0, -1 }) Assert.Equal("weekly-activity-task-id-invalid", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Weekly() with { TaskId = id }).Reason);
        foreach (var threshold in new long?[] { null, 0, -1 }) Assert.Equal("weekly-activity-threshold-invalid", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Weekly() with { Threshold = threshold }).Reason);
        foreach (var activity in new long?[] { null, -1 }) Assert.Equal("weekly-activity-value-invalid", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Weekly() with { Activity = activity }).Reason);
        foreach (var fact in new[] { WeeklyRewardFact.Unknown, WeeklyRewardFact.No, (WeeklyRewardFact)99 }) { Assert.Equal("weekly-activity-config-not-explicit", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Weekly() with { ConfigKnown = fact }).Reason); Assert.Equal("weekly-activity-ledger-not-explicit", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Weekly() with { LedgerKnown = fact }).Reason); }
        foreach (var fact in new[] { WeeklyRewardFact.Unknown, WeeklyRewardFact.Yes, (WeeklyRewardFact)99 }) Assert.Equal("weekly-activity-claimed-or-unknown", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Weekly() with { AlreadyClaimed = fact }).Reason);
        Assert.Equal("weekly-activity-pending-blocks", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Weekly() with { PendingBlocks = true }).Reason);
    }

    [Fact]
    public void Score_box_uses_zero_based_grade_index_and_never_substitutes_weekly_activity_or_level()
    {
        var on = new ScoreBoxRewardPolicy(true); Assert.False(new ScoreBoxRewardPolicy().Enabled); Assert.Equal("score-box-disabled", WeeklyGrowthRewardEligibilityRules.Evaluate(new(), Box()).Reason); Assert.Equal("score-box-policy-missing", WeeklyGrowthRewardEligibilityRules.Evaluate(null, Box()).Reason); Assert.Equal("score-box-evidence-missing", WeeklyGrowthRewardEligibilityRules.Evaluate(on, null).Reason);
        Assert.True(WeeklyGrowthRewardEligibilityRules.Evaluate(on, Box()).Eligible); Assert.True(WeeklyGrowthRewardEligibilityRules.Evaluate(on, Box() with { Score = 10 }).Eligible); Assert.Equal("score-box-not-reached", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Box() with { Score = 9 }).Reason);
        foreach (var index in new int?[] { null, -1 }) Assert.Equal("score-box-index-invalid", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Box() with { GradeIndex = index }).Reason);
        foreach (var threshold in new long?[] { null, 0, -1 }) Assert.Equal("score-box-threshold-invalid", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Box() with { Threshold = threshold }).Reason);
        foreach (var score in new long?[] { null, -1 }) Assert.Equal("score-box-score-invalid", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Box() with { Score = score }).Reason);
        Assert.Equal("score-box-config-not-explicit", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Box() with { ConfigKnown = WeeklyRewardFact.Unknown }).Reason); Assert.Equal("score-box-ledger-not-explicit", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Box() with { LedgerKnown = WeeklyRewardFact.No }).Reason);
        foreach (var claimed in new[] { WeeklyRewardFact.Unknown, WeeklyRewardFact.Yes }) Assert.Equal("score-box-claimed-or-unknown", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Box() with { AlreadyClaimed = claimed }).Reason);
        Assert.Equal("score-box-pending-blocks", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Box() with { PendingBlocks = true }).Reason);
    }

    [Fact]
    public void System_level_requires_explicit_current_level_within_maximum_and_refuses_inferred_attempts()
    {
        var on = new SysLevelRewardPolicy(true); Assert.False(new SysLevelRewardPolicy().Enabled); Assert.Equal("sys-level-disabled", WeeklyGrowthRewardEligibilityRules.Evaluate(new(), Level()).Reason); Assert.Equal("sys-level-policy-missing", WeeklyGrowthRewardEligibilityRules.Evaluate(null, Level()).Reason); Assert.Equal("sys-level-evidence-missing", WeeklyGrowthRewardEligibilityRules.Evaluate(on, null).Reason);
        Assert.True(WeeklyGrowthRewardEligibilityRules.Evaluate(on, Level()).Eligible); Assert.Equal("sys-level-current-unknown-or-invalid", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Level() with { CurrentLevel = null }).Reason); Assert.Equal("sys-level-current-unknown-or-invalid", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Level() with { CurrentLevel = -1 }).Reason);
        Assert.Equal("sys-level-not-reached", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Level() with { CurrentLevel = 4 }).Reason); Assert.True(WeeklyGrowthRewardEligibilityRules.Evaluate(on, Level() with { CurrentLevel = 30 }).Eligible);
        Assert.Equal("sys-level-threshold-above-client-maximum", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Level() with { MaxLevel = 4 }).Reason); Assert.Equal("sys-level-threshold-above-client-maximum", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Level() with { CurrentLevel = 99, MaxLevel = 4 }).Reason);
        foreach (var id in new long?[] { null, 0, -1 }) { Assert.Equal("sys-level-class-invalid", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Level() with { ClassId = id }).Reason); Assert.Equal("sys-level-threshold-invalid", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Level() with { LevelThreshold = id }).Reason); Assert.Equal("sys-level-maximum-invalid", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Level() with { MaxLevel = id }).Reason); }
        Assert.Equal("sys-level-config-not-explicit", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Level() with { ConfigKnown = WeeklyRewardFact.No }).Reason); Assert.Equal("sys-level-ledger-not-explicit", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Level() with { LedgerKnown = WeeklyRewardFact.Unknown }).Reason); Assert.Equal("sys-level-claimed-or-unknown", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Level() with { AlreadyClaimed = WeeklyRewardFact.Yes }).Reason); Assert.Equal("sys-level-pending-blocks", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Level() with { PendingBlocks = true }).Reason);
    }

    [Fact]
    public void Road_node_prefers_explicit_road_progress_then_account_level_fallback_and_never_infers_missing_progress()
    {
        var on = new RoadNodeRewardPolicy(true); Assert.False(new RoadNodeRewardPolicy().Enabled); Assert.Equal("road-node-disabled", WeeklyGrowthRewardEligibilityRules.Evaluate(new(), Node()).Reason); Assert.Equal("road-node-policy-missing", WeeklyGrowthRewardEligibilityRules.Evaluate(null, Node()).Reason); Assert.Equal("road-node-evidence-missing", WeeklyGrowthRewardEligibilityRules.Evaluate(on, null).Reason);
        Assert.True(WeeklyGrowthRewardEligibilityRules.Evaluate(on, Node()).Eligible); Assert.True(WeeklyGrowthRewardEligibilityRules.Evaluate(on, Node() with { RoadProgress = 10, AccountLevel = null }).Eligible);
        Assert.Equal("road-node-not-reached", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Node() with { RoadProgress = 9, AccountLevel = 99 }).Reason); Assert.Equal("road-node-progress-unknown", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Node() with { RoadProgress = null, AccountLevel = null }).Reason); Assert.Equal("road-node-progress-invalid", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Node() with { RoadProgress = -1, AccountLevel = 99 }).Reason); Assert.Equal("road-node-progress-invalid", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Node() with { RoadProgress = 12, AccountLevel = -1 }).Reason);
        foreach (var bad in new long?[] { null, 0, -1 }) { Assert.Equal("road-node-id-invalid", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Node() with { NodeId = bad }).Reason); Assert.Equal("road-node-level-invalid", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Node() with { NodeLevel = bad }).Reason); }
        Assert.Equal("road-node-config-not-explicit", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Node() with { ConfigKnown = WeeklyRewardFact.Unknown }).Reason); Assert.Equal("road-node-ledger-not-explicit", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Node() with { LedgerKnown = WeeklyRewardFact.Unknown }).Reason); Assert.Equal("road-node-claimed-or-unknown", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Node() with { AlreadyClaimed = WeeklyRewardFact.Unknown }).Reason); Assert.Equal("road-node-pending-blocks", WeeklyGrowthRewardEligibilityRules.Evaluate(on, Node() with { PendingBlocks = true }).Reason);
    }
}

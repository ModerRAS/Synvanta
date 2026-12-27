using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Rules.Tests;

public sealed class WeeklyRewardActionBindingRulesTests
{
    private static WeeklyActivityRewardEvidence Weekly() => new(30260001, 100, 150, WeeklyRewardFact.Yes, WeeklyRewardFact.Yes, WeeklyRewardFact.No, false);
    private static ScoreBoxRewardEvidence Box() => new(0, 10, 25, WeeklyRewardFact.Yes, WeeklyRewardFact.Yes, WeeklyRewardFact.No, false);
    private static SysLevelRewardEvidence Level() => new(1, 5, 5, 30, WeeklyRewardFact.Yes, WeeklyRewardFact.Yes, WeeklyRewardFact.No, false);
    private static RoadNodeRewardEvidence Node() => new(1001, 10, null, 12, WeeklyRewardFact.Yes, WeeklyRewardFact.Yes, WeeklyRewardFact.No, false);
    private static WeeklyRewardActionIdentity A() => new(WeeklyRewardActionKind.WeeklyActivity, "account-A", WeeklyTaskId: 30260001, BusinessWeekKey: "week-1");
    private static WeeklyRewardActionIdentity B() => new(WeeklyRewardActionKind.ScoreBox, "account-A", GradeIndex: 0);
    private static WeeklyRewardActionIdentity C() => new(WeeklyRewardActionKind.SysLevel, "account-A", Classify: 1, Level: 5);
    private static WeeklyRewardActionIdentity D() => new(WeeklyRewardActionKind.RoadNode, "account-A", RoadNodeId: 1001);

    [Fact]
    public void Matching_family_and_target_fields_are_necessary_and_irrelevant_progress_does_not_change_binding()
    {
        Assert.True(WeeklyRewardActionBindingRules.MatchesWeeklyActivity(A(), Weekly())); Assert.True(WeeklyRewardActionBindingRules.MatchesScoreBox(B(), Box())); Assert.True(WeeklyRewardActionBindingRules.MatchesSysLevel(C(), Level())); Assert.True(WeeklyRewardActionBindingRules.MatchesRoadNode(D(), Node()));
        Assert.True(WeeklyRewardActionBindingRules.MatchesWeeklyActivity(A(), Weekly() with { Threshold = 1, Activity = 0, ConfigKnown = WeeklyRewardFact.Unknown, AlreadyClaimed = WeeklyRewardFact.Yes, PendingBlocks = true }));
        Assert.True(WeeklyRewardActionBindingRules.MatchesScoreBox(B(), Box() with { Threshold = 999, Score = -1, ConfigKnown = WeeklyRewardFact.No }));
        Assert.True(WeeklyRewardActionBindingRules.MatchesSysLevel(C(), Level() with { CurrentLevel = -1, MaxLevel = 0, LedgerKnown = WeeklyRewardFact.Unknown }));
        Assert.True(WeeklyRewardActionBindingRules.MatchesRoadNode(D(), Node() with { NodeLevel = 0, AccountLevel = null, ConfigKnown = WeeklyRewardFact.Unknown }));
        Assert.True(WeeklyRewardActionBindingRules.MatchesScoreBox(B(), Box() with { GradeIndex = 0 })); Assert.False(WeeklyRewardActionBindingRules.MatchesScoreBox(B(), Box() with { GradeIndex = 1 }));
    }

    [Fact]
    public void Wrong_family_missing_or_invalid_evidence_target_or_action_never_binds()
    {
        Assert.False(WeeklyRewardActionBindingRules.MatchesWeeklyActivity(null, Weekly())); Assert.False(WeeklyRewardActionBindingRules.MatchesWeeklyActivity(A(), null)); Assert.False(WeeklyRewardActionBindingRules.MatchesWeeklyActivity(B(), Weekly())); Assert.False(WeeklyRewardActionBindingRules.MatchesScoreBox(C(), Box())); Assert.False(WeeklyRewardActionBindingRules.MatchesSysLevel(D(), Level())); Assert.False(WeeklyRewardActionBindingRules.MatchesRoadNode(A(), Node()));
        Assert.False(WeeklyRewardActionBindingRules.MatchesWeeklyActivity(A() with { WeeklyTaskId = 0 }, Weekly())); Assert.False(WeeklyRewardActionBindingRules.MatchesWeeklyActivity(A() with { WeeklyTaskId = 30260002 }, Weekly())); Assert.False(WeeklyRewardActionBindingRules.MatchesWeeklyActivity(A(), Weekly() with { TaskId = null })); Assert.False(WeeklyRewardActionBindingRules.MatchesWeeklyActivity(A(), Weekly() with { TaskId = 0 })); Assert.False(WeeklyRewardActionBindingRules.MatchesWeeklyActivity(A(), Weekly() with { TaskId = 30260002 }));
        Assert.False(WeeklyRewardActionBindingRules.MatchesScoreBox(B(), Box() with { GradeIndex = null })); Assert.False(WeeklyRewardActionBindingRules.MatchesScoreBox(B(), Box() with { GradeIndex = -1 })); Assert.False(WeeklyRewardActionBindingRules.MatchesScoreBox(null, Box()));
        Assert.False(WeeklyRewardActionBindingRules.MatchesSysLevel(C() with { Level = 0 }, Level())); Assert.False(WeeklyRewardActionBindingRules.MatchesSysLevel(C(), Level() with { LevelThreshold = null })); Assert.False(WeeklyRewardActionBindingRules.MatchesRoadNode(D(), Node() with { NodeId = 0 })); Assert.False(WeeklyRewardActionBindingRules.MatchesRoadNode(D(), null));
    }

    [Fact]
    public void System_level_binds_both_classify_and_level_and_opaque_account_week_are_not_compared()
    {
        Assert.False(WeeklyRewardActionBindingRules.MatchesSysLevel(C(), Level() with { ClassId = 2 })); Assert.False(WeeklyRewardActionBindingRules.MatchesSysLevel(C(), Level() with { LevelThreshold = 17 })); Assert.False(WeeklyRewardActionBindingRules.MatchesSysLevel(C() with { Classify = 2 }, Level())); Assert.False(WeeklyRewardActionBindingRules.MatchesSysLevel(C() with { Level = 17 }, Level()));
        Assert.False(WeeklyRewardActionBindingRules.MatchesSysLevel(C(), Level() with { ClassId = null })); Assert.False(WeeklyRewardActionBindingRules.MatchesSysLevel(C(), Level() with { ClassId = 0 }));
        Assert.True(WeeklyRewardActionBindingRules.MatchesWeeklyActivity(A() with { AccountScope = "another-account", BusinessWeekKey = "another-week" }, Weekly())); Assert.True(WeeklyRewardActionBindingRules.MatchesRoadNode(D() with { AccountScope = "账号乙" }, Node()));
        Assert.True(WeeklyRewardActionBindingRules.MatchesRoadNode(D(), Node() with { NodeLevel = 999 })); Assert.False(WeeklyRewardActionBindingRules.MatchesSysLevel(C() with { GradeIndex = 0 }, Level())); Assert.False(WeeklyRewardActionBindingRules.MatchesWeeklyActivity(A() with { BusinessWeekKey = " " }, Weekly()));
    }
}

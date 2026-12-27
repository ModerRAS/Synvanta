using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Rules.Tests;

public sealed class WeeklyRewardActionIdentityRulesTests
{
    [Fact]
    public void Four_families_have_distinct_exact_shapes_and_zero_grade_index_is_valid()
    {
        var weekly = new WeeklyRewardActionIdentity(WeeklyRewardActionKind.WeeklyActivity, "account-A", WeeklyTaskId: 30260001, BusinessWeekKey: "2026-W52-local");
        var box = new WeeklyRewardActionIdentity(WeeklyRewardActionKind.ScoreBox, "account-A", GradeIndex: 0);
        var level = new WeeklyRewardActionIdentity(WeeklyRewardActionKind.SysLevel, "account-A", Classify: 1, Level: 5);
        var node = new WeeklyRewardActionIdentity(WeeklyRewardActionKind.RoadNode, "account-A", RoadNodeId: 1001);
        Assert.True(WeeklyRewardActionIdentity.IsValid(weekly)); Assert.True(WeeklyRewardActionIdentity.IsValid(box)); Assert.True(WeeklyRewardActionIdentity.IsValid(level)); Assert.True(WeeklyRewardActionIdentity.IsValid(node));
        Assert.NotEqual(weekly, box); Assert.NotEqual(box, level); Assert.NotEqual(level, node); Assert.Equal(box, new WeeklyRewardActionIdentity(WeeklyRewardActionKind.ScoreBox, "account-A", GradeIndex: 0));
        Assert.Equal(30260001L, weekly.WeeklyTaskId); Assert.Equal("2026-W52-local", weekly.BusinessWeekKey); Assert.Equal(0, box.GradeIndex); Assert.Equal(1L, level.Classify); Assert.Equal(5L, level.Level); Assert.Equal(1001L, node.RoadNodeId);
    }

    [Fact]
    public void Missing_whitespace_account_unknown_kind_missing_fields_or_cross_family_fields_are_invalid()
    {
        foreach (var account in new string?[] { null, "", "  \t", "\n" })
        {
            Assert.False(WeeklyRewardActionIdentity.IsValid(new WeeklyRewardActionIdentity(WeeklyRewardActionKind.WeeklyActivity, account, WeeklyTaskId: 1, BusinessWeekKey: "week")));
            Assert.False(WeeklyRewardActionIdentity.IsValid(new WeeklyRewardActionIdentity(WeeklyRewardActionKind.ScoreBox, account, GradeIndex: 0)));
            Assert.False(WeeklyRewardActionIdentity.IsValid(new WeeklyRewardActionIdentity(WeeklyRewardActionKind.SysLevel, account, Classify: 1, Level: 1)));
            Assert.False(WeeklyRewardActionIdentity.IsValid(new WeeklyRewardActionIdentity(WeeklyRewardActionKind.RoadNode, account, RoadNodeId: 1)));
        }
        Assert.False(WeeklyRewardActionIdentity.IsValid(null));
        Assert.False(WeeklyRewardActionIdentity.IsValid(new WeeklyRewardActionIdentity((WeeklyRewardActionKind)99, "a")));
        Assert.False(WeeklyRewardActionIdentity.IsValid(new WeeklyRewardActionIdentity((WeeklyRewardActionKind)(-1), "a")));
        foreach (var bad in new long?[] { null, 0, -1 }) Assert.False(WeeklyRewardActionIdentity.IsValid(new WeeklyRewardActionIdentity(WeeklyRewardActionKind.WeeklyActivity, "a", WeeklyTaskId: bad, BusinessWeekKey: "w")));
        foreach (var week in new string?[] { null, "", " \t" }) Assert.False(WeeklyRewardActionIdentity.IsValid(new WeeklyRewardActionIdentity(WeeklyRewardActionKind.WeeklyActivity, "a", WeeklyTaskId: 1, BusinessWeekKey: week)));
        foreach (var bad in new int?[] { null, -1 }) Assert.False(WeeklyRewardActionIdentity.IsValid(new WeeklyRewardActionIdentity(WeeklyRewardActionKind.ScoreBox, "a", GradeIndex: bad)));
        foreach (var bad in new long?[] { null, 0, -1 }) { Assert.False(WeeklyRewardActionIdentity.IsValid(new WeeklyRewardActionIdentity(WeeklyRewardActionKind.SysLevel, "a", Classify: bad, Level: 1))); Assert.False(WeeklyRewardActionIdentity.IsValid(new WeeklyRewardActionIdentity(WeeklyRewardActionKind.SysLevel, "a", Classify: 1, Level: bad))); Assert.False(WeeklyRewardActionIdentity.IsValid(new WeeklyRewardActionIdentity(WeeklyRewardActionKind.RoadNode, "a", RoadNodeId: bad))); }
        var valid = new WeeklyRewardActionIdentity(WeeklyRewardActionKind.ScoreBox, "a", GradeIndex: 0);
        var crossFamily = new[] { valid with { WeeklyTaskId = 1 }, valid with { BusinessWeekKey = "w" }, valid with { Classify = 1 }, valid with { Level = 1 }, valid with { RoadNodeId = 1 } };
        foreach (var identity in crossFamily) Assert.False(WeeklyRewardActionIdentity.IsValid(identity));
    }

    [Fact]
    public void Structural_identity_separates_accounts_weeks_kinds_and_classifications_without_normalizing_opaque_names()
    {
        var baseline = new WeeklyRewardActionIdentity(WeeklyRewardActionKind.WeeklyActivity, "account-A", WeeklyTaskId: 30260001, BusinessWeekKey: "week-1");
        Assert.NotEqual(baseline, baseline with { AccountScope = "account-B" }); Assert.NotEqual(baseline, baseline with { BusinessWeekKey = "week-2" }); Assert.NotEqual(baseline, baseline with { WeeklyTaskId = 30260002 }); Assert.NotEqual(baseline, baseline with { BusinessWeekKey = "week-1 " });
        var level = new WeeklyRewardActionIdentity(WeeklyRewardActionKind.SysLevel, "account-A", Classify: 1, Level: 5); Assert.NotEqual(level, new WeeklyRewardActionIdentity(WeeklyRewardActionKind.SysLevel, "account-B", Classify: 1, Level: 5)); Assert.NotEqual(level, level with { Classify = 2 }); Assert.NotEqual(level, level with { Level = 17 });
        Assert.Equal(new WeeklyRewardActionIdentity(WeeklyRewardActionKind.RoadNode, "account-A", RoadNodeId: 1001), new WeeklyRewardActionIdentity(WeeklyRewardActionKind.RoadNode, "account-A", RoadNodeId: 1001));
        var node = new WeeklyRewardActionIdentity(WeeklyRewardActionKind.RoadNode, " account-A ", RoadNodeId: 1001); Assert.True(WeeklyRewardActionIdentity.IsValid(node)); Assert.NotEqual(node, node with { AccountScope = "account-A" });
    }
}

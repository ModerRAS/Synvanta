namespace MyGardenWorld.Rules.WeeklyRewards;

/// <summary>
/// Pure structural binding between one action identity and the target fields of its own reward evidence.
/// Opaque account/week scope is not validated here. Binding never implies eligibility, cooldown clearance or permission.
/// </summary>
public static class WeeklyRewardActionBindingRules
{
    public static bool MatchesWeeklyActivity(WeeklyRewardActionIdentity? action, WeeklyActivityRewardEvidence? evidence) =>
        evidence is not null && WeeklyRewardActionIdentity.IsValid(action) && action!.Kind == WeeklyRewardActionKind.WeeklyActivity
        && evidence.TaskId is > 0 && action.WeeklyTaskId == evidence.TaskId;

    public static bool MatchesScoreBox(WeeklyRewardActionIdentity? action, ScoreBoxRewardEvidence? evidence) =>
        evidence is not null && WeeklyRewardActionIdentity.IsValid(action) && action!.Kind == WeeklyRewardActionKind.ScoreBox
        && evidence.GradeIndex is >= 0 && action.GradeIndex == evidence.GradeIndex;

    public static bool MatchesSysLevel(WeeklyRewardActionIdentity? action, SysLevelRewardEvidence? evidence) =>
        evidence is not null && WeeklyRewardActionIdentity.IsValid(action) && action!.Kind == WeeklyRewardActionKind.SysLevel
        && evidence.ClassId is > 0 && evidence.LevelThreshold is > 0
        && action.Classify == evidence.ClassId && action.Level == evidence.LevelThreshold;

    public static bool MatchesRoadNode(WeeklyRewardActionIdentity? action, RoadNodeRewardEvidence? evidence) =>
        evidence is not null && WeeklyRewardActionIdentity.IsValid(action) && action!.Kind == WeeklyRewardActionKind.RoadNode
        && evidence.NodeId is > 0 && action.RoadNodeId == evidence.NodeId;
}

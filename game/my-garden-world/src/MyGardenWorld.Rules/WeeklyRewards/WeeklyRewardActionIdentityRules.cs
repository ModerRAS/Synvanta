namespace MyGardenWorld.Rules.WeeklyRewards;

public enum WeeklyRewardActionKind { WeeklyActivity = 0, ScoreBox = 1, SysLevel = 2, RoadNode = 3 }

/// <summary>
/// Stable structural identity for a pure weekly/growth reward candidate. AccountScope and WeekKey are opaque
/// caller-supplied namespaces; this type neither authenticates an account nor derives a business week.
/// </summary>
public sealed record WeeklyRewardActionIdentity(
    WeeklyRewardActionKind Kind,
    string? AccountScope,
    long? WeeklyTaskId = null,
    string? BusinessWeekKey = null,
    int? GradeIndex = null,
    long? Classify = null,
    long? Level = null,
    long? RoadNodeId = null)
{
    public static bool IsValid(WeeklyRewardActionIdentity? identity)
    {
        if (identity is null || string.IsNullOrWhiteSpace(identity.AccountScope)) return false;
        return identity.Kind switch
        {
            WeeklyRewardActionKind.WeeklyActivity => identity.WeeklyTaskId is > 0 && !string.IsNullOrWhiteSpace(identity.BusinessWeekKey)
                && identity.GradeIndex is null && identity.Classify is null && identity.Level is null && identity.RoadNodeId is null,
            WeeklyRewardActionKind.ScoreBox => identity.GradeIndex is >= 0
                && identity.WeeklyTaskId is null && identity.BusinessWeekKey is null && identity.Classify is null && identity.Level is null && identity.RoadNodeId is null,
            WeeklyRewardActionKind.SysLevel => identity.Classify is > 0 && identity.Level is > 0
                && identity.WeeklyTaskId is null && identity.BusinessWeekKey is null && identity.GradeIndex is null && identity.RoadNodeId is null,
            WeeklyRewardActionKind.RoadNode => identity.RoadNodeId is > 0
                && identity.WeeklyTaskId is null && identity.BusinessWeekKey is null && identity.GradeIndex is null && identity.Classify is null && identity.Level is null,
            _ => false,
        };
    }
}

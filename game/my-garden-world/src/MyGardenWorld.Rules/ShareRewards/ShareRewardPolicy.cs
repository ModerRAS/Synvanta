namespace MyGardenWorld.Rules.ShareRewards;

public enum ShareRewardKind
{
    LevelUp = 4,
    FlowerArtFirst = 6,
    Cultivation = 7,
}

/// <summary>New default-off settings. Only an explicit constructor true enables a line; there is no legacy default or dispatch here.</summary>
public sealed record ShareRewardSettings(
    bool LevelUpEnabled = false,
    bool FlowerArtFirstEnabled = false,
    bool CultivationEnabled = false)
{
    public static ShareRewardSettings AllDisabled { get; } = new();

    public bool IsEnabled(ShareRewardKind kind) => kind switch
    {
        ShareRewardKind.LevelUp => LevelUpEnabled,
        ShareRewardKind.FlowerArtFirst => FlowerArtFirstEnabled,
        ShareRewardKind.Cultivation => CultivationEnabled,
        _ => false,
    };
}

public sealed record LevelUpShareObservation(
    bool Evaluated,
    string Reason,
    bool BaselineEstablished,
    bool ObservedIncrease,
    long? CandidateLevel,
    long? NextBaselineLevel);

/// <summary>
/// Pure trusted level observation only. First valid level creates a baseline, later strictly higher observations
/// yield only the current level. Does not read configuration, count daily claims, persist, or dispatch a share.
/// </summary>
public static class LevelUpShareObservationRules
{
    public static LevelUpShareObservation Observe(long? previousBaselineLevel, long? observedLevel)
    {
        if (previousBaselineLevel is not null and <= 0 || observedLevel is not > 0)
            return new(false, "share-level-observation-invalid", false, false, null, previousBaselineLevel is > 0 ? previousBaselineLevel : null);
        if (previousBaselineLevel is null)
            return new(true, "share-level-baseline-established", true, false, null, observedLevel);
        if (observedLevel < previousBaselineLevel)
            return new(true, "share-level-regression-ignored", false, false, null, previousBaselineLevel);
        if (observedLevel == previousBaselineLevel)
            return new(true, "share-level-unchanged", false, false, null, previousBaselineLevel);
        return new(true, "share-level-increase-observed", false, true, observedLevel, observedLevel);
    }
}

using System.Text.Json.Nodes;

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


public sealed record ShareRewardSettingsParseResult(ShareRewardSettings Settings, bool IsValid, string? Error);

/// <summary>Strict typed settings reader. Only JSON booleans true open an explicit known line; anything malformed closes all three.</summary>
public static class ShareRewardSettingsParser
{
    public static ShareRewardSettingsParseResult Parse(JsonNode? raw)
    {
        if (raw is null) return Invalid("share-settings-missing");
        if (raw is not JsonObject settings) return Invalid("share-settings-invalid");
        if (!TryRead(settings, "claimLevelUpShareReward", out var levelUp)
            || !TryRead(settings, "claimFlowerArtFirstShareReward", out var art)
            || !TryRead(settings, "claimCultivationShareReward", out var cultivation))
            return Invalid("share-settings-invalid");
        return new(new ShareRewardSettings(levelUp, art, cultivation), true, null);
    }

    private static ShareRewardSettingsParseResult Invalid(string error) => new(ShareRewardSettings.AllDisabled, false, error);

    private static bool TryRead(JsonObject settings, string name, out bool enabled)
    {
        enabled = false;
        if (!settings.TryGetPropertyValue(name, out var node)) return true;
        if (node is not JsonValue value || !value.TryGetValue<bool>(out enabled)) return false;
        return true;
    }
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

public enum ShareLedgerPendingState { None = 0, Pending = 1, Unknown = 2 }

public sealed record LevelUpShareEligibility(bool Eligible, string Reason, long? CandidateLevel);

/// <summary>
/// Pure level-share eligibility over supplied evidence; never reads storage, consumes attempts, records pending/cooldown,
/// calls share SDKs, or constructs requests. Absent/unknown attempt history or pending state is never treated as none.
/// </summary>
public static class LevelUpShareEligibilityRules
{
    public const int DailyLimit = 3;

    public static LevelUpShareEligibility Evaluate(ShareRewardSettings? settings, long? previousBaselineLevel, long? observedLevel,
        int attemptsToday, IReadOnlyCollection<long>? locallyAttemptedLevels, ShareLedgerPendingState pendingState, bool cooldownBlocked)
    {
        if (settings is null || !settings.IsEnabled(ShareRewardKind.LevelUp))
            return Blocked("share-level-disabled");
        if (attemptsToday < 0) return Blocked("share-level-attempt-count-invalid");
        if (pendingState is not (ShareLedgerPendingState.None or ShareLedgerPendingState.Pending or ShareLedgerPendingState.Unknown))
            return Blocked("share-level-pending-unknown");
        if (pendingState != ShareLedgerPendingState.None) return Blocked("share-level-pending-blocks");
        if (cooldownBlocked) return Blocked("share-level-cooldown-blocks");
        if (locallyAttemptedLevels is null) return Blocked("share-level-attempts-unknown");
        var attempted = new HashSet<long>();
        foreach (var level in locallyAttemptedLevels)
            if (level <= 0 || !attempted.Add(level)) return Blocked("share-level-attempts-invalid");
        var observation = LevelUpShareObservationRules.Observe(previousBaselineLevel, observedLevel);
        if (!observation.Evaluated) return Blocked("share-level-observation-invalid");
        if (!observation.ObservedIncrease || observation.CandidateLevel is not { } candidate) return Blocked(observation.Reason);
        if (attempted.Contains(candidate)) return Blocked("share-level-already-attempted");
        if (attemptsToday >= DailyLimit) return Blocked("share-level-daily-limit");
        return new(true, "share-level-candidate-only", candidate);
    }

    private static LevelUpShareEligibility Blocked(string reason) => new(false, reason, null);
}

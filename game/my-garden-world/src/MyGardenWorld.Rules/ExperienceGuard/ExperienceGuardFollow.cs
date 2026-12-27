namespace MyGardenWorld.Rules.ExperienceGuard;

public enum FollowSafetyOutcome
{
    NoAdvance = 0,
    SafeToFollow = 1,
    BreachedLevelJump = 2,
    BreachedExpGain = 3,
    BreachedExpLevelMismatch = 4,
}

/// <summary>Normalized follow safety-valve limits. Invalid limits fall back to the documented 5 / 10 defaults.</summary>
public sealed record ExperienceGuardFollowPolicy(int MaxLevelJump, decimal MaxExpMultiplier)
{
    public const int DefaultMaxLevelJump = 5;
    public const decimal DefaultMaxExpMultiplier = 10m;

    public static ExperienceGuardFollowPolicy Default { get; } = new(DefaultMaxLevelJump, DefaultMaxExpMultiplier);

    public static int NormalizeMaxLevelJump(int? raw) => raw is { } value && value >= 1 ? value : DefaultMaxLevelJump;

    public static decimal NormalizeMaxExpMultiplier(decimal? raw) =>
        raw is { } value && value >= 1m
            ? value
            : DefaultMaxExpMultiplier;

    public static ExperienceGuardFollowPolicy Normalize(int? rawMaxLevelJump, decimal? rawMaxExpMultiplier) =>
        new(NormalizeMaxLevelJump(rawMaxLevelJump), NormalizeMaxExpMultiplier(rawMaxExpMultiplier));
}

/// <summary>
/// Result of the pure follow valve only. SafeToFollow is permission to advance the ceiling in a later state
/// machine; it is not an overall permission to send an action and does not mutate any guard state.
/// </summary>
public sealed record FollowSafetyValveDecision(
    FollowSafetyOutcome Outcome,
    string Reason,
    bool ShouldFollow,
    bool Breached,
    long? PreviousLevel,
    long ObservedLevel,
    long? CeilingLevel,
    long? JumpLevels,
    decimal? ExpGain)
{
    public string? BreachReason => Breached ? Reason : null;
}

/// <summary>
/// Pure follow-mode anomaly classification for one authoritative observation already above the ceiling.
/// It does not observe, persist, follow levels, settle actions, clear breaches, or replace the protection guard.
/// </summary>
public static class ExperienceGuardFollowSafety
{
    public const string ReasonNotAdvanced = "experience-guard-auto-follow-not-advanced";
    public const string ReasonSafe = "experience-guard-auto-follow-safe";
    public const string ReasonLevelJump = "experience-guard-auto-follow-level-jump";
    public const string ReasonExpGain = "experience-guard-auto-follow-exp-gain-anomaly";
    public const string ReasonExpLevelMismatch = "experience-guard-auto-follow-exp-level-mismatch";

    public static decimal? ResolveEvidenceExpGain(decimal? actualExpDelta, decimal? deduplicatedDelta)
    {
        if (actualExpDelta is { } actual && actual >= 0m)
        {
            return actual;
        }

        return deduplicatedDelta is { } legacy && legacy >= 0m ? legacy : null;
    }

    public static FollowSafetyValveDecision Evaluate(
        long? previousLevel,
        long observedLevel,
        long? ceilingLevel,
        decimal? currentExp,
        decimal? requiredExp,
        decimal? actualExpDelta,
        decimal? deduplicatedDelta,
        ExperienceGuardFollowPolicy? policy = null)
    {
        var normalized = policy is null
            ? ExperienceGuardFollowPolicy.Default
            : ExperienceGuardFollowPolicy.Normalize(policy.MaxLevelJump, policy.MaxExpMultiplier);
        var jump = previousLevel is { } previous ? observedLevel - previous : 0L;
        var gain = ResolveEvidenceExpGain(actualExpDelta, deduplicatedDelta);
        if (ceilingLevel is not { } ceiling || observedLevel <= ceiling)
        {
            return new FollowSafetyValveDecision(
                FollowSafetyOutcome.NoAdvance, ReasonNotAdvanced, false, false,
                previousLevel, observedLevel, ceilingLevel, jump, gain);
        }

        if (jump >= normalized.MaxLevelJump)
        {
            return Breach(FollowSafetyOutcome.BreachedLevelJump, ReasonLevelJump, previousLevel, observedLevel, ceiling, jump, gain);
        }

        if (requiredExp is { } required && required > 0m && gain is { } observedGain)
        {
            decimal expThreshold;
            try
            {
                expThreshold = required * normalized.MaxExpMultiplier;
            }
            catch (OverflowException)
            {
                return Breach(FollowSafetyOutcome.BreachedExpGain, ReasonExpGain, previousLevel, observedLevel, ceiling, jump, gain);
            }

            if (observedGain >= expThreshold)
            {
                return Breach(FollowSafetyOutcome.BreachedExpGain, ReasonExpGain, previousLevel, observedLevel, ceiling, jump, gain);
            }
        }

        if (requiredExp is { } levelRequired && levelRequired > 0m
            && currentExp is { } current && current >= levelRequired)
        {
            return Breach(FollowSafetyOutcome.BreachedExpLevelMismatch, ReasonExpLevelMismatch, previousLevel, observedLevel, ceiling, jump, gain);
        }

        return new FollowSafetyValveDecision(
            FollowSafetyOutcome.SafeToFollow, ReasonSafe, true, false,
            previousLevel, observedLevel, ceilingLevel, jump, gain);
    }

    private static FollowSafetyValveDecision Breach(
        FollowSafetyOutcome outcome,
        string reason,
        long? previousLevel,
        long observedLevel,
        long ceilingLevel,
        long jump,
        decimal? gain) =>
        new(outcome, reason, false, true, previousLevel, observedLevel, ceilingLevel, jump, gain);
}

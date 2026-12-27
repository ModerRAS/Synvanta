namespace MyGardenWorld.Rules.WeeklyRewards;

public sealed record WeeklyRewardActionCooldown(WeeklyRewardActionIdentity Identity, long? BlockedUntilUnixMs);

public sealed record WeeklyRewardCooldownTransition(bool Accepted, string Reason, WeeklyRewardActionCooldown? State);

/// <summary>
/// Pure per-action failure cooldown value for the weekly/growth reward families. One value belongs to one valid
/// structural identity. Unknown delivery never invokes rejection; expiry is not auto-clearing and nothing is sent.
/// </summary>
public static class WeeklyRewardActionCooldownRules
{
    public const int MaxClaimsPerRound = 5;
    public const long FailureCooldownMs = 10 * 60 * 1000L;

    public static WeeklyRewardActionCooldown Empty(WeeklyRewardActionIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        return new(identity, null);
    }

    public static bool IsValid(WeeklyRewardActionCooldown? cooldown) =>
        cooldown is not null && WeeklyRewardActionIdentity.IsValid(cooldown.Identity) && cooldown.BlockedUntilUnixMs is null or > 0;

    public static bool IsBlocked(WeeklyRewardActionCooldown? cooldown, long nowUnixMs)
    {
        if (!IsValid(cooldown) || nowUnixMs <= 0) return true;
        return cooldown!.BlockedUntilUnixMs is { } until && until > nowUnixMs;
    }

    public static WeeklyRewardCooldownTransition RecordBusinessRejection(WeeklyRewardActionCooldown? cooldown, long nowUnixMs)
    {
        if (!IsValid(cooldown)) return new(false, "weekly-reward-cooldown-state-invalid", null);
        if (nowUnixMs <= 0) return new(false, "weekly-reward-cooldown-clock-invalid", cooldown);
        var added = nowUnixMs > long.MaxValue - FailureCooldownMs ? long.MaxValue : nowUnixMs + FailureCooldownMs;
        var until = cooldown!.BlockedUntilUnixMs is { } existing && existing > added ? existing : added;
        return new(true, "weekly-reward-business-rejection-recorded", cooldown with { BlockedUntilUnixMs = until });
    }

    public static WeeklyRewardCooldownTransition RecordAuthoritativeSuccess(WeeklyRewardActionCooldown? cooldown)
    {
        if (!IsValid(cooldown)) return new(false, "weekly-reward-cooldown-state-invalid", null);
        return new(true, "weekly-reward-cooldown-cleared", cooldown! with { BlockedUntilUnixMs = null });
    }
}

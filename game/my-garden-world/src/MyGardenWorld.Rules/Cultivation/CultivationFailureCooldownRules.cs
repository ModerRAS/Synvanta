namespace MyGardenWorld.Rules.Cultivation;

public enum CultivationChainKind { Start = 0, Recv = 1 }

public sealed record CultivationFailureCooldown(long? BlockedUntilUnixMs);

public sealed record CultivationCooldownTransition(bool Accepted, string Reason, CultivationFailureCooldown State);

/// <summary>
/// Pure per-account, per-chain failure cooldown value. Callers keep Start and Recv instances independent.
/// Only an explicit business rejection records it; unknown delivery never does and never auto-retries.
/// </summary>
public static class CultivationFailureCooldownRules
{
    public const long FailureCooldownMs = 30 * 60 * 1000L;
    public static readonly CultivationFailureCooldown Empty = new((long?)null);

    public static bool IsValid(CultivationFailureCooldown? cooldown) => cooldown is not null && cooldown.BlockedUntilUnixMs is null or > 0;

    public static bool IsBlocked(CultivationFailureCooldown? cooldown, long nowUnixMs)
    {
        if (!IsValid(cooldown) || nowUnixMs <= 0) return true;
        return cooldown!.BlockedUntilUnixMs is { } until && until > nowUnixMs;
    }

    public static CultivationCooldownTransition RecordBusinessRejection(CultivationFailureCooldown? cooldown, long nowUnixMs)
    {
        if (!IsValid(cooldown)) return new(false, "cultivation-cooldown-state-invalid", Empty);
        if (nowUnixMs <= 0) return new(false, "cultivation-cooldown-clock-invalid", cooldown!);
        var added = nowUnixMs > long.MaxValue - FailureCooldownMs ? long.MaxValue : nowUnixMs + FailureCooldownMs;
        var until = cooldown!.BlockedUntilUnixMs is { } existing && existing > added ? existing : added;
        return new(true, "cultivation-business-rejection-recorded", new(until));
    }

    public static CultivationCooldownTransition RecordAuthoritativeSuccess(CultivationFailureCooldown? cooldown)
    {
        if (!IsValid(cooldown)) return new(false, "cultivation-cooldown-state-invalid", Empty);
        return new(true, "cultivation-cooldown-cleared", Empty);
    }
}

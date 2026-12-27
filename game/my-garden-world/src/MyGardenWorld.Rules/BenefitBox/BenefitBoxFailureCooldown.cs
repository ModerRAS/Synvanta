namespace MyGardenWorld.Rules.BenefitBox;

/// <summary>Immutable in-memory failure cooldown value; persistence and failure/stop classification are not provided.</summary>
public sealed record BenefitBoxFailureCooldown(long? BlockedUntilUnixMs)
{
    public const long FailureCooldownMilliseconds = 10L * 60L * 1000L;
    public static BenefitBoxFailureCooldown Empty { get; } = new((long?)null);

    public bool IsBlocked(long nowUnixMs) => BlockedUntilUnixMs is { } until && nowUnixMs > 0 && until > nowUnixMs;

    /// <summary>Ordinary draw failure invokes this; invalid clock does not create a guessed deadline.</summary>
    public BenefitBoxFailureCooldown RecordOrdinaryFailure(long nowUnixMs)
    {
        if (nowUnixMs <= 0) return this;
        var next = nowUnixMs > long.MaxValue - FailureCooldownMilliseconds ? long.MaxValue : nowUnixMs + FailureCooldownMilliseconds;
        return new BenefitBoxFailureCooldown(BlockedUntilUnixMs is { } existing && existing > next ? existing : next);
    }

    /// <summary>Authoritative success clears the failure window; the caller must still refresh before another decision.</summary>
    public BenefitBoxFailureCooldown RecordAuthoritativeSuccess() => BlockedUntilUnixMs is null ? this : new((long?)null);
}

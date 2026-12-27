namespace MyGardenWorld.Rules.FlowerUpgrade;

/// <summary>
/// Immutable in-memory business-rejection cooldown. Unknown/pending outcomes must not call RecordBusinessRejection.
/// Persistence, day boundaries, and outcome classification are intentionally not implemented.
/// </summary>
public sealed record FlowerUpgradeRejectionCooldown(long? BlockedUntilUnixMs)
{
    public static FlowerUpgradeRejectionCooldown Empty { get; } = new((long?)null);

    public bool IsBlocked(long nowUnixMs) => BlockedUntilUnixMs is { } until && nowUnixMs > 0 && until > nowUnixMs;

    public FlowerUpgradeRejectionCooldown RecordBusinessRejection(long nowUnixMs, long configuredCooldownMilliseconds)
    {
        if (nowUnixMs <= 0 || configuredCooldownMilliseconds < 0) return this;
        if (configuredCooldownMilliseconds == 0) return this;
        var next = nowUnixMs > long.MaxValue - configuredCooldownMilliseconds
            ? long.MaxValue : nowUnixMs + configuredCooldownMilliseconds;
        return new(BlockedUntilUnixMs is { } existing && existing > next ? existing : next);
    }

    public FlowerUpgradeRejectionCooldown RecordUnknownOrPending() => this;
    public FlowerUpgradeRejectionCooldown RecordAuthoritativeSuccess() => BlockedUntilUnixMs is null ? this : new((long?)null);
}

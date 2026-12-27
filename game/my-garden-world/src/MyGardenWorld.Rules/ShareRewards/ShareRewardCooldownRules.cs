namespace MyGardenWorld.Rules.ShareRewards;

/// <summary>Immutable cultivation-share failure cooldown. No clock reads, persistence, timers, or automatic transitions.</summary>
public sealed record ShareRewardCultivationCooldown(long? BlockedUntilUnixMs)
{
    public const long FailureBackoffMilliseconds = 30 * 60 * 1000;
    public static ShareRewardCultivationCooldown Empty { get; } = new((long?)null);
    public bool IsValid => BlockedUntilUnixMs is null or > 0;

    public bool IsBlocked(long nowUnixMs)
    {
        if (!IsValid || nowUnixMs <= 0) return true;
        return BlockedUntilUnixMs is { } until && until > nowUnixMs;
    }

    /// <summary>Explicitly records a classified authoritative business rejection with the fixed 30 minute backoff. Unknown/pending must not call this.</summary>
    public ShareRewardCultivationCooldown RecordBusinessRejection(long nowUnixMs)
    {
        if (!IsValid || nowUnixMs <= 0) return this;
        var next = nowUnixMs > long.MaxValue - FailureBackoffMilliseconds ? long.MaxValue : nowUnixMs + FailureBackoffMilliseconds;
        return new(BlockedUntilUnixMs is { } existing && existing > next ? existing : next);
    }

    public ShareRewardCultivationCooldown RecordUnknownOrPending() => this;

    /// <summary>Only explicit authoritative success clears; expiry alone never rewrites the stored deadline.</summary>
    public ShareRewardCultivationCooldown RecordAuthoritativeSuccess()
    {
        if (!IsValid) return this;
        return BlockedUntilUnixMs is null ? this : new((long?)null);
    }
}

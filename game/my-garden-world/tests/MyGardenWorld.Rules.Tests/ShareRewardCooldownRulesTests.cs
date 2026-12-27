using MyGardenWorld.Rules.ShareRewards;

namespace MyGardenWorld.Rules.Tests;

public sealed class ShareRewardCooldownRulesTests
{
    private const long Now = 1_800_000_000_000;

    [Fact]
    public void Only_explicit_business_rejection_starts_fixed_thirty_minute_monotonic_deadline_and_success_clears()
    {
        var empty = ShareRewardCultivationCooldown.Empty;
        Assert.False(empty.IsBlocked(Now)); Assert.True(empty.IsValid); Assert.Equal(30 * 60 * 1000, ShareRewardCultivationCooldown.FailureBackoffMilliseconds);
        Assert.Null(empty.RecordUnknownOrPending().BlockedUntilUnixMs);
        var blocked = empty.RecordBusinessRejection(Now);
        Assert.Equal(Now + 1_800_000, blocked.BlockedUntilUnixMs); Assert.True(blocked.IsBlocked(Now)); Assert.True(blocked.IsBlocked(Now + 1_799_999));
        Assert.False(blocked.IsBlocked(Now + 1_800_000)); Assert.Same(blocked, blocked.RecordUnknownOrPending());
        var later = blocked.RecordBusinessRejection(Now + 1_000);
        Assert.Equal(Now + 1_801_000, later.BlockedUntilUnixMs);
        Assert.Equal(Now + 1_801_000, later.RecordBusinessRejection(Now + 500).BlockedUntilUnixMs);
        Assert.Null(blocked.RecordAuthoritativeSuccess().BlockedUntilUnixMs); Assert.Same(empty, empty.RecordAuthoritativeSuccess());
        Assert.Equal(Now + 1_800_000, blocked.BlockedUntilUnixMs); Assert.Equal(Now + 1_800_000, blocked.RecordBusinessRejection(Now - 1).BlockedUntilUnixMs);
    }

    [Fact]
    public void Bad_clocks_invalid_records_and_overflow_fail_closed_without_unexpected_clear_or_wrap()
    {
        Assert.True(ShareRewardCultivationCooldown.Empty.IsBlocked(0)); Assert.True(ShareRewardCultivationCooldown.Empty.IsBlocked(-1));
        Assert.Same(ShareRewardCultivationCooldown.Empty, ShareRewardCultivationCooldown.Empty.RecordBusinessRejection(0));
        Assert.Same(ShareRewardCultivationCooldown.Empty, ShareRewardCultivationCooldown.Empty.RecordBusinessRejection(-10));
        var invalid = new ShareRewardCultivationCooldown(0);
        Assert.False(invalid.IsValid); Assert.True(invalid.IsBlocked(Now)); Assert.Equal(0, invalid.RecordBusinessRejection(Now).BlockedUntilUnixMs); Assert.Same(invalid, invalid.RecordAuthoritativeSuccess());
        var max = new ShareRewardCultivationCooldown(long.MaxValue);
        Assert.Equal(long.MaxValue, max.RecordBusinessRejection(Now).BlockedUntilUnixMs); Assert.True(max.IsBlocked(Now)); Assert.False(max.IsBlocked(long.MaxValue));
        var saturated = ShareRewardCultivationCooldown.Empty.RecordBusinessRejection(long.MaxValue - 10); Assert.Equal(long.MaxValue, saturated.BlockedUntilUnixMs);
        Assert.Equal(Now + 1_800_000, ShareRewardCultivationCooldown.Empty.RecordBusinessRejection(Now).BlockedUntilUnixMs);
    }
}

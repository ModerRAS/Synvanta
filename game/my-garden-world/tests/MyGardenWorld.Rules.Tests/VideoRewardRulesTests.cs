using MyGardenWorld.Rules.VideoRewards;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class VideoRewardRulesTests
{
    [Fact]
    public void catalog_has_seven_entries_with_documented_limits()
    {
        Assert.Equal(7, VideoRewardCatalogRules.Entries.Count);
        Assert.Equal(20, VideoRewardCatalogRules.Entries.Single(e => e.ShareId == 8).DailyLimit);
        Assert.Equal(999, VideoRewardCatalogRules.Entries.Single(e => e.ShareId == 11).DailyLimit);
        Assert.True(VideoRewardCatalogRules.Entries.Single(e => e.ShareId == 13).RequiresExtId);
        Assert.False(VideoRewardCatalogRules.Entries.Single(e => e.ShareId == 9).RequiresExtId);
    }

    [Fact]
    public void quota_gates_disabled_unknown_and_exhausted()
    {
        Assert.Equal(VideoRewardCatalogRules.ReasonDisabled, VideoRewardCatalogRules.EvaluateQuota(false, 9, 0).Reason);
        Assert.Equal(VideoRewardCatalogRules.ReasonUnknownEntry, VideoRewardCatalogRules.EvaluateQuota(true, 42, 0).Reason);
        Assert.Equal(VideoRewardCatalogRules.ReasonCountInvalid, VideoRewardCatalogRules.EvaluateQuota(true, 9, -1).Reason);
        Assert.Equal(VideoRewardCatalogRules.ReasonQuotaExhausted, VideoRewardCatalogRules.EvaluateQuota(true, 9, 6).Reason);
        Assert.True(VideoRewardCatalogRules.EvaluateQuota(true, 9, 5).Available);
    }

    [Fact]
    public void double_gold_renews_only_below_lead_or_without_state()
    {
        Assert.True(VideoRewardCatalogRules.EvaluateDoubleGoldRenew(null).ShouldRenew);
        Assert.True(VideoRewardCatalogRules.EvaluateDoubleGoldRenew(19 * 60 * 1000).ShouldRenew);
        Assert.False(VideoRewardCatalogRules.EvaluateDoubleGoldRenew(20 * 60 * 1000).ShouldRenew);
        Assert.False(VideoRewardCatalogRules.EvaluateDoubleGoldRenew(-1).ShouldRenew);
        Assert.False(VideoRewardCatalogRules.EvaluateDoubleGoldRenew(1000, -5).ShouldRenew);
    }

    [Fact]
    public void throttle_enforces_60_seconds_per_share_id()
    {
        Assert.True(VideoRewardThrottleRules.EvaluateThrottle(null, 100_000, true).Allowed);
        Assert.False(VideoRewardThrottleRules.EvaluateThrottle(100_000, 159_999, true).Allowed);
        Assert.True(VideoRewardThrottleRules.EvaluateThrottle(100_000, 160_000, true).Allowed);
        Assert.False(VideoRewardThrottleRules.EvaluateThrottle(100_000, 200_000, false).Allowed);
        Assert.False(VideoRewardThrottleRules.EvaluateThrottle(-1, 200_000, true).Allowed);
    }

    [Theory]
    [InlineData("waterwheel_tips1", VideoRejectionCategory.AlreadyClaimed)]
    [InlineData("已领取", VideoRejectionCategory.AlreadyClaimed)]
    [InlineData("code:12", VideoRejectionCategory.AlreadyClaimed)]
    [InlineData("$fml_notJoined", VideoRejectionCategory.NotJoined)]
    [InlineData("未加入任何公会", VideoRejectionCategory.NotJoined)]
    [InlineData("some other error", VideoRejectionCategory.Unknown)]
    public void rejection_classification_matches_markers(string text, VideoRejectionCategory expected)
    {
        var c = VideoRewardThrottleRules.ClassifyRejection(text);
        Assert.Equal(expected, c.Category);
        Assert.Equal(expected == VideoRejectionCategory.Unknown ? VideoRewardThrottleRules.UnknownCooldownMs : -1, c.CooldownMs);
    }

    [Fact]
    public void empty_rejection_is_unknown_with_cooldown()
    {
        var c = VideoRewardThrottleRules.ClassifyRejection(null);
        Assert.Equal(VideoRejectionCategory.Unknown, c.Category);
        Assert.Equal(VideoRewardThrottleRules.UnknownCooldownMs, c.CooldownMs);
    }
}
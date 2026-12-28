using System.Collections.Immutable;
using MyGardenWorld.Rules.VideoRewards;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class VideoRewardAttemptRulesTests
{
    [Fact]
    public void reserve_pending_confirm_advances_phase()
    {
        var reserved = VideoRewardAttemptRules.Reserve(VideoRewardAttemptLedger.Empty, 1, "2026-12-28", 9, 1000);
        Assert.True(reserved.Accepted);
        Assert.Equal(VideoRewardAttemptPhase.Reserved, reserved.State.Entries[0].Phase);
        var pending = VideoRewardAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        var confirmed = VideoRewardAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(VideoRewardAttemptPhase.Confirmed, confirmed.State.Entries[0].Phase);
        Assert.Equal(1, VideoRewardAttemptRules.ConfirmedCount(confirmed.State, "2026-12-28", 9));
        Assert.Equal(1000, VideoRewardAttemptRules.LastSentUnixMs(confirmed.State, 9));
    }

    [Fact]
    public void confirm_before_pending_is_rejected()
    {
        var reserved = VideoRewardAttemptRules.Reserve(VideoRewardAttemptLedger.Empty, 1, "2026-12-28", 9, 1000).State;
        var confirmed = VideoRewardAttemptRules.MarkConfirmed(reserved, 1);
        Assert.False(confirmed.Accepted);
        Assert.Equal("video-reward-attempt-not-pending", confirmed.Reason);
        Assert.True(confirmed.State.Equals(reserved));
    }

    [Fact]
    public void mark_rejected_records_category_only_from_pending()
    {
        var pending = VideoRewardAttemptRules.MarkPending(
            VideoRewardAttemptRules.Reserve(VideoRewardAttemptLedger.Empty, 1, "2026-12-28", 14, 1000).State, 1).State;
        var rejected = VideoRewardAttemptRules.MarkRejected(pending, 1, VideoRejectionCategory.NotJoined);
        Assert.True(rejected.Accepted);
        Assert.Equal(VideoRewardAttemptPhase.Rejected, rejected.State.Entries[0].Phase);
        Assert.Equal((int)VideoRejectionCategory.NotJoined, rejected.State.Entries[0].Rejection);
        Assert.False(VideoRewardAttemptRules.MarkRejected(rejected.State, 1, VideoRejectionCategory.Unknown).Accepted);
    }

    [Fact]
    public void reserve_blocks_unknown_entry_duplicate_id_and_daily_limit()
    {
        Assert.Equal("video-reward-attempt-unknown-entry",
            VideoRewardAttemptRules.Reserve(VideoRewardAttemptLedger.Empty, 1, "2026-12-28", 99, 1000).Reason);
        var first = VideoRewardAttemptRules.Reserve(VideoRewardAttemptLedger.Empty, 1, "2026-12-28", 14, 1000);
        Assert.True(first.Accepted);
        Assert.Equal("video-reward-attempt-id-already-recorded",
            VideoRewardAttemptRules.Reserve(first.State, 1, "2026-12-28", 14, 2000).Reason);
        Assert.Equal("video-reward-attempt-daily-limit",
            VideoRewardAttemptRules.Reserve(first.State, 2, "2026-12-28", 14, 2000).Reason);
        Assert.True(VideoRewardAttemptRules.Reserve(first.State, 2, "2026-12-29", 14, 2000).Accepted);
    }

    [Fact]
    public void rejected_attempt_does_not_consume_daily_limit()
    {
        var pending = VideoRewardAttemptRules.MarkPending(
            VideoRewardAttemptRules.Reserve(VideoRewardAttemptLedger.Empty, 1, "2026-12-28", 14, 1000).State, 1).State;
        var rejected = VideoRewardAttemptRules.MarkRejected(pending, 1, VideoRejectionCategory.AlreadyClaimed).State;
        Assert.True(VideoRewardAttemptRules.Reserve(rejected, 2, "2026-12-28", 14, 2000).Accepted);
    }

    [Fact]
    public void invalid_state_and_inputs_are_rejected()
    {
        var badPhase = new VideoRewardAttemptLedger(ImmutableArray.Create(
            new VideoRewardAttemptEntry(1, "2026-12-28", 9, 1000, (VideoRewardAttemptPhase)99, VideoRewardAttemptRules.NoRejection)));
        Assert.False(VideoRewardAttemptRules.IsValid(badPhase));
        Assert.Equal("video-reward-attempt-state-invalid", VideoRewardAttemptRules.Reserve(badPhase, 2, "2026-12-28", 9, 2000).Reason);
        Assert.Equal("video-reward-attempt-input-invalid",
            VideoRewardAttemptRules.Reserve(VideoRewardAttemptLedger.Empty, 0, "2026-12-28", 9, 1000).Reason);
        Assert.Equal("video-reward-attempt-input-invalid",
            VideoRewardAttemptRules.Reserve(VideoRewardAttemptLedger.Empty, 1, "2026-12-28", 9, -1).Reason);
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = VideoRewardAttemptRules.Reserve(VideoRewardAttemptLedger.Empty, 5, "2026-12-28", 9, 1000);
        Assert.True(first.Accepted);
        var smaller = VideoRewardAttemptRules.Reserve(first.State, 2, "2026-12-28", 10, 1001);
        Assert.False(smaller.Accepted); Assert.Equal("video-reward-attempt-id-not-increasing", smaller.Reason); Assert.True(first.State.Equals(smaller.State));
        Assert.True(VideoRewardAttemptRules.Reserve(first.State, 6, "2026-12-28", 10, 1001).Accepted);
    }
}

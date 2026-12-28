using System.Collections.Immutable;
using MyGardenWorld.Rules.VideoRewards;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class VideoRewardAttemptCodecTests
{
    [Fact]
    public void round_trip_preserves_entries()
    {
        var ledger = new VideoRewardAttemptLedger(ImmutableArray.Create(
            new VideoRewardAttemptEntry(1, "2026-12-28", 9, 1000, VideoRewardAttemptPhase.Pending, VideoRewardAttemptRules.NoRejection),
            new VideoRewardAttemptEntry(2, "2026-12-28", 14, 2000, VideoRewardAttemptPhase.Rejected, (int)VideoRejectionCategory.NotJoined)));
        var json = VideoRewardAttemptCodec.Serialize(ledger);
        Assert.True(VideoRewardAttemptCodec.TryDeserialize(json, out var restored, out var error));
        Assert.Null(error);
        Assert.True(restored!.Equals(ledger));
    }

    [Fact]
    public void empty_ledger_round_trips()
    {
        Assert.True(VideoRewardAttemptCodec.TryDeserialize(VideoRewardAttemptCodec.Serialize(VideoRewardAttemptLedger.Empty), out var restored, out _));
        Assert.True(restored!.Equals(VideoRewardAttemptLedger.Empty));
    }

    [Fact]
    public void unsupported_version_and_extra_field_are_rejected()
    {
        Assert.False(VideoRewardAttemptCodec.TryDeserialize("{\"version\":2,\"entries\":[]}", out _, out var vError));
        Assert.Equal("video-reward-attempt-version-unsupported", vError);
        Assert.False(VideoRewardAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[],\"extra\":1}", out _, out var eError));
        Assert.Equal("video-reward-attempt-schema-invalid", eError);
        Assert.False(VideoRewardAttemptCodec.TryDeserialize(" ", out _, out var emptyError));
        Assert.Equal("video-reward-attempt-json-empty", emptyError);
    }

    [Fact]
    public void unknown_share_id_and_bad_phase_are_state_invalid()
    {
        var json = "{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"shareId\":99,\"sentUnixMs\":1000,\"phase\":0,\"rejection\":-1}]}";
        Assert.False(VideoRewardAttemptCodec.TryDeserialize(json, out _, out var error));
        Assert.Equal("video-reward-attempt-state-invalid", error);
        var badPhase = "{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"shareId\":9,\"sentUnixMs\":1000,\"phase\":9,\"rejection\":-1}]}";
        Assert.False(VideoRewardAttemptCodec.TryDeserialize(badPhase, out _, out _));
    }
}

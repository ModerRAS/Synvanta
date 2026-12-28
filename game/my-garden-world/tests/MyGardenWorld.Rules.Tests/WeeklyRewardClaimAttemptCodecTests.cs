using System.Collections.Immutable;
using MyGardenWorld.Rules.WeeklyRewards;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class WeeklyRewardClaimAttemptCodecTests
{
    private static WeeklyRewardClaimAttemptLedger Sample() => new(ImmutableArray.Create(
        new WeeklyRewardClaimAttemptEntry(1, "2026-W52", WeeklyRewardClaimFamily.ScoreBox, "box:2", 1000, WeeklyRewardClaimAttemptPhase.Pending, -1)));

    [Fact]
    public void round_trip_preserves_entries()
    {
        var json = WeeklyRewardClaimAttemptCodec.Serialize(Sample());
        Assert.True(WeeklyRewardClaimAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(error);
        Assert.True(Sample().Equals(ledger));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"version\":2,\"entries\":[]}")]
    [InlineData("{\"version\":1,\"entries\":[],\"extra\":1}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"weekKey\":\"2026-W52\",\"family\":1,\"claimKey\":\"box:2\",\"sentUnixMs\":1000,\"phase\":1}]}")]
    public void strict_deserialize_rejects_bad_shapes(string json)
    {
        Assert.False(WeeklyRewardClaimAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(ledger);
        Assert.NotNull(error);
    }

    [Fact]
    public void serialize_rejects_invalid_ledger() => Assert.Throws<ArgumentException>(() =>
        WeeklyRewardClaimAttemptCodec.Serialize(new WeeklyRewardClaimAttemptLedger(ImmutableArray.Create(
            new WeeklyRewardClaimAttemptEntry(1, " ", WeeklyRewardClaimFamily.ScoreBox, "box:2", 1000, WeeklyRewardClaimAttemptPhase.Reserved, -1)))));
}
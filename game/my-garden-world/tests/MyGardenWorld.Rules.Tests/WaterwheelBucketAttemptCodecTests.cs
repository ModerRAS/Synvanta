using System.Collections.Immutable;
using MyGardenWorld.Rules.GardenWater;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class WaterwheelBucketAttemptCodecTests
{
    private static WaterwheelBucketAttemptLedger Sample() => new(ImmutableArray.Create(
        new WaterwheelBucketAttemptEntry(1, "2026-12-28", 4, 1000, WaterwheelBucketAttemptPhase.Pending, -1)));

    [Fact]
    public void round_trip_preserves_entries()
    {
        var json = WaterwheelBucketAttemptCodec.Serialize(Sample());
        Assert.True(WaterwheelBucketAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(error);
        Assert.Equal(WaterwheelBucketAttemptCodec.Serialize(Sample()), WaterwheelBucketAttemptCodec.Serialize(ledger));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"version\":2,\"entries\":[]}")]
    [InlineData("{\"version\":1,\"entries\":[],\"extra\":1}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"bucketNo\":4,\"sentUnixMs\":1000,\"phase\":1}]")]
    public void strict_deserialize_rejects_bad_shapes(string json)
    {
        Assert.False(WaterwheelBucketAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(ledger);
        Assert.NotNull(error);
    }

    [Fact]
    public void serialize_rejects_invalid_ledger() => Assert.Throws<ArgumentException>(() =>
        WaterwheelBucketAttemptCodec.Serialize(new WaterwheelBucketAttemptLedger(ImmutableArray.Create(
            new WaterwheelBucketAttemptEntry(1, " ", 4, 1000, WaterwheelBucketAttemptPhase.Reserved, -1)))));
}

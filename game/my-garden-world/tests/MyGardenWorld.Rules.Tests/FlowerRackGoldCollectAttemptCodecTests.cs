using System.Collections.Immutable;
using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerRackGoldCollectAttemptCodecTests
{
    private static FlowerRackGoldCollectAttemptLedger Sample() => new(ImmutableArray.Create(
        new FlowerRackGoldCollectAttemptEntry(1, "2026-12-28", "rack-batch-1", 3, 1000, FlowerRackGoldCollectAttemptPhase.Pending, -1)));

    [Fact]
    public void round_trip_preserves_entries()
    {
        var json = FlowerRackGoldCollectAttemptCodec.Serialize(Sample());
        Assert.True(FlowerRackGoldCollectAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(error);
        Assert.True(Sample().Equals(ledger));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"version\":2,\"entries\":[]}")]
    [InlineData("{\"version\":1,\"entries\":[],\"extra\":1}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"collectKey\":\"rack-batch-1\",\"plannedMatureGold\":3,\"sentUnixMs\":1000,\"phase\":1}]}")]
    public void strict_deserialize_rejects_bad_shapes(string json)
    {
        Assert.False(FlowerRackGoldCollectAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(ledger);
        Assert.NotNull(error);
    }

    [Fact]
    public void serialize_rejects_invalid_ledger() => Assert.Throws<ArgumentException>(() =>
        FlowerRackGoldCollectAttemptCodec.Serialize(new FlowerRackGoldCollectAttemptLedger(ImmutableArray.Create(
            new FlowerRackGoldCollectAttemptEntry(1, " ", "rack-batch-1", 3, 1000, FlowerRackGoldCollectAttemptPhase.Reserved, -1)))));

    [Theory]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-2-3\",\"collectKey\":\"rack-batch-1\",\"plannedMatureGold\":3,\"sentUnixMs\":1000,\"phase\":0,\"rejection\":-1}]}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-02-30\",\"collectKey\":\"rack-batch-1\",\"plannedMatureGold\":3,\"sentUnixMs\":1000,\"phase\":0,\"rejection\":-1}]}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\" 2026-12-28\",\"collectKey\":\"rack-batch-1\",\"plannedMatureGold\":3,\"sentUnixMs\":1000,\"phase\":0,\"rejection\":-1}]}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28 \",\"collectKey\":\"rack-batch-1\",\"plannedMatureGold\":3,\"sentUnixMs\":1000,\"phase\":0,\"rejection\":-1}]}")]
    public void non_canonical_day_key_deserializes_as_invalid(string json)
    {
        Assert.False(FlowerRackGoldCollectAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(ledger);
        Assert.NotNull(error);
    }
}

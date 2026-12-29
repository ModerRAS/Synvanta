using System.Collections.Immutable;
using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerRackSellAttemptCodecTests
{
    private static FlowerRackSellAttemptLedger Sample() => new(ImmutableArray.Create(
        new FlowerRackSellAttemptEntry(1, "2026-12-28", "sell-batch-1", 3, 1000, FlowerRackSellAttemptPhase.Pending, -1)));

    [Fact]
    public void round_trip_preserves_entries()
    {
        var json = FlowerRackSellAttemptCodec.Serialize(Sample());
        Assert.True(FlowerRackSellAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(error);
        Assert.True(Sample().Equals(ledger));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"version\":2,\"entries\":[]}")]
    [InlineData("{\"version\":1,\"entries\":[],\"extra\":1}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"sellKey\":\"sell-batch-1\",\"plannedItemCount\":3,\"sentUnixMs\":1000,\"phase\":1}]}")]
    public void strict_deserialize_rejects_bad_shapes(string json)
    {
        Assert.False(FlowerRackSellAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(ledger);
        Assert.NotNull(error);
    }

    [Fact]
    public void deeply_nested_json_is_rejected_by_bounded_depth()
    {
        var json = new string('[', 12) + "1" + new string(']', 12);
        Assert.False(FlowerRackSellAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(ledger);
        Assert.NotNull(error);
    }

    [Fact]
    public void serialize_rejects_invalid_ledger() => Assert.Throws<ArgumentException>(() =>
        FlowerRackSellAttemptCodec.Serialize(new FlowerRackSellAttemptLedger(ImmutableArray.Create(
            new FlowerRackSellAttemptEntry(1, " ", "sell-batch-1", 3, 1000, FlowerRackSellAttemptPhase.Reserved, -1)))));
}

using System.Collections.Immutable;
using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerRackMakeAttemptCodecTests
{
    private static FlowerRackMakeAttemptLedger Sample() => new(ImmutableArray.Create(
        new FlowerRackMakeAttemptEntry(1, "2026-12-28", 42, 1000, FlowerRackMakeAttemptPhase.Pending, -1)));

    [Fact]
    public void round_trip_preserves_entries()
    {
        var json = FlowerRackMakeAttemptCodec.Serialize(Sample());
        Assert.True(FlowerRackMakeAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(error);
        Assert.True(Sample().Equals(ledger));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"version\":2,\"entries\":[]}")]
    [InlineData("{\"version\":1,\"entries\":[],\"extra\":1}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"artId\":42,\"sentUnixMs\":1000,\"phase\":1}]}")]
    public void strict_deserialize_rejects_bad_shapes(string json)
    {
        Assert.False(FlowerRackMakeAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(ledger);
        Assert.NotNull(error);
    }

    [Fact]
    public void serialize_rejects_invalid_ledger() => Assert.Throws<ArgumentException>(() =>
        FlowerRackMakeAttemptCodec.Serialize(new FlowerRackMakeAttemptLedger(ImmutableArray.Create(
            new FlowerRackMakeAttemptEntry(1, " ", 42, 1000, FlowerRackMakeAttemptPhase.Reserved, -1)))));
}
using System.Collections.Immutable;
using MyGardenWorld.Rules.GardenLand;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class GardenLandActionAttemptCodecTests
{
    private static GardenLandActionAttemptLedger Sample() => new(ImmutableArray.Create(
        new GardenLandActionAttemptEntry(1, "2026-12-28", GardenLandActionKind.Plant, 5, 42, 1000, GardenLandActionAttemptPhase.Pending, -1)));

    [Fact]
    public void round_trip_preserves_entries()
    {
        var json = GardenLandActionAttemptCodec.Serialize(Sample());
        Assert.True(GardenLandActionAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(error);
        Assert.True(Sample().Equals(ledger));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"version\":2,\"entries\":[]}")]
    [InlineData("{\"version\":1,\"entries\":[],\"extra\":1}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"action\":1,\"landId\":5,\"flowerId\":42,\"sentUnixMs\":1000,\"phase\":1}]}")]
    public void strict_deserialize_rejects_bad_shapes(string json)
    {
        Assert.False(GardenLandActionAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(ledger);
        Assert.NotNull(error);
    }

    [Fact]
    public void serialize_rejects_invalid_ledger() => Assert.Throws<ArgumentException>(() =>
        GardenLandActionAttemptCodec.Serialize(new GardenLandActionAttemptLedger(ImmutableArray.Create(
            new GardenLandActionAttemptEntry(1, " ", GardenLandActionKind.Water, 5, 0, 1000, GardenLandActionAttemptPhase.Reserved, -1)))));
}
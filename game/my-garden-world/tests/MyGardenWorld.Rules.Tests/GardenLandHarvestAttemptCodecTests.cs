using MyGardenWorld.Rules.GardenLand;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class GardenLandHarvestAttemptCodecTests
{
    private static GardenLandHarvestAttemptLedger Sample() => new(System.Collections.Immutable.ImmutableArray.Create(
        new GardenLandHarvestAttemptEntry(1, "2026-12-28", 1001, 1000, GardenLandHarvestAttemptPhase.Pending, -1)));

    [Fact]
    public void round_trip_preserves_entries()
    {
        var json = GardenLandHarvestAttemptCodec.Serialize(Sample());
        Assert.True(GardenLandHarvestAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(error);
        Assert.True(Sample().Equals(ledger));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"version\":2,\"entries\":[]}")]
    [InlineData("{\"version\":1,\"entries\":[],\"extra\":1}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"landId\":1001,\"sentUnixMs\":1000,\"phase\":1}]}")]
    public void strict_deserialize_rejects_bad_shapes(string json)
    {
        Assert.False(GardenLandHarvestAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(ledger);
        Assert.NotNull(error);
    }

    [Fact]
    public void serialize_rejects_invalid_ledger() => Assert.Throws<ArgumentException>(() =>
        GardenLandHarvestAttemptCodec.Serialize(new GardenLandHarvestAttemptLedger(System.Collections.Immutable.ImmutableArray.Create(
            new GardenLandHarvestAttemptEntry(1, "2026-12-28", 0, 1000, GardenLandHarvestAttemptPhase.Reserved, -1)))));
}
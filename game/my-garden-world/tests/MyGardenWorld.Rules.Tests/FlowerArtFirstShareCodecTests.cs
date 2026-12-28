using System.Collections.Immutable;
using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerArtFirstShareCodecTests
{
    [Fact]
    public void round_trip_preserves_entries()
    {
        var ledger = new FlowerArtFirstShareLedger(ImmutableArray.Create(new FlowerArtFirstShareEntry(1, "2026-12-28", 301722, FlowerArtFirstSharePhase.Pending)));
        var json = FlowerArtFirstShareCodec.Serialize(ledger);
        Assert.True(FlowerArtFirstShareCodec.TryDeserialize(json, out var back, out var error));
        Assert.Null(error); Assert.True(back!.Equals(ledger));
    }

    [Fact]
    public void empty_ledger_round_trips()
    {
        var json = FlowerArtFirstShareCodec.Serialize(FlowerArtFirstShareLedger.Empty);
        Assert.True(FlowerArtFirstShareCodec.TryDeserialize(json, out var back, out _));
        Assert.True(back!.Equals(FlowerArtFirstShareLedger.Empty));
    }

    [Fact]
    public void rejected_and_locked_unknown_round_trip_with_rejection()
    {
        var ledger = new FlowerArtFirstShareLedger(ImmutableArray.Create(
            new FlowerArtFirstShareEntry(1, "2026-12-28", 301722, FlowerArtFirstSharePhase.Rejected, 1),
            new FlowerArtFirstShareEntry(2, "2026-12-28", 301723, FlowerArtFirstSharePhase.LockedUnknown)));
        var json = FlowerArtFirstShareCodec.Serialize(ledger);
        Assert.True(FlowerArtFirstShareCodec.TryDeserialize(json, out var back, out var error));
        Assert.Null(error); Assert.True(back!.Equals(ledger));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"version\":2,\"entries\":[]}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"flowerArtId\":301722,\"phase\":9}]}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"flowerArtId\":301722,\"phase\":4,\"rejection\":-1}]}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"flowerArtId\":301722,\"phase\":1,\"rejection\":0}]}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"flowerArtId\":301722,\"phase\":1}]}")]
    [InlineData("{\"version\":1,\"entries\":[],\"extra\":1}")]
    public void invalid_inputs_fail(string json)
    {
        Assert.False(FlowerArtFirstShareCodec.TryDeserialize(json, out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void serialize_rejects_invalid_ledger()
    {
        var bad = new FlowerArtFirstShareLedger(ImmutableArray.Create(new FlowerArtFirstShareEntry(1, "2026-12-28", 301722, FlowerArtFirstSharePhase.Reserved), new FlowerArtFirstShareEntry(1, "2026-12-28", 301723, FlowerArtFirstSharePhase.Reserved)));
        Assert.Throws<ArgumentException>(() => FlowerArtFirstShareCodec.Serialize(bad));
    }
}

using System.Collections.Immutable;
using MyGardenWorld.Rules.Pearl;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class PearlDailyFreeAttemptCodecTests
{
    [Fact]
    public void roundtrip_preserves_entries()
    {
        var ledger = new PearlDailyFreeAttemptLedger(ImmutableArray.Create(
            new PearlDailyFreeAttemptEntry(1, "2026-12-28", 1000, PearlDailyFreeAttemptPhase.Pending, -1)));
        Assert.True(PearlDailyFreeAttemptCodec.TryDeserialize(PearlDailyFreeAttemptCodec.Serialize(ledger), out var roundtrip, out var error));
        Assert.Null(error);
        Assert.Equal(ledger.Entries[0], roundtrip!.Entries[0]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"version\":2,\"entries\":[]}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"sentUnixMs\":1000,\"phase\":9,\"rejection\":-1}]}")]
    public void bad_shapes_rejected(string json) => Assert.False(PearlDailyFreeAttemptCodec.TryDeserialize(json, out _, out var error), error);

    [Fact]
    public void serialize_rejects_invalid_ledger() => Assert.Throws<ArgumentException>(() =>
        PearlDailyFreeAttemptCodec.Serialize(new PearlDailyFreeAttemptLedger(ImmutableArray.Create(
            new PearlDailyFreeAttemptEntry(1, " ", 1000, PearlDailyFreeAttemptPhase.Reserved, -1)))));
}

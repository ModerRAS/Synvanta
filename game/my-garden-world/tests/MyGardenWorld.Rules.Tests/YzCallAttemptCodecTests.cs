using System.Collections.Immutable;
using MyGardenWorld.Rules.ActivityRewards;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class YzCallAttemptCodecTests
{
    [Fact]
    public void roundtrip_preserves_entries()
    {
        var ledger = new YzCallAttemptLedger(ImmutableArray.Create(
            new YzCallAttemptEntry(1, new YzCallAttemptKey(10, new DateOnly(2026, 12, 28)), YzCallAttemptPhase.Reserved)));
        Assert.True(YzCallAttemptCodec.TryDeserialize(YzCallAttemptCodec.Serialize(ledger), out var roundtrip, out var error));
        Assert.Null(error);
        Assert.Equal(ledger.Entries[0], roundtrip!.Entries[0]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"version\":2,\"entries\":[]}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"batchId\":10,\"period\":\"2026-12-28\",\"phase\":9}]}")]
    public void bad_shapes_rejected(string json) => Assert.False(YzCallAttemptCodec.TryDeserialize(json, out _, out var error), error);
}

using System.Collections.Immutable;
using MyGardenWorld.Rules.Pearl;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class PearlHireAttemptCodecTests
{
    [Fact]
    public void roundtrip_preserves_entries()
    {
        var ledger = new PearlHireAttemptLedger(ImmutableArray.Create(
            new PearlHireAttemptEntry(1, 10, 77, PearlHireAttemptPhase.Reserved)));
        Assert.True(PearlHireAttemptCodec.TryDeserialize(PearlHireAttemptCodec.Serialize(ledger), out var roundtrip, out var error));
        Assert.Null(error);
        Assert.Equal(ledger.Entries[0], roundtrip!.Entries[0]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"version\":2,\"entries\":[]}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"cycleId\":10,\"candidateUid\":77,\"phase\":9}]}")]
    public void bad_shapes_rejected(string json) => Assert.False(PearlHireAttemptCodec.TryDeserialize(json, out _, out var error), error);
}

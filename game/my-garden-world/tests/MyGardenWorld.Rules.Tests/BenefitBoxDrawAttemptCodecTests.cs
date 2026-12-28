using System.Collections.Immutable;
using MyGardenWorld.Rules.BenefitBox;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class BenefitBoxDrawAttemptCodecTests
{
    [Fact]
    public void roundtrip_preserves_entries()
    {
        var ledger = new BenefitBoxDrawAttemptLedger(ImmutableArray.Create(
            new BenefitBoxDrawAttemptEntry(1, "2026-12-28", 1, 1000, BenefitBoxDrawAttemptPhase.Pending, -1),
            new BenefitBoxDrawAttemptEntry(2, "2026-12-28", 2, 2000, BenefitBoxDrawAttemptPhase.Rejected, (int)BenefitBoxDrawRejectionCategory.ServerRejected)));
        var json = BenefitBoxDrawAttemptCodec.Serialize(ledger);
        Assert.True(BenefitBoxDrawAttemptCodec.TryDeserialize(json, out var decoded, out var error));
        Assert.Null(error);
        Assert.Equal(ledger.Entries.ToArray(), decoded!.Entries.ToArray());
    }

    [Theory]
    [InlineData("{\"version\":2,\"entries\":[]}")]
    [InlineData("{\"version\":1,\"entries\":[],\"extra\":1}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"drawNo\":1,\"sentUnixMs\":1000,\"phase\":9,\"rejection\":-1}]}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"drawNo\":1,\"sentUnixMs\":1000,\"phase\":0}]}")]
    [InlineData("not-json")]
    public void deserialize_rejects_bad_shapes(string json)
    {
        Assert.False(BenefitBoxDrawAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(ledger);
        Assert.NotNull(error);
    }

    [Fact]
    public void serialize_rejects_invalid_ledger() => Assert.Throws<ArgumentException>(() =>
        BenefitBoxDrawAttemptCodec.Serialize(new BenefitBoxDrawAttemptLedger(ImmutableArray.Create(
            new BenefitBoxDrawAttemptEntry(1, " ", 1, 1000, BenefitBoxDrawAttemptPhase.Reserved, -1)))));
}

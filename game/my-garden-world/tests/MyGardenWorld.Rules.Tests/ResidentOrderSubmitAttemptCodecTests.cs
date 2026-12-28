using System.Collections.Immutable;
using MyGardenWorld.Rules.ResidentOrders;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class ResidentOrderSubmitAttemptCodecTests
{
    private static ResidentOrderSubmitAttemptLedger Sample() => new(ImmutableArray.Create(
        new ResidentOrderSubmitAttemptEntry(1, "2026-12-28", 3, "ord-9", 1000, ResidentOrderSubmitAttemptPhase.Pending, -1)));

    [Fact]
    public void round_trip_preserves_entries()
    {
        var json = ResidentOrderSubmitAttemptCodec.Serialize(Sample());
        Assert.True(ResidentOrderSubmitAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(error);
        Assert.True(Sample().Equals(ledger));
    }

    [Fact]
    public void non_increasing_reserve_rejected_and_valid_ledger_round_trips()
    {
        var first = ResidentOrderSubmitAttemptRules.Reserve(ResidentOrderSubmitAttemptLedger.Empty, 5, "2026-12-28", 3, "ord-9", 1000);
        Assert.True(first.Accepted);
        Assert.False(ResidentOrderSubmitAttemptRules.Reserve(first.State, 2, "2026-12-28", 3, "ord-10", 1001).Accepted);
        var next = ResidentOrderSubmitAttemptRules.Reserve(first.State, 6, "2026-12-28", 3, "ord-10", 1001);
        Assert.True(next.Accepted);
        Assert.True(ResidentOrderSubmitAttemptRules.IsValid(next.State));
        var json = ResidentOrderSubmitAttemptCodec.Serialize(next.State);
        Assert.True(ResidentOrderSubmitAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(error);
        Assert.NotNull(ledger);
        Assert.True(next.State.Equals(ledger));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"version\":2,\"entries\":[]}")]
    [InlineData("{\"version\":1,\"entries\":[],\"extra\":1}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"boxId\":3,\"orderId\":\"ord-9\",\"sentUnixMs\":1000,\"phase\":1}]}")]
    public void strict_deserialize_rejects_bad_shapes(string json)
    {
        Assert.False(ResidentOrderSubmitAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(ledger);
        Assert.NotNull(error);
    }

    [Fact]
    public void serialize_rejects_invalid_ledger() => Assert.Throws<ArgumentException>(() =>
        ResidentOrderSubmitAttemptCodec.Serialize(new ResidentOrderSubmitAttemptLedger(ImmutableArray.Create(
            new ResidentOrderSubmitAttemptEntry(1, " ", 3, "ord-9", 1000, ResidentOrderSubmitAttemptPhase.Reserved, -1)))));
}
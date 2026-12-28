using System.Collections.Immutable;
using MyGardenWorld.Rules.CustomerOrders;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class CustomerOrderSubmitAttemptCodecTests
{
    private static CustomerOrderSubmitAttemptLedger Sample() => new(ImmutableArray.Create(
        new CustomerOrderSubmitAttemptEntry(1, "2026-12-28", 7, "fp-9", 1000, CustomerOrderSubmitAttemptPhase.Pending, -1)));

    [Fact]
    public void round_trip_preserves_entries()
    {
        var json = CustomerOrderSubmitAttemptCodec.Serialize(Sample());
        Assert.True(CustomerOrderSubmitAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(error);
        Assert.Equal(CustomerOrderSubmitAttemptCodec.Serialize(Sample()), CustomerOrderSubmitAttemptCodec.Serialize(ledger));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"version\":2,\"entries\":[]}")]
    [InlineData("{\"version\":1,\"entries\":[],\"extra\":1}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"npcId\":7,\"orderFingerprint\":\"fp-9\",\"sentUnixMs\":1000,\"phase\":1}]")]
    public void strict_deserialize_rejects_bad_shapes(string json)
    {
        Assert.False(CustomerOrderSubmitAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(ledger);
        Assert.NotNull(error);
    }

    [Fact]
    public void serialize_rejects_invalid_ledger() => Assert.Throws<ArgumentException>(() =>
        CustomerOrderSubmitAttemptCodec.Serialize(new CustomerOrderSubmitAttemptLedger(ImmutableArray.Create(
            new CustomerOrderSubmitAttemptEntry(1, " ", 7, "fp-9", 1000, CustomerOrderSubmitAttemptPhase.Reserved, -1)))));
}

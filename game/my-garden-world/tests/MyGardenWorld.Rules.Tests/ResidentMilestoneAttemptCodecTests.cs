using MyGardenWorld.Rules.ResidentOrders;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class ResidentMilestoneAttemptCodecTests
{
    [Fact]
    public void round_trip()
    {
        var r = ResidentMilestoneAttemptRules.Reserve(ResidentMilestoneAttemptLedger.Empty, 1, "d1", 3, 100);
        var json = ResidentMilestoneAttemptCodec.Serialize(r.State);
        Assert.True(ResidentMilestoneAttemptCodec.TryDeserialize(json, out var back, out _));
        Assert.True(back!.Equals(r.State));
    }

    [Fact]
    public void empty_ledger_round_trip()
    {
        var json = ResidentMilestoneAttemptCodec.Serialize(ResidentMilestoneAttemptLedger.Empty);
        Assert.True(ResidentMilestoneAttemptCodec.TryDeserialize(json, out var back, out _));
        Assert.Empty(back!.Entries);
    }

    [Fact]
    public void unknown_field_and_bad_version_rejected()
    {
        Assert.False(ResidentMilestoneAttemptCodec.TryDeserialize("{\"version\":2,\"entries\":[]}", out _, out _));
        Assert.False(ResidentMilestoneAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[],\"extra\":1}", out _, out _));
        Assert.False(ResidentMilestoneAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"d\",\"target\":9,\"sentUnixMs\":1,\"phase\":0,\"rejection\":-1}]}", out _, out _));
        Assert.False(ResidentMilestoneAttemptCodec.TryDeserialize("not json", out _, out _));
    }

    [Fact]
    public void serialize_invalid_throws() => Assert.Throws<ArgumentException>(() =>
        ResidentMilestoneAttemptCodec.Serialize(null));
}

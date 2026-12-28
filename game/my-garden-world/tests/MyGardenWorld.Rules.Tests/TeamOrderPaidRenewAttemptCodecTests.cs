using System.Collections.Immutable;
using MyGardenWorld.Rules.TeamOrders;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class TeamOrderPaidRenewAttemptCodecTests
{
    private static TeamOrderPaidRenewAttemptLedger Sample() => new(ImmutableArray.Create(
        new TeamOrderPaidRenewAttemptEntry(1, "c1", 100, 100, TeamOrderPaidRenewAttemptPhase.Pending, TeamOrderPaidRenewAttemptRules.NoRejection),
        new TeamOrderPaidRenewAttemptEntry(2, "c2", 200, 200, TeamOrderPaidRenewAttemptPhase.Rejected, (int)TeamOrderPaidRenewRejectionCategory.ServerRejected)));

    [Fact]
    public void roundtrip_preserves_ledger()
    {
        var json = TeamOrderPaidRenewAttemptCodec.Serialize(Sample());
        Assert.True(TeamOrderPaidRenewAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(error);
        Assert.True(Sample().Equals(ledger));
    }

    [Fact]
    public void empty_ledger_roundtrip()
    {
        var json = TeamOrderPaidRenewAttemptCodec.Serialize(TeamOrderPaidRenewAttemptLedger.Empty);
        Assert.Equal("{\"version\":1,\"entries\":[]}", json);
        Assert.True(TeamOrderPaidRenewAttemptCodec.TryDeserialize(json, out var ledger, out _));
        Assert.True(TeamOrderPaidRenewAttemptLedger.Empty.Equals(ledger));
    }

    [Fact]
    public void strict_rejects_unknown_field_and_bad_version()
    {
        Assert.False(TeamOrderPaidRenewAttemptCodec.TryDeserialize("{\"version\":2,\"entries\":[]}", out _, out var e1));
        Assert.Equal("team-order-paid-renew-attempt-version-unsupported", e1);
        Assert.False(TeamOrderPaidRenewAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[],\"extra\":1}", out _, out _));
        Assert.False(TeamOrderPaidRenewAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[{\"attemptId\":1,\"challengeKey\":\"c\",\"costYuanbao\":1,\"sentUnixMs\":1,\"phase\":0,\"rejection\":-1,\"x\":1}]}", out _, out _));
        Assert.False(TeamOrderPaidRenewAttemptCodec.TryDeserialize("garbage", out _, out var e2));
        Assert.Equal("team-order-paid-renew-attempt-json-invalid", e2);
        Assert.False(TeamOrderPaidRenewAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[{\"attemptId\":1,\"challengeKey\":\"c\",\"costYuanbao\":1,\"sentUnixMs\":1,\"phase\":9,\"rejection\":-1}]}", out _, out var e3));
        Assert.Equal("team-order-paid-renew-attempt-state-invalid", e3);
    }

    [Fact]
    public void serialize_invalid_throws() =>
        Assert.Throws<ArgumentException>(() => TeamOrderPaidRenewAttemptCodec.Serialize(
            new TeamOrderPaidRenewAttemptLedger(ImmutableArray.Create(new TeamOrderPaidRenewAttemptEntry(1, "c", 0, 1, TeamOrderPaidRenewAttemptPhase.Reserved, -1)))));
}